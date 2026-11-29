using System;

namespace ImprovedRebinding
{
	/// <summary>
	/// Венгерский метод (Kuhn, 1955) для квадратной матрицы стоимостей, O(n³). Используется дважды: при сопоставлении
	/// аргументов в <see cref="Distance.ArgsDist"/> и при решении задачи о назначениях в <see cref="AssignmentRebind"/>.
	/// </summary>
	public static class Hungarian
	{
		/// <summary>Наименьшая суммарная стоимость назначения строк столбцам; матрица N×N (N ≥ 1), стоимости ≥ 0.</summary>
		public static double MinCost(double[,] cost) => Solve(cost, null);

		/// <summary>
		/// Наименьшая суммарная стоимость назначения строк столбцам; если передан <paramref name="rowToCol"/> (длина N),
		/// в него записывается само назначение: rowToCol[i] — столбец строки i. Результат зависит только от матрицы
		/// (при равных стоимостях — первое найденное назначение).
		/// </summary>
		public static double Solve(double[,] cost, int[]? rowToCol)
		{
			int n = cost.GetLength(0);
			if (cost.GetLength(1) != n) throw new ArgumentException("Hungarian.Solve expects a square matrix");
			var u = new double[n + 1];
			var v = new double[n + 1];
			var p = new int[n + 1];
			var way = new int[n + 1];

			for (int i = 1; i <= n; i++)
			{
				p[0] = i;
				int j0 = 0;
				var minv = new double[n + 1];
				var used = new bool[n + 1];
				for (int j = 0; j <= n; j++) { minv[j] = double.PositiveInfinity; used[j] = false; }

				do
				{
					used[j0] = true;
					int i0 = p[j0], j1 = 0;
					double delta = double.PositiveInfinity;
					for (int j = 1; j <= n; j++)
					{
						if (used[j]) continue;
						double cur = cost[i0 - 1, j - 1] - u[i0] - v[j];
						if (cur < minv[j]) { minv[j] = cur; way[j] = j0; }
						if (minv[j] < delta) { delta = minv[j]; j1 = j; }
					}
					for (int j = 0; j <= n; j++)
					{
						if (used[j]) { u[p[j]] += delta; v[j] -= delta; }
						else { minv[j] -= delta; }
					}
					j0 = j1;
				} while (p[j0] != 0);

				do
				{
					int j1 = way[j0];
					p[j0] = p[j1];
					j0 = j1;
				} while (j0 != 0);
			}

			double total = 0.0;
			for (int j = 1; j <= n; j++)
			{
				if (p[j] == 0) continue;
				if (rowToCol != null) rowToCol[p[j] - 1] = j - 1;
				total += cost[p[j] - 1, j - 1];
			}
			return total;
		}
	}
}
