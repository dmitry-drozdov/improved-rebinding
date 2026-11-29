using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ImprovedRebinding;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static ImprovedRebinding.AssignmentRebind;

namespace ImprovedRebinding.Tests
{
	/// <summary>Перепривязка целиком (подраздел 4.3) на примере из README: тип User до и после коммита.</summary>
	[TestClass]
	public class RebinderTests
	{
		private static Tuple<string, string> Arg(string type, string name) => Tuple.Create(type, name);

		private static MethodAnchor Field(string version, int ordinal, int offset, string name, string type, params Tuple<string, string>[] args)
			=> MethodAnchor.FromRaw($"{version}:User.{name}", offset, offset + 20, name, args, new[] { type }, "User", "schema.graphql", ordinal);

		/// <summary>
		/// type User { id: ID!  name: String  email: String  age: Int  posts(first: Int): [Post!]! }
		/// </summary>
		internal static List<MethodAnchor> Before() => new List<MethodAnchor>
		{
			Field("old", 0, 10, "id", "ID!"),
			Field("old", 1, 30, "name", "String"),
			Field("old", 2, 50, "email", "String"),
			Field("old", 3, 70, "age", "Int"),
			Field("old", 4, 90, "posts", "[Post!]!", Arg("Int", "first")),
		};

		/// <summary>
		/// type User { id: ID!  fullName: String  email: String  posts(first: Int, after: String): [Post!]! }
		/// name переименовано в fullName, age удалено, у posts добавлен аргумент after.
		/// </summary>
		internal static List<MethodAnchor> After() => new List<MethodAnchor>
		{
			Field("new", 0, 10, "id", "ID!"),
			Field("new", 1, 30, "fullName", "String"),
			Field("new", 2, 54, "email", "String"),
			Field("new", 3, 74, "posts", "[Post!]!", Arg("Int", "first"), Arg("String", "after")),
		};

		[TestMethod]
		public void Readme_Example()
		{
			var before = Before();
			var after = After();
			var r = Rebinder.Rebind(before, after, RebindParameters.GraphQL);
			Print(r, before, after);

			var id = r.Points[0]; var name = r.Points[1]; var email = r.Points[2]; var age = r.Points[3]; var posts = r.Points[4];
			Assert.IsTrue(id.ExactMatch && id.Target == 0);
			Assert.IsTrue(email.ExactMatch && email.Target == 2);

			// name → fullName: d = 0,301 ≤ τ, Δ = 0,174, Δ/(d + Δ) = 0,366 ≥ m
			Assert.AreEqual(Status.Accepted, name.Status);
			Assert.AreEqual(1, name.Target);
			Assert.AreEqual(0.301, name.Dist, 5e-4);
			Assert.AreEqual(0.366, name.Ratio, 5e-4);
			// posts: сигнатура изменилась (добавлен аргумент), поэтому точного совпадения нет; перепривязка через VP-дерево
			Assert.IsFalse(posts.ExactMatch);
			Assert.AreEqual(Status.Accepted, posts.Status);
			Assert.AreEqual(3, posts.Target);
			// age удалено: в оптимальном назначении — отказ, но кандидат posts ближе τ (0,429), поэтому решение за пользователем
			Assert.AreEqual(Status.Ambiguous, age.Status);
			Assert.AreEqual(-1, age.Target);
			Assert.AreEqual(0.429, age.Candidates[0].Dist, 5e-4);

			// name, age и posts конкурируют за fullName и posts — одна компонента, она показывается пользователю целиком
			var comp = r.Components.Single(c => c.ForUser);
			CollectionAssert.AreEqual(new[] { 1, 3, 4 }, comp.Points);
			Assert.AreEqual(3, comp.Options.Count);
			Assert.AreEqual(1.263, comp.Options[0].Cost, 5e-4);
			CollectionAssert.AreEqual(new[] { 1, -1, 3 }, comp.Options[0].Targets);
			foreach (int q in comp.Points)
				Assert.AreEqual(1.0, comp.PairConfidence.Where(kv => kv.Key.Point == q).Sum(kv => kv.Value), 1e-12);
			Assert.AreEqual(0.538, comp.PairConfidence[(3, -1)], 5e-4, "у age наибольшая оценка — у отказа");
		}

		[TestMethod]
		public void Unchanged_Code_Is_Rebound_By_Exact_Match()
		{
			var corpus = Corpus.Load(false);
			var r = Rebinder.Rebind(corpus, corpus.Select(a => Corpus.Clone(a)).ToList());
			Assert.IsTrue(r.Points.All(p => p.ExactMatch && p.Target == p.Point));
			Assert.AreEqual(0, r.Components.Count);
		}

		[TestMethod]
		public void Presets_Match_The_Article()
		{
			Assert.AreEqual(0.70, RebindParameters.GraphQL.RejectCost, 1e-12);
			Assert.AreEqual(0.50, RebindParameters.Go.RejectCost, 1e-12);
			Assert.AreEqual(3, RebindParameters.GraphQL.K);
			Assert.AreEqual(0.0, RebindParameters.GraphQL.Weights.Body);
			Assert.IsTrue(RebindParameters.Go.Weights.Body > 0);
		}

		private static void Print(RebindResult r, List<MethodAnchor> before, List<MethodAnchor> after)
		{
			string Show(int i) => i < 0 ? "—" : after[i].MethodNameNorm;
			foreach (var p in r.Points)
				Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0,-6} exact={1} {2,-9} → {3,-10} d={4:F3} Δ={5:F3} ratio={6:F3} cands={7}",
					before[p.Point].MethodNameNorm, p.ExactMatch, p.Status, Show(p.Target), p.Dist, p.Delta, p.Ratio,
					string.Join(", ", p.Candidates.Select(c => string.Format(CultureInfo.InvariantCulture, "{0} {1:F3}", Show(c.Element), c.Dist)))));
			foreach (var c in r.Components.Where(c => c.ForUser))
			{
				foreach (var o in c.Options)
					Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  option cost={0:F3} conf={1:F3}: {2}", o.Cost, o.Confidence,
						string.Join(", ", o.Targets.Select((t, k) => before[c.Points[k]].MethodNameNorm + "→" + Show(t)))));
				foreach (var kv in c.PairConfidence.OrderBy(x => x.Key.Point).ThenByDescending(x => x.Value))
					Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  pair {0}→{1}: {2:F3}", before[kv.Key.Point].MethodNameNorm, Show(kv.Key.Element), kv.Value));
			}
		}
	}
}
