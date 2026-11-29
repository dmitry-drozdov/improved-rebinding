using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ImprovedRebinding
{
	/// <summary>
	/// Контекст соседей N_a (подраздел 5.2 статьи, формулы (8)–(10)): взвешенный набор описаний заголовков элементов того же
	/// файла и родительского типа, расположенных не дальше δ позиций до и после элемента.
	///
	/// Для каждого соседа c на расстоянии |Δ| позиций в набор добавляются три описания:
	///  * Hdr(c) — полное описание заголовка, вес Rarity(Hdr(c)) / (1 + |Δ|);
	///  * HdrNoName(c) — описание без имени, вес η · Rarity(HdrNoName(c)) / (1 + |Δ|);
	///  * HdrPos(a, c) — полное описание со знаковым смещением («L2|…» — второй сосед слева), вес θ · Rarity(Hdr(c)) / (1 + |Δ|).
	/// Rarity(h) = ln(1 + |U| / Count(U, h)) — сглаженная обратная документная частота описания h среди элементов набора U.
	///
	/// Контекст однозначно вычисляется по контекстам заголовка соседей, поэтому в файл разметки не записывается и строится
	/// заново после загрузки (подраздел 4.2).
	/// </summary>
	public static class NeighborContext
	{
		/// <summary>Hdr(c): имя, тип результата и типы аргументов без учёта порядка — «имя|тип результата|тип1,тип2».</summary>
		public static string Header(MethodAnchor m)
		{
			var sb = new StringBuilder(256);
			sb.Append(m.MethodNameNorm ?? string.Empty);
			sb.Append('|').Append(m.ReturnTypeNorm ?? string.Empty).Append('|');
			AppendSortedArgTypes(sb, m);
			return sb.ToString();
		}

		/// <summary>HdrNoName(c): тип результата и типы аргументов без учёта порядка — «тип результата|тип1,тип2».</summary>
		public static string HeaderWithoutName(MethodAnchor m)
		{
			var sb = new StringBuilder(192);
			sb.Append(m.ReturnTypeNorm ?? string.Empty).Append('|');
			AppendSortedArgTypes(sb, m);
			return sb.ToString();
		}

		static void AppendSortedArgTypes(StringBuilder sb, MethodAnchor m)
		{
			int argc = m.Args?.Count ?? 0;
			if (argc == 0) return;
			var types = new List<string>(argc);
			for (int i = 0; i < argc; i++) types.Add(m.Args![i].TypeNorm ?? string.Empty);
			types.Sort(StringComparer.Ordinal);
			for (int i = 0; i < types.Count; i++)
			{
				if (i > 0) sb.Append(',');
				sb.Append(types[i]);
			}
		}

		/// <summary>
		/// Строит контекст соседей (<see cref="MethodAnchor.NeighborBag"/>) у всех элементов набора на месте. Набор — все элементы
		/// одной версии кода: по нему считается Rarity, внутри него ищутся соседи. Соседи — элементы с тем же файлом и тем же
		/// нормализованным родительским типом; порядок — по OrdinalInParent (если он задан хотя бы у одного элемента группы),
		/// иначе по StartOffset. У элемента без соседей контекст пуст (null).
		/// </summary>
		public static void Build(IList<MethodAnchor> anchors, DistanceConstants? c = null)
		{
			c ??= DistanceConstants.Default;
			if (anchors == null || anchors.Count == 0) return;
			int window = c.Delta <= 0 ? 4 : c.Delta;
			double eta = c.Eta, theta = c.Theta;

			// Count(U, h) для полных описаний и описаний без имени
			var df = new Dictionary<string, int>(StringComparer.Ordinal);
			int totalAnchors = 0;
			for (int i = 0; i < anchors.Count; i++)
			{
				var a = anchors[i];
				if (a == null) continue;
				totalAnchors++;

				string kFull = Header(a);
				if (df.TryGetValue(kFull, out int c1)) df[kFull] = c1 + 1; else df[kFull] = 1;

				string kNoName = HeaderWithoutName(a);
				if (df.TryGetValue(kNoName, out int c2)) df[kNoName] = c2 + 1; else df[kNoName] = 1;
			}

			// Rarity(h, U) = ln(1 + |U| / Count(U, h)), формула (8)
			var rarity = new Dictionary<string, double>(df.Count, StringComparer.Ordinal);
			double N = Math.Max(1.0, (double)totalAnchors);
			foreach (var kv in df)
				rarity[kv.Key] = Math.Log(1.0 + (N / kv.Value));

			// группа соседей — (файл, родительский тип); разделитель \u0001 не встречается в путях и именах
			Func<MethodAnchor, string> groupKey = a => (a.File ?? "") + "\u0001" + (a.ParentNameNorm ?? "");

			foreach (var grp in anchors.Where(a => a != null).GroupBy(groupKey, StringComparer.Ordinal))
			{
				var list = grp.ToList();
				if (list.Count <= 1)
				{
					foreach (var a in list) a.NeighborBag = null;
					continue;
				}

				bool hasOrdinal = false;
				for (int i = 0; i < list.Count; i++)
				{
					if (list[i].OrdinalInParent != 0) { hasOrdinal = true; break; }
				}

				list.Sort((x, y) =>
				{
					int kx = hasOrdinal ? x.OrdinalInParent : x.StartOffset;
					int ky = hasOrdinal ? y.OrdinalInParent : y.StartOffset;
					int cmp = kx.CompareTo(ky);
					if (cmp != 0) return cmp;
					cmp = x.EndOffset.CompareTo(y.EndOffset);
					if (cmp != 0) return cmp;
					return string.CompareOrdinal(x.Id ?? "", y.Id ?? "");
				});

				for (int i = 0; i < list.Count; i++)
				{
					var bag = new Dictionary<string, double>(StringComparer.Ordinal);

					int from = i - window; if (from < 0) from = 0;
					int to = i + window; if (to >= list.Count) to = list.Count - 1;

					for (int j = from; j <= to; j++)
					{
						if (j == i) continue;

						int delta = j - i;
						int ad = delta >= 0 ? delta : -delta;
						double w = 1.0 / (1.0 + ad);   // делитель 1 + |Offset(a, c)| формулы (10)

						var nb = list[j];
						string kFull = Header(nb);
						string kNoName = HeaderWithoutName(nb);

						double rFull = 1.0, rNoName = 1.0;
						if (rarity.TryGetValue(kFull, out double tmpFull)) rFull = tmpFull;
						if (rarity.TryGetValue(kNoName, out double tmpNoName)) rNoName = tmpNoName;

						double wFull = w * rFull;
						if (bag.TryGetValue(kFull, out double prevFull)) bag[kFull] = prevFull + wFull; else bag[kFull] = wFull;

						double wNoName = (eta * w) * rNoName;
						if (bag.TryGetValue(kNoName, out double prevNoName)) bag[kNoName] = prevNoName + wNoName; else bag[kNoName] = wNoName;

						string kPos = (delta < 0 ? "L" : "R") + ad.ToString() + "|" + kFull;
						double wPos = (theta * w) * rFull;
						if (bag.TryGetValue(kPos, out double prevPos)) bag[kPos] = prevPos + wPos; else bag[kPos] = wPos;
					}

					list[i].NeighborBag = bag.Count == 0 ? null : bag;
				}
			}
		}
	}
}
