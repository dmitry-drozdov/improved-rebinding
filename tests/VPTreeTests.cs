using System;
using System.Collections.Generic;
using System.Linq;
using ImprovedRebinding;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ImprovedRebinding.Tests
{
	/// <summary>VP-дерево (подраздел 5.1): совпадение с полным перебором, детерминизм, ближайшие по отдельным компонентам.</summary>
	[TestClass]
	public class VPTreeTests
	{
		private static void AssertSameResults(List<VPTree<MethodAnchor>.KNNResult> vp, List<VPTree<MethodAnchor>.KNNResult> bf, string what)
		{
			Assert.AreEqual(bf.Count, vp.Count, what + ": разный размер результата");
			for (int i = 0; i < bf.Count; i++)
			{
				Assert.AreEqual(bf[i].Index, vp[i].Index, $"{what}: ранг {i}");
				Assert.AreEqual(bf[i].Dist, vp[i].Dist, 0.0, $"{what}: ранг {i}: расстояние");
			}
		}

		[TestMethod]
		public void KNearest_Equals_BruteForce_On_Real_Corpus()
		{
			var corpus = Corpus.Load();
			Func<MethodAnchor, MethodAnchor, double> dist = (a, b) => Distance.Dist(a, b, DistanceWeights.GraphQL);
			var tree = new VPTree<MethodAnchor>(corpus, dist, 42);
			var queries = Corpus.MakeQueries(corpus, 300, seed: 1);
			foreach (int k in new[] { 1, 3, 20 })
				for (int i = 0; i < queries.Count; i++)
					AssertSameResults(tree.KNearest(queries[i], k), VPTree<MethodAnchor>.BruteForceKNearest(corpus, dist, queries[i], k), $"k={k}, запрос {i}");
		}

		[TestMethod]
		public void WithinRadius_Equals_BruteForce_On_Real_Corpus()
		{
			var corpus = Corpus.Load();
			Func<MethodAnchor, MethodAnchor, double> dist = (a, b) => Distance.Dist(a, b, DistanceWeights.GraphQL);
			var tree = new VPTree<MethodAnchor>(corpus, dist, 42);
			var queries = Corpus.MakeQueries(corpus, 300, seed: 1);
			foreach (double r in new[] { 0.0, 0.30, 0.49 / 0.70, 1.0 })
				for (int i = 0; i < queries.Count; i++)
					AssertSameResults(tree.WithinRadius(queries[i], r), VPTree<MethodAnchor>.BruteForceWithinRadius(corpus, dist, queries[i], r), $"r={r:R}, запрос {i}");
		}

		[TestMethod]
		public void Build_Is_Deterministic_After_Canonical_Ordering()
		{
			var corpus = Corpus.Load();
			Func<MethodAnchor, MethodAnchor, double> dist = (a, b) => Distance.Dist(a, b, DistanceWeights.GraphQL);
			var queries = Corpus.MakeQueries(corpus, 100, seed: 2);
			var tree0 = new VPTree<MethodAnchor>(corpus, dist, 42);
			var snap0 = tree0.ToSnapshot(a => a.Id);
			var ref0 = queries.Select(q => tree0.KNearest(q, 5)).ToList();

			var rng = new Random(123);
			for (int rep = 0; rep < 3; rep++)
			{
				var canon = CanonicalOrder.Sort(corpus.OrderBy(_ => rng.Next()).ToList());
				CollectionAssert.AreEqual(corpus.Select(a => a.Id).ToList(), canon.Select(a => a.Id).ToList());
				var tree = new VPTree<MethodAnchor>(canon, dist, 42);
				var snap = tree.ToSnapshot(a => a.Id);
				Assert.AreEqual(snap0.Nodes.Count, snap.Nodes.Count);
				for (int i = 0; i < snap.Nodes.Count; i++)
				{
					Assert.AreEqual(snap0.Nodes[i].PivotId, snap.Nodes[i].PivotId, $"узел {i}");
					Assert.AreEqual(snap0.Nodes[i].Threshold, snap.Nodes[i].Threshold, 0.0);
				}
				for (int qi = 0; qi < queries.Count; qi++)
					AssertSameResults(tree.KNearest(queries[qi], 5), ref0[qi], $"повтор {rep}, запрос {qi}");
			}
		}

		// ---- ближайшие по отдельным компонентам: веса, выделяющие одну компоненту

		private static Tuple<string, string> Arg(string type, string name) => Tuple.Create(type, name);

		private static MethodAnchor A(string id, string name, Tuple<string, string>[] args, string[] rets, string parent)
			=> MethodAnchor.FromRaw(id, 0, 100, name, args ?? new Tuple<string, string>[0], rets ?? new string[0], parent);

		private static List<VPTree<MethodAnchor>.KNNResult> Query(List<MethodAnchor> corpus, MethodAnchor q, DistanceWeights w, int k)
		{
			var knn = new VPTree<MethodAnchor>(corpus, (a, b) => Distance.Dist(a, b, w), 42).KNearest(q, k);
			for (int i = 1; i < knn.Count; i++) Assert.IsTrue(knn[i - 1].Dist <= knn[i].Dist);
			return knn;
		}

		private static DistanceWeights Only(double name = 0, double args = 0, double ret = 0, double parent = 0)
			=> new DistanceWeights { Name = name, Args = args, ReturnType = ret, Parent = parent, Neighbors = 0, Body = 0 };

		[DataTestMethod]
		[DataRow("FindUsr", "find user")]
		[DataRow("WriteJSN", "write json")]
		public void Nearest_By_Name(string queryName, string expectedName)
		{
			var corpus = new List<MethodAnchor>
			{
				A("N#1", "FindUser", new[] { Arg("int", "id") }, new[] { "*User", "error" }, "Repo"),
				A("N#2", "ComputeHash", new[] { Arg("int", "a"), Arg("string", "b") }, new[] { "int" }, "Hasher"),
				A("N#3", "WriteJSON", new[] { Arg("io.Writer", "w"), Arg("any", "v") }, new[] { "error" }, "Encoder"),
			};
			var knn = Query(corpus, A("Q", queryName, new[] { Arg("int", "x") }, new[] { "error" }, "Repo"), Only(name: 1.0), 3);
			Assert.AreEqual(expectedName, corpus[knn[0].Index].MethodNameNorm);
		}

		[TestMethod]
		public void Nearest_By_Args_Ignores_Order()
		{
			var corpus = new List<MethodAnchor>
			{
				A("A#1", "Add", new[] { Arg("int", "a"), Arg("string", "b") }, new[] { "int" }, "Math"),
				A("A#2", "Add", new[] { Arg("string", "b"), Arg("int", "a") }, new[] { "int" }, "Math"),
				A("A#3", "Add", new[] { Arg("int", "a"), Arg("int", "b") }, new[] { "int" }, "Math"),
			};
			var knn = Query(corpus, A("Q", "Add", new[] { Arg("int", "x"), Arg("string", "y") }, new[] { "int" }, "Math"), Only(args: 1.0), 3);
			CollectionAssert.AreEquivalent(new[] { "A#1", "A#2" }, knn.Take(2).Select(k => corpus[k.Index].Id).ToList());
			Assert.AreEqual(knn[0].Dist, knn[1].Dist, 1e-9, "перестановка аргументов не меняет расстояние");
			Assert.IsTrue(knn[1].Dist < knn[2].Dist);
		}

		[TestMethod]
		public void Nearest_By_Return_Type()
		{
			var corpus = new List<MethodAnchor>
			{
				A("R#1", "GetCount", null, new[] { "int" }, "Repo"),
				A("R#2", "GetCount", null, new[] { "long" }, "Repo"),
				A("R#3", "GetUser", new[] { Arg("int", "id") }, new[] { "*User", "error" }, "Repo"),
			};
			var knn = Query(corpus, A("Q", "GetCount", null, new[] { "int" }, "Repo"), Only(ret: 1.0), 3);
			Assert.AreEqual("R#1", corpus[knn[0].Index].Id);
		}

		[DataTestMethod]
		[DataRow("Hasher", "P#1")]
		[DataRow("Repo", "P#2")]
		public void Nearest_By_Parent(string parent, string expectedId)
		{
			var corpus = new List<MethodAnchor>
			{
				A("P#1", "ComputeHash", new[] { Arg("int", "a"), Arg("string", "b") }, new[] { "int" }, "Hasher"),
				A("P#2", "ComputeHash", new[] { Arg("int", "a"), Arg("string", "b") }, new[] { "int" }, "Repo"),
			};
			var knn = Query(corpus, A("Q", "ComputeHash", new[] { Arg("int", "a"), Arg("string", "b") }, new[] { "int" }, parent), Only(parent: 1.0), 2);
			Assert.AreEqual(expectedId, corpus[knn[0].Index].Id);
		}
	}
}
