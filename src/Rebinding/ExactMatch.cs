using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ImprovedRebinding
{
	/// <summary>
	/// Этап 2 перепривязки (подраздел 4.3 статьи): точки, для которых в изменённом коде есть элемент с точно такими же
	/// контекстами заголовка и областей, перепривязываются сразу, без поиска в VP-дереве.
	///
	/// Совпадение ищется в два шага.
	///  1. Ключ «файл | родительский тип | имя | сигнатура» — элемент остался в своём файле. Если в изменённом коде несколько
	///     свободных элементов с тем же ключом, берётся ближайший по смещению начала (при равенстве — первый по порядку).
	///  2. Для оставшихся точек — тот же ключ без файла (элемент перенесён в другой файл без изменений), только если ключ
	///     единственный и среди оставшихся точек, и среди свободных элементов изменённого кода.
	/// Сигнатура — типы и имена аргументов по порядку и тип результата. Родительский тип берётся до нормализации, имя — после.
	/// </summary>
	public static class ExactMatch
	{
		/// <summary>Сигнатура «тип#имя;тип#имя;…>тип результата».</summary>
		public static string Signature(MethodAnchor a)
		{
			var sb = new StringBuilder(128);
			if (a.Args != null)
				foreach (var arg in a.Args)
					sb.Append(arg.TypeNorm ?? "").Append('#').Append(arg.NameNorm ?? "").Append(';');
			sb.Append('>').Append(a.ReturnTypeNorm ?? "");
			return sb.ToString();
		}

		/// <summary>Ключ шага 1: путь файла (нижний регистр, разделитель «/»), родительский тип, имя, сигнатура.</summary>
		public static string Key(MethodAnchor a)
			=> $"{(a.File ?? "").Replace('\\', '/').ToLowerInvariant()}|{a.ParentNameRaw ?? ""}|{a.MethodNameNorm ?? ""}|{Signature(a)}";

		/// <summary>Ключ шага 2: тот же ключ без файла.</summary>
		public static string GlobalKey(MethodAnchor a)
			=> $"{a.ParentNameRaw ?? ""}|{a.MethodNameNorm ?? ""}|{Signature(a)}";

		/// <summary>
		/// Для каждой точки прежней версии — номер элемента изменённой версии с тем же ключом или −1. Точки обходятся в порядке
		/// списка <paramref name="previous"/>; каждый элемент изменённой версии достаётся не более чем одной точке.
		/// </summary>
		public static int[] Match(IReadOnlyList<MethodAnchor> previous, IReadOnlyList<MethodAnchor> current)
		{
			var prevKeys = previous.Select(Key).ToList();
			var curKeys = current.Select(Key).ToList();
			var result = MatchInFile(prevKeys, previous.Select(a => a.StartOffset).ToList(), curKeys, current.Select(a => a.StartOffset).ToList(),
				out var claimed);

			var prevByKey = new Dictionary<string, List<int>>(StringComparer.Ordinal);
			for (int p = 0; p < previous.Count; p++)
			{
				if (result[p] >= 0) continue;
				var key = GlobalKey(previous[p]);
				if (!prevByKey.TryGetValue(key, out var l)) prevByKey[key] = l = new List<int>();
				l.Add(p);
			}
			var curByKey = new Dictionary<string, List<int>>(StringComparer.Ordinal);
			for (int f = 0; f < current.Count; f++)
			{
				if (claimed[f]) continue;
				var key = GlobalKey(current[f]);
				if (!curByKey.TryGetValue(key, out var l)) curByKey[key] = l = new List<int>();
				l.Add(f);
			}
			foreach (var kv in prevByKey)
				if (kv.Value.Count == 1 && curByKey.TryGetValue(kv.Key, out var fl) && fl.Count == 1)
				{
					result[kv.Value[0]] = fl[0];
					claimed[fl[0]] = true;
				}
			return result;
		}

		static int[] MatchInFile(IReadOnlyList<string> prevKeys, IReadOnlyList<int> prevOffsets,
			IReadOnlyList<string> curKeys, IReadOnlyList<int> curOffsets, out bool[] claimedOut)
		{
			var byKey = new Dictionary<string, List<int>>(StringComparer.Ordinal);
			for (int i = 0; i < curKeys.Count; i++)
			{
				if (!byKey.TryGetValue(curKeys[i], out var bucket))
					byKey[curKeys[i]] = bucket = new List<int>();
				bucket.Add(i);
			}

			var claimed = new bool[curKeys.Count];
			var result = new int[prevKeys.Count];
			for (int p = 0; p < prevKeys.Count; p++)
			{
				result[p] = -1;
				if (!byKey.TryGetValue(prevKeys[p], out var candidates))
					continue;
				int best = -1, bestDelta = int.MaxValue;
				foreach (var c in candidates)
				{
					if (claimed[c]) continue;
					var delta = Math.Abs(prevOffsets[p] - curOffsets[c]);
					if (delta < bestDelta)
					{
						bestDelta = delta;
						best = c;
					}
				}
				if (best < 0) continue;
				claimed[best] = true;
				result[p] = best;
			}
			claimedOut = claimed;
			return result;
		}
	}
}
