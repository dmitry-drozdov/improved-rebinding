using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ImprovedRebinding;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json;

namespace ImprovedRebinding.Tests
{
	/// <summary>Корпус из 1978 полей GraphQL-схем 11 проектов с открытым исходным кодом (TestData/README.md).</summary>
	internal static class Corpus
	{
		internal static string Path => System.IO.Path.Combine(AppContext.BaseDirectory, "TestData", "graphql_fields.json");

		/// <summary>Поля корпуса в каноническом порядке с построенным контекстом соседей.</summary>
		internal static List<MethodAnchor> Load(bool buildNeighborContext = true)
		{
			Assert.IsTrue(File.Exists(Path), "Нет TestData/graphql_fields.json");
			var list = CanonicalOrder.Sort(JsonConvert.DeserializeObject<List<MethodAnchor>>(File.ReadAllText(Path)));
			Assert.IsTrue(list.Count > 1000, "Корпус подозрительно мал");
			if (buildNeighborContext)
				NeighborContext.Build(list);
			return list;
		}

		/// <summary>Запросы: копии полей корпуса с небольшими правками (имя, аргументы, тип), чтобы точных совпадений было мало.</summary>
		internal static List<MethodAnchor> MakeQueries(List<MethodAnchor> corpus, int count, int seed)
		{
			var rng = new Random(seed);
			var res = new List<MethodAnchor>(count);
			for (int i = 0; i < count; i++)
			{
				var src = corpus[rng.Next(corpus.Count)];
				var q = Clone(src, "q" + i);
				switch (rng.Next(5))
				{
					case 0: q.MethodNameNorm += "x"; break;
					case 1: q.ReturnTypeNorm += "!"; break;
					case 2: q.Args.Add(new MethodAnchor.Arg { TypeNorm = "Int", NameNorm = "limit" }); break;
					case 3: if (q.Args.Count > 0) q.Args.RemoveAt(0); else q.ParentNameNorm += " v2"; break;
					default: break;   // без изменений — проверяются равные расстояния
				}
				res.Add(q);
			}
			return res;
		}

		internal static MethodAnchor Clone(MethodAnchor a, string id = null) => new MethodAnchor
		{
			Id = id ?? a.Id,
			File = a.File,
			StartOffset = a.StartOffset,
			EndOffset = a.EndOffset,
			OrdinalInParent = a.OrdinalInParent,
			MethodNameNorm = a.MethodNameNorm,
			ParentNameNorm = a.ParentNameNorm,
			ParentNameRaw = a.ParentNameRaw,
			ReturnTypeNorm = a.ReturnTypeNorm,
			Args = (a.Args ?? new List<MethodAnchor.Arg>()).Select(x => new MethodAnchor.Arg { TypeNorm = x.TypeNorm, NameNorm = x.NameNorm }).ToList(),
			BodySig = a.BodySig,
			NeighborBag = a.NeighborBag,
		};
	}
}
