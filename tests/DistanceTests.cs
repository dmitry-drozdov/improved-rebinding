using System;
using System.Collections.Generic;
using System.Linq;
using ImprovedRebinding;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ImprovedRebinding.Tests
{
	/// <summary>Функция расстояния (подраздел 5.2): значения формул и аксиомы метрики на реальном корпусе.</summary>
	[TestClass]
	public class DistanceTests
	{
		private const double Eps = 1e-12;

		private static bool Violates(double dab, double dbc, double dac) => dac > dab + dbc + Eps;

		private static MethodAnchor.Arg Arg(string type, string name) => new MethodAnchor.Arg { TypeNorm = type, NameNorm = name };

		[TestMethod]
		public void StringDist_Follows_Formula_4()
		{
			// Lev = 1, s = 8: 0,9 · 1/8 + 0,1 · 1/32
			Assert.AreEqual(0.9 / 8 + 0.1 / 32, Distance.StringDist("user", "users", 8), Eps);
			// Lev = 20 > s = 8: первое слагаемое усечено до 1, второе — 20/32
			Assert.AreEqual(0.9 + 0.1 * 20 / 32, Distance.StringDist("a", new string('b', 20), 8), Eps);
			// Lev ≥ λ·s: оба слагаемых усечены
			Assert.AreEqual(1.0, Distance.StringDist("", new string('b', 40), 8), Eps);
			Assert.AreEqual(0.0, Distance.StringDist("same", "same", 16), Eps);
		}

		[TestMethod]
		public void ArgsDist_Ignores_Order_And_Penalizes_Unmatched_Arguments()
		{
			var ab = new List<MethodAnchor.Arg> { Arg("Int", "a"), Arg("String", "b") };
			var ba = new List<MethodAnchor.Arg> { Arg("String", "b"), Arg("Int", "a") };
			Assert.AreEqual(0.0, Distance.ArgsDist(ab, ba), Eps);
			// один аргумент без пары: γ / (8 · (1 + β)) = 1 / 12
			Assert.AreEqual(1.0 / 12, Distance.ArgsDist(ab, ab.Take(1).ToList()), Eps);
			Assert.AreEqual(0.0, Distance.ArgsDist(new List<MethodAnchor.Arg>(), null), Eps);
		}

		[TestMethod]
		public void Weights_Sum_To_One()
		{
			foreach (var w in new[] { DistanceWeights.GraphQL, DistanceWeights.Go })
				Assert.AreEqual(1.0, w.Name + w.Args + w.ReturnType + w.Parent + w.Neighbors + w.Body, 1e-9);
		}

		[TestMethod]
		public void BodySignature_Distance_Is_Share_Of_Differing_Values()
		{
			var a = BodySignature.Compute("x := f(y)\nreturn x + 1");
			var b = BodySignature.Compute("x := f(y)\nreturn x + 1 // комментарий не учитывается");
			var c = BodySignature.Compute("for i := range items { total += i }");
			Assert.AreEqual(BodySignature.Bytes, a.Length);
			Assert.AreEqual(0.0, BodySignature.HDist(a, b), Eps);
			Assert.IsTrue(BodySignature.HDist(a, c) > 0.5);
			Assert.AreEqual(1.0, BodySignature.HDist(a, null), Eps);
			Assert.AreEqual(0.0, BodySignature.HDist(null, null), Eps);
			Assert.IsNull(BodySignature.Compute("  // только комментарий"));
		}

		[TestMethod]
		public void ArgsDist_Triangle_Inequality_On_Structured_Triples()
		{
			// A = (x), B = (x, y), C = (y): нормировка на max(|A|, |B|) нарушала бы неравенство треугольника, постоянный делитель — нет
			var x = Arg("map[string]interface{}", "payload");
			var y = Arg("int32", "ctx");
			var A = new List<MethodAnchor.Arg> { x };
			var B = new List<MethodAnchor.Arg> { x, y };
			var C = new List<MethodAnchor.Arg> { y };
			Assert.IsFalse(Violates(Distance.ArgsDist(A, B), Distance.ArgsDist(B, C), Distance.ArgsDist(A, C)));

			var args = Corpus.Load(false).Where(a => a.Args != null).SelectMany(a => a.Args)
				.GroupBy(a => a.TypeNorm + "\u0001" + a.NameNorm).Select(g => g.First())
				.OrderBy(a => a.TypeNorm + "\u0001" + a.NameNorm, StringComparer.Ordinal).ToList();
			Assert.IsTrue(args.Count > 100, "Мало различных аргументов в корпусе");
			var rng = new Random(42);
			int violations = 0;
			for (int t = 0; t < 5000; t++)
			{
				var u = args[rng.Next(args.Count)];
				var v = args[rng.Next(args.Count)];
				if (ReferenceEquals(u, v)) { t--; continue; }
				A = new List<MethodAnchor.Arg> { u };
				B = new List<MethodAnchor.Arg> { u, v };
				C = new List<MethodAnchor.Arg> { v };
				if (Violates(Distance.ArgsDist(A, B), Distance.ArgsDist(B, C), Distance.ArgsDist(A, C))) violations++;
			}
			Assert.AreEqual(0, violations);
		}

		[TestMethod]
		public void Dist_Satisfies_Metric_Axioms_On_Random_Triples_Of_Real_Fields()
		{
			var corpus = Corpus.Load();
			var w = DistanceWeights.GraphQL;
			var rng = new Random(42);
			int n = 100_000, violations = 0, asymmetries = 0;
			for (int t = 0; t < n; t++)
			{
				var a = corpus[rng.Next(corpus.Count)];
				var b = corpus[rng.Next(corpus.Count)];
				var c = corpus[rng.Next(corpus.Count)];
				double dab = Distance.Dist(a, b, w), dbc = Distance.Dist(b, c, w), dac = Distance.Dist(a, c, w);
				if (Violates(dab, dbc, dac)) violations++;
				if (Math.Abs(dab - Distance.Dist(b, a, w)) > 1e-9) asymmetries++;
				Assert.IsTrue(dab >= 0 && dab <= 1.0 + Eps, "Расстояние должно лежать в [0, 1]");
			}
			Assert.AreEqual(0, violations, "Неравенство треугольника нарушено");
			Assert.AreEqual(0, asymmetries, "Симметрия нарушена");
			foreach (var a in corpus.Take(200))
				Assert.AreEqual(0.0, Distance.Dist(a, a, w), Eps);
		}

		[TestMethod]
		public void Dist_Triangle_Inequality_On_Arity_Mutation_Triples()
		{
			// «элемент, тот же элемент с добавленным аргументом, другой элемент с этим аргументом» — рисунок добавления и удаления аргумента
			var corpus = Corpus.Load();
			var withArgs = corpus.Where(a => a.Args != null && a.Args.Count > 0).ToList();
			var pool = withArgs.SelectMany(a => a.Args).ToList();
			var w = DistanceWeights.GraphQL;
			var rng = new Random(7);
			int violations = 0;
			for (int t = 0; t < 20_000; t++)
			{
				var a = withArgs[rng.Next(withArgs.Count)];
				var extra = pool[rng.Next(pool.Count)];
				var b = Corpus.Clone(a, a.Id + "'"); b.Args.Add(extra);
				var c = Corpus.Clone(withArgs[rng.Next(withArgs.Count)]); c.Args = new List<MethodAnchor.Arg> { extra };
				if (Violates(Distance.Dist(a, b, w), Distance.Dist(b, c, w), Distance.Dist(a, c, w))) violations++;
			}
			Assert.AreEqual(0, violations);
		}

		[TestMethod]
		public void Components_Weighted_By_W_Give_Dist()
		{
			var corpus = Corpus.Load();
			var rng = new Random(3);
			foreach (var w in new[] { DistanceWeights.GraphQL, DistanceWeights.Go })
				for (int t = 0; t < 1000; t++)
				{
					var a = corpus[rng.Next(corpus.Count)];
					var b = corpus[rng.Next(corpus.Count)];
					var d = Distance.Components(a, b);
					double expected = w.Name * d[0] + w.Args * d[1] + w.ReturnType * d[2] + w.Parent * d[3] + w.Neighbors * d[4] + w.Body * d[5];
					Assert.AreEqual(expected, Distance.Dist(a, b, w), 1e-12);
				}
		}
	}
}
