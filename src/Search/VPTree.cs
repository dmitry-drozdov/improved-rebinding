using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace ImprovedRebinding
{
	/// <summary>
	/// VP-дерево, или дерево опорных точек (Yianilos, 1993; подраздел 5.1 статьи): поиск ближайших элементов по метрике.
	///
	/// В каждом узле выбирается опорный элемент, вычисляются расстояния от него до остальных элементов узла, и по медиане μ
	/// элементы делятся на ближние (d ≤ μ) и дальние (d ≥ μ). При поиске ветвь отсекается, если по неравенству треугольника в ней
	/// не может оказаться элемента ближе уже найденных. Поэтому при метрической функции расстояния результат совпадает
	/// с полным перебором (<see cref="BruteForceKNearest"/>).
	///
	/// Результат детерминирован: равные расстояния упорядочиваются по индексу элемента во входном списке, опорные элементы
	/// выбираются генератором с фиксированным начальным значением, параллельно вычисляются только расстояния до опорного элемента.
	/// </summary>
	public sealed partial class VPTree<T>
	{
		private sealed class Node
		{
			public int Index;
			public double Threshold;
			public Node Left;
			public Node Right;
		}

		private readonly List<T> _items;
		private readonly Func<T, T, double> _dist;
		private readonly Node _root;
		private readonly Random _rng;

		/// <summary>Глубина построенного дерева.</summary>
		public int BuildDepth { get; private set; }

		/// <summary>Число элементов в дереве.</summary>
		public int Count => _items.Count;

		public VPTree(IList<T> items, Func<T, T, double> distance, int? seed = null)
		{
			if (items == null || items.Count == 0) throw new ArgumentException("items empty");
			_items = new List<T>(items);
			_dist = distance ?? throw new ArgumentNullException(nameof(distance));
			_rng = new Random(seed ?? 42);
			_root = Build(Enumerable.Range(0, _items.Count).ToList());
			BuildDepth = ComputeDepth(_root);
		}

		private static int ComputeDepth(Node node)
		{
			if (node == null) return 0;
			int ld = ComputeDepth(node.Left);
			int rd = ComputeDepth(node.Right);
			return 1 + (ld > rd ? ld : rd);
		}

		private Node Build(List<int> idxs)
		{
			if (idxs.Count == 0)
				return null;

			var node = new Node();
			int vpPos = _rng.Next(idxs.Count);
			int vpIndex = idxs[vpPos];
			node.Index = vpIndex;

			if (idxs.Count == 1)
			{
				node.Threshold = 0;
				return node;
			}

			// опорный элемент — в конец списка
			int last = idxs.Count - 1;
			int tmp = idxs[vpPos]; idxs[vpPos] = idxs[last]; idxs[last] = tmp;

			int n = idxs.Count - 1;
			var dists = new double[n];
			var vp = _items[vpIndex];
			var items = _items;
			var dist = _dist;

			// параллельно считаются только расстояния: результат по индексам не зависит от числа потоков
			if (n >= 256)
			{
				var opts = new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount };
				const int chunkSize = 16;
				Parallel.ForEach(Partitioner.Create(0, n, chunkSize), opts, range =>
				{
					for (int i = range.Item1; i < range.Item2; i++)
						dists[i] = dist(vp, items[idxs[i]]);
				});
			}
			else
			{
				for (int i = 0; i < n; i++)
					dists[i] = dist(vp, items[idxs[i]]);
			}

			double mu = QuickSelectMedian(dists);
			if (double.IsNaN(mu))
				mu = 0.0;
			node.Threshold = mu;

			// Балансировка при многих равных расстояниях: элементы с d = μ делятся между поддеревьями так, чтобы слева оказалось
			// около n/2 элементов. Инварианты поиска сохраняются: слева d(vp, x) ≤ μ, справа d(vp, x) ≥ μ.
			var left = new List<int>(n / 2 + 1);
			var right = new List<int>(n / 2 + 1);
			List<int> eq = null;
			for (int i = 0; i < n; i++)
			{
				double d = dists[i];
				int id = idxs[i];
				if (d < mu) left.Add(id);
				else if (d > mu) right.Add(id);
				else (eq ??= new List<int>()).Add(id);
			}

			int desiredLeft = n / 2;
			if (eq != null && eq.Count > 0)
			{
				int need = desiredLeft - left.Count;
				if (need < 0) need = 0;
				if (need > eq.Count) need = eq.Count;
				for (int i = 0; i < need; i++) left.Add(eq[i]);
				for (int i = need; i < eq.Count; i++) right.Add(eq[i]);
			}

			node.Left = left.Count > 0 ? Build(left) : null;
			node.Right = right.Count > 0 ? Build(right) : null;
			return node;
		}

		private static double QuickSelectMedian(double[] arr)
		{
			int n = arr.Length;
			if (n == 0) return 0.0;
			var a = new double[n];
			Array.Copy(arr, a, n);
			return QuickSelect(a, 0, n - 1, n / 2);
		}

		private static double QuickSelect(double[] a, int left, int right, int k)
		{
			while (true)
			{
				if (left == right) return a[left];
				double pivot = a[(left + right) >>> 1];
				int i = left, j = right;
				while (i <= j)
				{
					while (a[i] < pivot) i++;
					while (a[j] > pivot) j--;
					if (i <= j)
					{
						double t = a[i]; a[i] = a[j]; a[j] = t;
						i++; j--;
					}
				}
				if (k <= j) right = j;
				else if (k >= i) left = i;
				else return a[k];
			}
		}

		/// <summary>Найденный элемент: индекс во входном списке и расстояние до запроса.</summary>
		public sealed class KNNResult
		{
			public int Index;
			public double Dist;
			public KNNResult(int index, double dist) { Index = index; Dist = dist; }
		}

		/// <summary>k ближайших к query элементов по возрастанию (расстояние, индекс).</summary>
		public List<KNNResult> KNearest(T query, int k)
		{
			if (k <= 0) throw new ArgumentOutOfRangeException(nameof(k));
			var heap = new MaxHeap(initialCapacity: k);
			double tau = double.PositiveInfinity;
			SearchKNN(_root, query, k, heap, ref tau);

			int n = heap.Count;
			var arr = new KNNResult[n];
			for (int i = n - 1; i >= 0; --i)
			{
				heap.Pop(out int idx, out double d);
				arr[i] = new KNNResult(idx, d);
			}
			return new List<KNNResult>(arr);
		}

		/// <summary>Все элементы на расстоянии не больше r от query по возрастанию (расстояние, индекс).</summary>
		public List<KNNResult> WithinRadius(T query, double r)
		{
			if (!(r >= 0.0)) throw new ArgumentOutOfRangeException(nameof(r));
			var found = new List<KNNResult>();
			SearchRange(_root, query, r, found);
			found.Sort((x, y) => x.Dist != y.Dist ? x.Dist.CompareTo(y.Dist) : x.Index.CompareTo(y.Index));
			return found;
		}

		/// <summary>Полный перебор для <see cref="WithinRadius"/> с тем же порядком результата; эталон для проверки.</summary>
		public static List<KNNResult> BruteForceWithinRadius(IList<T> items, Func<T, T, double> distance, T query, double r)
		{
			if (items == null) throw new ArgumentNullException(nameof(items));
			if (distance == null) throw new ArgumentNullException(nameof(distance));
			if (!(r >= 0.0)) throw new ArgumentOutOfRangeException(nameof(r));
			var found = new List<KNNResult>();
			for (int i = 0; i < items.Count; i++)
			{
				double d = distance(query, items[i]);
				if (d <= r) found.Add(new KNNResult(i, d));
			}
			found.Sort((x, y) => x.Dist != y.Dist ? x.Dist.CompareTo(y.Dist) : x.Index.CompareTo(y.Index));
			return found;
		}

		/// <summary>Полный перебор для <see cref="KNearest"/> с тем же порядком результата; эталон для проверки.</summary>
		public static List<KNNResult> BruteForceKNearest(IList<T> items, Func<T, T, double> distance, T query, int k)
		{
			if (items == null) throw new ArgumentNullException(nameof(items));
			if (distance == null) throw new ArgumentNullException(nameof(distance));
			if (k <= 0) throw new ArgumentOutOfRangeException(nameof(k));

			var heap = new MaxHeap(initialCapacity: k);
			for (int i = 0; i < items.Count; i++)
			{
				double d = distance(query, items[i]);
				if (heap.Count < k) heap.Push(i, d);
				else if (MaxHeap.Less(d, i, heap.PeekDist(), heap.PeekIndex())) heap.ReplaceTop(i, d);
			}

			int n = heap.Count;
			var arr = new KNNResult[n];
			for (int i = n - 1; i >= 0; --i)
			{
				heap.Pop(out int idx, out double d);
				arr[i] = new KNNResult(idx, d);
			}
			return new List<KNNResult>(arr);
		}

		private void SearchRange(Node node, T query, double r, List<KNNResult> found)
		{
			if (node == null) return;
			double dist = _dist(query, _items[node.Index]);
			if (dist <= r) found.Add(new KNNResult(node.Index, dist));
			double mu = node.Threshold;
			// слева элементы с d(vp, x) ≤ μ: элемент ближе r возможен, только если dist − r ≤ μ; справа d(vp, x) ≥ μ: если dist + r ≥ μ
			if (node.Left != null && dist - r - PruneEps <= mu) SearchRange(node.Left, query, r, found);
			if (node.Right != null && dist + r + PruneEps >= mu) SearchRange(node.Right, query, r, found);
		}

		private void SearchKNN(Node node, T query, int k, MaxHeap heap, ref double tau)
		{
			if (node == null) return;

			T vp = _items[node.Index];
			double dist = _dist(query, vp);

			if (heap.Count < k)
			{
				heap.Push(node.Index, dist);
				if (heap.Count == k) tau = heap.PeekDist();
			}
			else if (MaxHeap.Less(dist, node.Index, heap.PeekDist(), heap.PeekIndex()))
			{
				heap.ReplaceTop(node.Index, dist);
				tau = heap.PeekDist();
			}

			double mu = node.Threshold;
			Node near, far;
			if (dist < mu) { near = node.Left; far = node.Right; }
			else { near = node.Right; far = node.Left; }

			if (near != null) SearchKNN(near, query, k, heap, ref tau);

			// Отсечение по неравенству треугольника нестрогое и с запасом PruneEps: элементы ровно на расстоянии tau тоже
			// рассматриваются (порядок при равных расстояниях), а запас поглощает ошибку округления при вычислении расстояния.
			if (far != null)
			{
				if (dist < mu)
				{
					if (dist + tau + PruneEps >= mu) SearchKNN(far, query, k, heap, ref tau);
				}
				else
				{
					if (dist - tau - PruneEps <= mu) SearchKNN(far, query, k, heap, ref tau);
				}
			}
		}

		/// <summary>Запас на ошибку округления при отсечении ветвей (расстояния лежат в [0, 1]).</summary>
		public const double PruneEps = 1e-9;

		/// <summary>Куча по (расстояние, индекс): наверху худший из найденных k элементов.</summary>
		private sealed class MaxHeap
		{
			private struct Item { public int Index; public double Dist; }

			private readonly List<Item> _a;

			public MaxHeap(int initialCapacity = 0)
			{
				_a = initialCapacity > 0 ? new List<Item>(initialCapacity) : new List<Item>();
			}

			public int Count => _a.Count;

			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			public double PeekDist() => _a[0].Dist;

			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			public int PeekIndex() => _a[0].Index;

			/// <summary>(d1, i1) &lt; (d2, i2) в порядке (расстояние, индекс).</summary>
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			public static bool Less(double d1, int i1, double d2, int i2) => d1 < d2 || (d1 == d2 && i1 < i2);

			public void Push(int index, double dist)
			{
				_a.Add(new Item { Index = index, Dist = dist });
				SiftUp(_a.Count - 1);
			}

			public void Pop(out int index, out double dist)
			{
				var root = _a[0];
				int lastIdx = _a.Count - 1;
				var last = _a[lastIdx];
				_a.RemoveAt(lastIdx);
				if (_a.Count > 0) { _a[0] = last; SiftDown(0); }
				index = root.Index;
				dist = root.Dist;
			}

			public void ReplaceTop(int index, double dist)
			{
				_a[0] = new Item { Index = index, Dist = dist };
				SiftDown(0);
			}

			private void SiftUp(int i)
			{
				while (i > 0)
				{
					int p = (i - 1) / 2;
					if (Compare(_a[p], _a[i]) >= 0) break;
					var t = _a[p]; _a[p] = _a[i]; _a[i] = t;
					i = p;
				}
			}

			private void SiftDown(int i)
			{
				int n = _a.Count;
				while (true)
				{
					int l = 2 * i + 1, r = l + 1, best = i;
					if (l < n && Compare(_a[l], _a[best]) > 0) best = l;
					if (r < n && Compare(_a[r], _a[best]) > 0) best = r;
					if (best == i) break;
					var t = _a[i]; _a[i] = _a[best]; _a[best] = t;
					i = best;
				}
			}

			private static int Compare(Item a, Item b)
			{
				int c = a.Dist.CompareTo(b.Dist);
				return c != 0 ? c : a.Index.CompareTo(b.Index);
			}
		}
	}

	/// <summary>
	/// Канонический порядок элементов перед построением дерева: родитель, имя, тип результата, смещение, Id. Делает результат
	/// независимым от порядка, в котором элементы были прочитаны.
	/// </summary>
	public static class CanonicalOrder
	{
		public static List<MethodAnchor> Sort(IEnumerable<MethodAnchor> anchors)
		{
			return (anchors ?? Enumerable.Empty<MethodAnchor>())
				.OrderBy(a => a?.ParentNameNorm ?? "", StringComparer.Ordinal)
				.ThenBy(a => a?.MethodNameNorm ?? "", StringComparer.Ordinal)
				.ThenBy(a => a?.ReturnTypeNorm ?? "", StringComparer.Ordinal)
				.ThenBy(a => a?.StartOffset ?? 0)
				.ThenBy(a => a?.Id ?? "", StringComparer.Ordinal)
				.ToList();
		}
	}
}
