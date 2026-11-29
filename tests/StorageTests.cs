using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ImprovedRebinding;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ImprovedRebinding.Tests
{
	/// <summary>Файл разметки и снимок VP-дерева (подраздел 4.2).</summary>
	[TestClass]
	public class StorageTests
	{
		private static string TempFile(string prefix) => Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N") + ".json");

		[TestMethod]
		public void Markup_File_Has_No_Neighbor_Context_And_Restores_It_On_Load()
		{
			var corpus = Corpus.Load();
			var path = TempFile("anchors_");
			try
			{
				AnchorsIO.SaveJson(path, corpus);
				var text = File.ReadAllText(path);
				Assert.IsFalse(text.Contains(nameof(MethodAnchor.NeighborBag)), "контекст соседей не должен попадать в файл");
				Assert.IsTrue(text.Contains(nameof(MethodAnchor.ParentNameRaw)), "имя родителя до нормализации нужно для точного совпадения");

				var loaded = AnchorsIO.LoadJson(path);
				Assert.AreEqual(corpus.Count, loaded.Count);
				for (int i = 0; i < corpus.Count; i++)
				{
					Assert.AreEqual(corpus[i].Id, loaded[i].Id);
					Assert.AreEqual(ExactMatch.Key(corpus[i]), ExactMatch.Key(loaded[i]));
					var a = corpus[i].NeighborBag; var b = loaded[i].NeighborBag;
					Assert.AreEqual(a == null, b == null, corpus[i].Id);
					if (a == null) continue;
					CollectionAssert.AreEqual(a.ToList(), b.ToList(), $"{corpus[i].Id}: контекст соседей после загрузки отличается");
				}
			}
			finally
			{
				try { File.Delete(path); } catch { }
			}
		}

		[TestMethod]
		public void Snapshot_RoundTrip_Preserves_Search_Results()
		{
			var corpus = Corpus.Load();
			Func<MethodAnchor, MethodAnchor, double> dist = (a, b) => Distance.Dist(a, b, DistanceWeights.GraphQL);
			var tree = new VPTree<MethodAnchor>(corpus, dist, 42);
			var queries = Corpus.MakeQueries(corpus, 100, seed: 5);
			var path = TempFile("vp_");
			try
			{
				VpTreeStorage.SaveJson(path, tree.ToSnapshot(a => a.Id));
				var indexOf = corpus.Select((a, i) => (a.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);
				var restored = VPTree<MethodAnchor>.FromSnapshot(VpTreeStorage.LoadJson(path), corpus, id => indexOf.TryGetValue(id, out var i) ? i : -1, dist);
				Assert.AreEqual(tree.BuildDepth, restored.BuildDepth);
				foreach (var q in queries)
				{
					var a = tree.KNearest(q, 3);
					var b = restored.KNearest(q, 3);
					CollectionAssert.AreEqual(a.Select(x => x.Index).ToList(), b.Select(x => x.Index).ToList());
					CollectionAssert.AreEqual(a.Select(x => x.Dist).ToList(), b.Select(x => x.Dist).ToList());
				}
			}
			finally
			{
				try { File.Delete(path); } catch { }
			}
		}
	}
}
