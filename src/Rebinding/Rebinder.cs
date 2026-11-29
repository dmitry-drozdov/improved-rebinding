using System;
using System.Collections.Generic;
using System.Linq;

namespace ImprovedRebinding
{
	/// <summary>
	/// Параметры перепривязки. В статье заданы R и m, а τ = R · (1 − m) (формула (20)); здесь задаются τ и m, а R = τ / (1 − m) —
	/// в том же виде, в каком параметры задавались в экспериментах, чтобы результаты совпадали до последнего знака.
	/// </summary>
	public sealed class RebindParameters
	{
		public DistanceWeights Weights = DistanceWeights.GraphQL;
		public DistanceConstants Constants = DistanceConstants.Default;
		/// <summary>τ — порог автоматической перепривязки.</summary>
		public double Tau = 0.49;
		/// <summary>m — порог относительной разницы стоимостей.</summary>
		public double Margin = 0.30;
		/// <summary>R — радиус поиска и стоимость отказа.</summary>
		public double RejectCost => Tau / (1.0 - Margin);
		/// <summary>k — наибольшее число кандидатов точки из VP-дерева.</summary>
		public int K = 3;
		/// <summary>Компоненты не больше этого числа точек решаются перебором, более крупные — венгерским методом.</summary>
		public int EnumerateLimit = 10;
		/// <summary>T — параметр оценок уверенности.</summary>
		public double Temperature = AssignmentProbabilities.DefaultTemperature;
		/// <summary>Сколько назначений с наименьшей стоимостью показывать пользователю для ручного выбора.</summary>
		public int ShownAssignments = 3;
		/// <summary>Оценки уверенности: компоненты не больше этого числа точек — по всем назначениям.</summary>
		public int ConfidenceEnumerateLimit = AssignmentProbabilities.DefaultEnumerateLimit;
		/// <summary>Оценки уверенности более крупных компонент — по стольким назначениям наименьшей стоимости.</summary>
		public int ConfidenceVariants = AssignmentProbabilities.DefaultApproxVariants;

		/// <summary>Поля GraphQL-схем (подраздел 7.2): w по формуле (13), R = 0,70, m = 0,30 (τ = 0,49), k = 3, T = 0,20.</summary>
		public static RebindParameters GraphQL => new RebindParameters();

		/// <summary>Функции и методы Go (раздел 8): w по формуле (28), R = 0,50, m = 0,10 (τ = 0,45), k = 3.</summary>
		public static RebindParameters Go => new RebindParameters { Weights = DistanceWeights.Go, Tau = 0.45, Margin = 0.10 };
	}

	/// <summary>Исход для одной точки привязки.</summary>
	public sealed class PointResult
	{
		/// <summary>Номер точки в списке прежней версии.</summary>
		public int Point;
		/// <summary>true — перепривязана на этапе 2 (точное совпадение).</summary>
		public bool ExactMatch;
		/// <summary>Accepted — автоматическая перепривязка, Ambiguous — ручной выбор, Lost — вероятное удаление.</summary>
		public AssignmentRebind.Status Status;
		/// <summary>Элемент изменённой версии (номер в списке): у Accepted — новое место точки, у Ambiguous — кандидат из оптимального назначения; −1 — нет.</summary>
		public int Target = -1;
		public double Dist = double.NaN;
		/// <summary>Δ, формула (17).</summary>
		public double Delta = double.NaN;
		/// <summary>Δ / (Dist + Δ), формула (18).</summary>
		public double Ratio = double.NaN;
		/// <summary>Номер компоненты в <see cref="RebindResult.Components"/>; −1 у точного совпадения.</summary>
		public int Component = -1;
		/// <summary>Ближайшие элементы изменённой версии из VP-дерева (номер в списке, расстояние) по возрастанию расстояния.</summary>
		public List<(int Element, double Dist)> Candidates = new List<(int, double)>();
	}

	/// <summary>Одно назначение компоненты для ручного выбора.</summary>
	public sealed class AssignmentOption
	{
		/// <summary>Targets[i] — элемент изменённой версии для точки Points[i] компоненты, −1 — отказ.</summary>
		public int[] Targets = Array.Empty<int>();
		public double Cost;
		/// <summary>Conf(π, T), формула (21).</summary>
		public double Confidence;
	}

	/// <summary>Компонента связности графа кандидатов.</summary>
	public sealed class ComponentResult
	{
		public int Id;
		/// <summary>Номера точек компоненты в списке прежней версии по возрастанию.</summary>
		public List<int> Points = new List<int>();
		/// <summary>true — хотя бы одна точка не перепривязана автоматически: компонента показывается пользователю целиком.</summary>
		public bool ForUser;
		/// <summary>Число кандидатов компоненты (не дальше R).</summary>
		public int CandidateCount;
		/// <summary>Оценки посчитаны по всем назначениям (false — по назначениям наименьшей стоимости).</summary>
		public bool ExactConfidence;
		/// <summary>Сколько назначений учтено в оценках.</summary>
		public long VariantCount;
		/// <summary>Назначения с наименьшей стоимостью и их оценки уверенности; только у <see cref="ForUser"/>.</summary>
		public List<AssignmentOption> Options = new List<AssignmentOption>();
		/// <summary>Conf(a, b, T), формула (22): (точка, элемент изменённой версии или −1 для отказа) → оценка; только у <see cref="ForUser"/>.</summary>
		public Dictionary<(int Point, int Element), double> PairConfidence = new Dictionary<(int, int), double>();
	}

	public sealed class RebindResult
	{
		public double RejectCost;
		/// <summary>Исходы в порядке списка точек прежней версии.</summary>
		public List<PointResult> Points = new List<PointResult>();
		public List<ComponentResult> Components = new List<ComponentResult>();
	}

	/// <summary>
	/// Перепривязка по пяти этапам подраздела 4.3 статьи.
	///  1. Для элементов обеих версий строится контекст соседей (<see cref="NeighborContext"/>).
	///  2. Точки с точным совпадением контекстов заголовка и областей перепривязываются сразу (<see cref="ExactMatch"/>).
	///  3. По элементам изменённой версии, не занятым на этапе 2, строится VP-дерево (<see cref="VPTree{T}"/>); для каждой
	///     оставшейся точки находятся не более k ближайших кандидатов, в граф кандидатов попадают кандидаты не дальше R.
	///  4–5. В каждой компоненте графа выбирается назначение наименьшей стоимости с отказами, к его парам применяется правило
	///     автоматической перепривязки (<see cref="AssignmentRebind"/>). Для компонент, показываемых пользователю, считаются
	///     оценки уверенности назначений и пар (<see cref="AssignmentProbabilities"/>).
	/// </summary>
	public static class Rebinder
	{
		/// <summary>
		/// <paramref name="previous"/> — все элементы прежней версии кода (точки привязки), <paramref name="current"/> — все элементы
		/// изменённой версии. Контекст соседей строится у элементов обоих списков на месте. Результат зависит от порядка списков
		/// только при равных расстояниях и равных смещениях; для воспроизводимости элементы удобно подавать в порядке обхода
		/// файлов (путь файла, затем смещение).
		/// </summary>
		public static RebindResult Rebind(IReadOnlyList<MethodAnchor> previous, IReadOnlyList<MethodAnchor> current, RebindParameters? parameters = null)
		{
			var p = parameters ?? RebindParameters.GraphQL;
			double R = p.RejectCost;
			var prev = (previous ?? Array.Empty<MethodAnchor>()).ToList();
			var cur = (current ?? Array.Empty<MethodAnchor>()).ToList();
			var res = new RebindResult { RejectCost = R };
			if (prev.Count == 0) return res;

			// этап 1: контекст соседей
			NeighborContext.Build(prev, p.Constants);
			NeighborContext.Build(cur, p.Constants);

			// этап 2: точное совпадение
			var exact = cur.Count > 0 ? ExactMatch.Match(prev, cur) : Enumerable.Repeat(-1, prev.Count).ToArray();
			var claimed = new bool[cur.Count];
			foreach (var e in exact) if (e >= 0) claimed[e] = true;

			// этап 3: VP-дерево по свободным элементам и k ближайших кандидатов
			var rest = Enumerable.Range(0, cur.Count).Where(i => !claimed[i]).ToList();   // номер в дереве → номер в cur
			Func<MethodAnchor, MethodAnchor, double> dist = (a, b) => Distance.Dist(a, b, p.Weights, p.Constants);
			var tree = rest.Count > 0 ? new VPTree<MethodAnchor>(rest.Select(i => cur[i]).ToList(), dist, 42) : null;

			var pointResults = new PointResult[prev.Count];
			var points = new List<AssignmentRebind.Point>();
			for (int q = 0; q < prev.Count; q++)
			{
				if (exact[q] >= 0)
				{
					pointResults[q] = new PointResult
					{
						Point = q, ExactMatch = true, Status = AssignmentRebind.Status.Accepted, Target = exact[q],
						Dist = 0.0, Delta = double.PositiveInfinity, Ratio = 1.0,
					};
					continue;
				}
				var knn = tree == null ? new List<VPTree<MethodAnchor>.KNNResult>() : tree.KNearest(prev[q], p.K);
				var pt = new AssignmentRebind.Point { Index = q };
				foreach (var r in knn) pt.Candidates.Add(new AssignmentRebind.Candidate(r.Index, r.Dist));
				points.Add(pt);
				pointResults[q] = new PointResult { Point = q, Candidates = knn.Select(r => (rest[r.Index], r.Dist)).ToList() };
			}

			// этапы 4–5: назначение с отказом по компонентам и правило автоматической перепривязки
			var solved = AssignmentRebind.Solve(points, new AssignmentRebind.Options
			{
				Tau = p.Tau,
				Margin = p.Margin,
				RejectCost = R,
				EnumerateLimit = p.EnumerateLimit,
				KBest = 0,   // назначения для показа и их оценки считаются ниже, только для компонент, показываемых пользователю
			});
			var decisionOf = solved.Decisions.ToDictionary(d => d.Point, d => d);
			foreach (var d in solved.Decisions)
			{
				var pr = pointResults[d.Point];
				pr.Status = d.Status;
				pr.Target = d.Candidate >= 0 ? rest[d.Candidate] : -1;
				pr.Dist = d.Dist;
				pr.Delta = d.Delta;
				pr.Ratio = d.Ratio;
				pr.Component = d.Component;
			}

			var pointByIndex = points.ToDictionary(x => x.Index, x => x);
			foreach (var comp in solved.Components)
			{
				var cr = new ComponentResult
				{
					Id = comp.Id,
					Points = comp.Points.ToList(),
					CandidateCount = comp.CandidateCount,
					ForUser = comp.Points.Any(q => decisionOf[q].Status != AssignmentRebind.Status.Accepted),
				};
				res.Components.Add(cr);
				if (cr.ForUser)
					AddConfidence(cr, pointByIndex, rest, R, p);
			}

			res.Points = pointResults.ToList();
			return res;
		}

		/// <summary>
		/// Оценки уверенности компоненты (подраздел 6.3): рёбра — кандидаты не дальше R; кандидаты нумеруются в порядке
		/// первого появления (точки по возрастанию номера, кандидаты точки по возрастанию (d, номер)).
		/// </summary>
		static void AddConfidence(ComponentResult cr, Dictionary<int, AssignmentRebind.Point> pointByIndex, List<int> rest, double R, RebindParameters p)
		{
			var candIds = new List<int>();                 // номер кандидата в оценках → номер в дереве
			var candIndex = new Dictionary<int, int>();
			var edges = new List<IReadOnlyList<(int Cand, double Dist)>>();
			foreach (int q in cr.Points)
			{
				var best = new Dictionary<int, double>();
				foreach (var c in pointByIndex[q].Candidates)
				{
					if (c == null || double.IsNaN(c.Dist) || c.Dist > R) continue;
					if (!best.TryGetValue(c.Index, out var dd) || c.Dist < dd) best[c.Index] = c.Dist;
				}
				var list = new List<(int Cand, double Dist)>();
				foreach (var kv in best.OrderBy(e => e.Value).ThenBy(e => e.Key))
				{
					if (!candIndex.TryGetValue(kv.Key, out int ci)) { ci = candIds.Count; candIndex[kv.Key] = ci; candIds.Add(kv.Key); }
					list.Add((ci, kv.Value));
				}
				edges.Add(list);
			}

			var distr = AssignmentProbabilities.Component(edges, p.Temperature, R, null, p.ShownAssignments,
				p.ConfidenceEnumerateLimit, p.ConfidenceVariants);
			int Element(int ci) => ci == AssignmentProbabilities.None ? -1 : rest[candIds[ci]];

			cr.ExactConfidence = distr.Exact;
			cr.VariantCount = distr.VariantCount;
			for (int i = 0; i < cr.Points.Count; i++)
				foreach (var kv in distr.Rows[i])
					cr.PairConfidence[(cr.Points[i], Element(kv.Key))] = kv.Value;
			foreach (var v in distr.Top)
				cr.Options.Add(new AssignmentOption { Targets = v.Choice.Select(Element).ToArray(), Cost = v.Cost, Confidence = v.P });
		}
	}
}
