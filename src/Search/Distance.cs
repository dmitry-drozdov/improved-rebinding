using System;
using System.Collections.Generic;

namespace ImprovedRebinding
{
	/// <summary>Вектор весов w поконтекстных расстояний (формулы (13) и (28) статьи). Компоненты неотрицательны, сумма равна 1.</summary>
	public sealed class DistanceWeights
	{
		public double Name = 0.20;
		public double Args = 0.10;
		public double ReturnType = 0.20;
		public double Parent = 0.15;
		public double Neighbors = 0.35;
		/// <summary>Вес внутреннего контекста (сигнатуры тела); у GraphQL — 0, компонента не вычисляется.</summary>
		public double Body = 0.0;

		/// <summary>Поля GraphQL-схем, формула (13): w = (0,20; 0,10; 0,20; 0,15; 0,35).</summary>
		public static DistanceWeights GraphQL => new DistanceWeights();

		/// <summary>
		/// Функции и методы Go, формула (28). Значения — с шестью знаками, как при подборе; в статье они округлены до сотых
		/// с сохранением суммы: (0,23; 0,27; 0,21; 0,05; 0,06; 0,18).
		/// </summary>
		public static DistanceWeights Go => new DistanceWeights
		{
			Name = 0.230735,
			Args = 0.264542,
			ReturnType = 0.210797,
			Parent = 0.047791,
			Neighbors = 0.063353,
			Body = 0.182782,
		};
	}

	/// <summary>
	/// Постоянные функции расстояния из подраздела 5.2. Значения по умолчанию — значения статьи. Каждая компонента остаётся
	/// метрикой при неотрицательных постоянных и Gamma ≥ (1 + Beta) / 2 (см. <see cref="Distance.ArgsDist"/>).
	/// </summary>
	public sealed class DistanceConstants
	{
		/// <summary>α в формуле (4): вес второго слагаемого StringDist.</summary>
		public double Alpha = 0.1;
		/// <summary>λ в формуле (4): порог усечения второго слагаемого — λ·s.</summary>
		public int Lambda = 4;
		/// <summary>s для имён элементов, аргументов и родительского типа.</summary>
		public int NameScale = 8;
		/// <summary>s для типов аргументов и результата.</summary>
		public int TypeScale = 16;
		/// <summary>β в формуле (5): вес различия имён аргументов.</summary>
		public double Beta = 0.5;
		/// <summary>γ в формуле (6): штраф за аргумент без пары.</summary>
		public double Gamma = 1.0;
		/// <summary>Число пар аргументов в нормирующем делителе формулы (6): 8·(1 + β).</summary>
		public int ArgMaxCount = 8;
		/// <summary>η в формуле (9): вклад описания соседа без имени.</summary>
		public double Eta = 0.25;
		/// <summary>θ в формуле (9): вклад описания соседа с его смещением.</summary>
		public double Theta = 0.20;
		/// <summary>δ: соседи берутся не дальше δ позиций в каждую сторону.</summary>
		public int Delta = 4;

		public static DistanceConstants Default { get; } = new DistanceConstants();
	}

	/// <summary>
	/// Расстояние между контекстными описаниями элементов кода (подраздел 5.2 и раздел 8 статьи). Итоговое расстояние
	/// <see cref="Dist"/> — взвешенная сумма метрик с постоянными весами, поэтому оно само является метрикой и удовлетворяет
	/// неравенству треугольника, на котором основано отсечение ветвей VP-дерева.
	/// </summary>
	public static class Distance
	{
		/// <summary>Расстояние Левенштейна.</summary>
		public static int Lev(string a, string b)
		{
			if (a == null) a = "";
			if (b == null) b = "";
			if (a == (object)b) return 0;
			int n = a.Length, m = b.Length;
			if (n == 0) return m;
			if (m == 0) return n;

			var dp = new int[m + 1];
			for (int j = 0; j <= m; j++) dp[j] = j;

			for (int i = 1; i <= n; i++)
			{
				int prev = dp[0];
				dp[0] = i;
				for (int j = 1; j <= m; j++)
				{
					int tmp = dp[j];
					int cost = a[i - 1] == b[j - 1] ? 0 : 1;
					int del = dp[j] + 1;
					int ins = dp[j - 1] + 1;
					int sub = prev + cost;
					int v = del < ins ? del : ins;
					dp[j] = v < sub ? v : sub;
					prev = tmp;
				}
			}
			return dp[m];
		}

		/// <summary>
		/// StringDist(x, y, s), формула (4): (1 − α)·min{Lev, s}/s + α·min{Lev, λs}/(λs). Значение в [0, 1]. Усечение постоянной
		/// и деление на постоянную сохраняют метрические свойства расстояния Левенштейна, выпуклая комбинация — тоже.
		/// </summary>
		public static double StringDist(string x, string y, int s, DistanceConstants? c = null)
		{
			c ??= DistanceConstants.Default;
			if (s <= 0) s = 1;
			int lambda = c.Lambda < 1 ? 1 : c.Lambda;

			int dRaw = Lev(x, y);
			int dFine = dRaw > s ? s : dRaw;
			int coarseCap = s * lambda;
			int dCoarse = dRaw > coarseCap ? coarseCap : dRaw;

			double fine = (double)dFine / (double)s;
			double coarse = (double)dCoarse / (double)coarseCap;
			double fineW = 1.0 - c.Alpha;
			return fineW * fine + (1.0 - fineW) * coarse;
		}

		/// <summary>PairCost(u, v), формула (5): StringDist типов (s = 16) + β · StringDist имён (s = 8); значение в [0, 1 + β].</summary>
		public static double PairCost(MethodAnchor.Arg u, MethodAnchor.Arg v, DistanceConstants? c = null)
		{
			c ??= DistanceConstants.Default;
			double dt = StringDist(u != null ? u.TypeNorm : "", v != null ? v.TypeNorm : "", c.TypeScale, c);
			double dn = StringDist(u != null ? u.NameNorm : "", v != null ? v.NameNorm : "", c.NameScale, c);
			return dt + c.Beta * dn;
		}

		/// <summary>
		/// ArgsDist(A, B), формула (6). Аргументы сопоставляются венгерским методом с наименьшей суммарной стоимостью PairCost
		/// без учёта порядка; аргументы большего набора, оставшиеся без пары, сопоставляются фиктивным элементам по цене γ.
		/// Результат делится на постоянную 8·(1 + β) и усекается до 1.
		///
		/// Метричность: наименьшая стоимость сопоставления наборов со штрафом γ за каждый элемент без пары — метрика на конечных
		/// наборах (Ramon, Bruynooghe, 2001). Если γ не меньше половины наибольшей стоимости пары, оптимальное сопоставление можно
		/// считать полным, и венгерский метод на дополненной матрице вычисляет именно эту величину; здесь max PairCost = 1 + β = 1,5 ≤ 2γ = 2.
		/// Деление на постоянную и усечение постоянной метрические свойства сохраняют.
		/// </summary>
		public static double ArgsDist(List<MethodAnchor.Arg> A, List<MethodAnchor.Arg> B, DistanceConstants? c = null)
		{
			c ??= DistanceConstants.Default;
			if (A == null) A = new List<MethodAnchor.Arg>();
			if (B == null) B = new List<MethodAnchor.Arg>();
			int n = A.Count > B.Count ? A.Count : B.Count;
			if (n == 0) return 0.0;

			var C = new double[n, n];
			for (int i = 0; i < n; i++)
				for (int j = 0; j < n; j++)
				{
					bool ai = i < A.Count, bj = j < B.Count;
					C[i, j] = ai && bj ? PairCost(A[i], B[j], c) : c.Gamma;
				}

			double total = Hungarian.MinCost(C);

			int aMax = c.ArgMaxCount < 1 ? 1 : c.ArgMaxCount;
			double denom = aMax * (1.0 + c.Beta);
			if (total > denom) total = denom;
			return total / denom;
		}

		/// <summary>
		/// JaccardDist(N_a, N_b), формула (11): взвешенное расстояние Жаккара 1 − Σ min / Σ max по описаниям обоих контекстов
		/// соседей; два пустых контекста — 0. Метрика при неотрицательных весах (Kosub, 2019).
		/// </summary>
		public static double JaccardDist(IDictionary<string, double>? A, IDictionary<string, double>? B)
		{
			int ac = (A != null) ? A.Count : 0;
			int bc = (B != null) ? B.Count : 0;
			if (ac == 0 && bc == 0) return 0.0;

			double minSum = 0.0, maxSum = 0.0;

			if (ac < bc)
			{
				var keys = new HashSet<string>(B!.Keys);
				if (A != null) foreach (var kv in A)
					{
						double a = kv.Value, b;
						if (B.TryGetValue(kv.Key, out b))
						{
							minSum += (a < b ? a : b);
							maxSum += (a > b ? a : b);
							keys.Remove(kv.Key);
						}
						else maxSum += a;
					}
				foreach (var k in keys) maxSum += B[k];
			}
			else
			{
				var keys = new HashSet<string>(A != null ? A.Keys : new string[0]);
				if (B != null) foreach (var kv in B)
					{
						double b = kv.Value;
						if (A != null && A.TryGetValue(kv.Key, out double a))
						{
							minSum += (a < b ? a : b);
							maxSum += (a > b ? a : b);
							keys.Remove(kv.Key);
						}
						else maxSum += b;
					}
				foreach (var k in keys) maxSum += A![k];
			}
			if (maxSum <= 0) return 0.0;
			return 1.0 - (minSum / maxSum);
		}

		/// <summary>
		/// Вектор поконтекстных расстояний d_ab, формула (12), с шестой компонентой — расстоянием сигнатур тела (формула (27)):
		/// [имя, аргументы, тип результата, родительский тип, соседи, тело].
		/// </summary>
		public static double[] Components(MethodAnchor a, MethodAnchor b, DistanceConstants? c = null)
		{
			c ??= DistanceConstants.Default;
			return new[]
			{
				StringDist(a?.MethodNameNorm ?? "", b?.MethodNameNorm ?? "", c.NameScale, c),
				ArgsDist(a?.Args, b?.Args, c),
				StringDist(a?.ReturnTypeNorm ?? "", b?.ReturnTypeNorm ?? "", c.TypeScale, c),
				StringDist(a?.ParentNameNorm ?? "", b?.ParentNameNorm ?? "", c.NameScale, c),
				JaccardDist(a?.NeighborBag, b?.NeighborBag),
				BodySignature.HDist(a?.BodySig, b?.BodySig),
			};
		}

		/// <summary>Dist(a, b) = d_ab · w, формулы (13) и (28). Значение в [0, 1].</summary>
		public static double Dist(MethodAnchor a, MethodAnchor b, DistanceWeights w, DistanceConstants? c = null)
		{
			c ??= DistanceConstants.Default;
			double dName = StringDist(a?.MethodNameNorm ?? "", b?.MethodNameNorm ?? "", c.NameScale, c);
			double dArgs = ArgsDist(a?.Args, b?.Args, c);
			double dRet = StringDist(a?.ReturnTypeNorm ?? "", b?.ReturnTypeNorm ?? "", c.TypeScale, c);
			double dParent = StringDist(a?.ParentNameNorm ?? "", b?.ParentNameNorm ?? "", c.NameScale, c);
			double dNeigh = JaccardDist(a?.NeighborBag, b?.NeighborBag);

			double total =
				w.Name * dName
				+ w.Args * dArgs
				+ w.ReturnType * dRet
				+ w.Parent * dParent
				+ w.Neighbors * dNeigh;
			if (w.Body > 0)
				total += w.Body * BodySignature.HDist(a?.BodySig, b?.BodySig);
			return total;
		}
	}
}
