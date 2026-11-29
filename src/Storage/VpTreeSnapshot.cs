using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace ImprovedRebinding
{
	/// <summary>
	/// Снимок VP-дерева: узлы в префиксном порядке (Id опорного элемента, порог μ, номера потомков) и Id всех элементов.
	/// По снимку и тем же элементам дерево восстанавливается без вычисления расстояний.
	/// </summary>
	public sealed class VpTreeSnapshot
	{
		public string Version = "v1";
		/// <summary>Узлы в префиксном порядке.</summary>
		public List<NodeDto> Nodes;
		/// <summary>Id всех элементов в порядке входного списка.</summary>
		public List<string> ItemIds;
		/// <summary>Номер корня в <see cref="Nodes"/> (0).</summary>
		public int RootIndex;
		public string Notes;
	}

	public sealed class NodeDto
	{
		/// <summary>Id опорного элемента.</summary>
		public string PivotId;
		/// <summary>Порог μ (медиана расстояний от опорного элемента).</summary>
		public double Threshold;
		/// <summary>Номер левого (ближнего) потомка в <see cref="VpTreeSnapshot.Nodes"/>, −1 — нет.</summary>
		public int Left;
		/// <summary>Номер правого (дальнего) потомка, −1 — нет.</summary>
		public int Right;
	}

	public sealed partial class VPTree<T>
	{
		// восстановление: дерево не строится, корень передаётся готовым
		private VPTree(IList<T> items, Func<T, T, double> distance, Node root, int? seed = null)
		{
			if (items == null || items.Count == 0) throw new ArgumentException("items empty");
			_items = new List<T>(items);
			_dist = distance ?? throw new ArgumentNullException(nameof(distance));
			_rng = new Random(seed ?? 42);
			_root = root;
			BuildDepth = ComputeDepth(root);
		}

		/// <summary>Снимок дерева; <paramref name="getId"/> возвращает Id элемента.</summary>
		public VpTreeSnapshot ToSnapshot(Func<T, string> getId, string notes = null)
		{
			if (getId == null) throw new ArgumentNullException(nameof(getId));

			var nodes = new List<NodeDto>();
			Func<Node, int> emit = null;
			emit = n =>
			{
				if (n == null) return -1;
				int my = nodes.Count;
				nodes.Add(new NodeDto { PivotId = getId(_items[n.Index]), Threshold = n.Threshold, Left = -1, Right = -1 });
				int li = emit(n.Left);
				int ri = emit(n.Right);
				nodes[my].Left = li;
				nodes[my].Right = ri;
				return my;
			};
			int rootIdx = emit(_root);

			var itemIds = new List<string>(_items.Count);
			for (int i = 0; i < _items.Count; i++)
				itemIds.Add(getId(_items[i]));

			return new VpTreeSnapshot { Nodes = nodes, ItemIds = itemIds, RootIndex = rootIdx, Notes = notes ?? "" };
		}

		/// <summary>Восстанавливает дерево по снимку, элементам, поиску номера элемента по Id и той же функции расстояния.</summary>
		public static VPTree<T> FromSnapshot(
			VpTreeSnapshot snap,
			IList<T> items,
			Func<string, int> indexOfId,
			Func<T, T, double> distance,
			int? seed = null)
		{
			if (snap == null) throw new ArgumentNullException(nameof(snap));
			if (items == null) throw new ArgumentNullException(nameof(items));
			if (indexOfId == null) throw new ArgumentNullException(nameof(indexOfId));
			if (distance == null) throw new ArgumentNullException(nameof(distance));

			var n = snap.Nodes != null ? snap.Nodes.Count : 0;
			if (n == 0) throw new InvalidOperationException("Snapshot has no nodes.");

			var nodeArr = new Node[n];
			for (int i = 0; i < n; i++)
			{
				var dto = snap.Nodes[i];
				int itemIndex = indexOfId(dto.PivotId);
				if (itemIndex < 0 || itemIndex >= items.Count)
					throw new InvalidOperationException("PivotId not found among items: " + dto.PivotId);
				nodeArr[i] = new Node { Index = itemIndex, Threshold = dto.Threshold };
			}
			for (int i = 0; i < n; i++)
			{
				var dto = snap.Nodes[i];
				if (dto.Left >= 0) nodeArr[i].Left = nodeArr[dto.Left];
				if (dto.Right >= 0) nodeArr[i].Right = nodeArr[dto.Right];
			}
			return new VPTree<T>(items, distance, nodeArr[snap.RootIndex], seed);
		}
	}

	/// <summary>Запись и чтение снимка VP-дерева в JSON.</summary>
	public static class VpTreeStorage
	{
		public static void SaveJson(string path, VpTreeSnapshot snap)
			=> File.WriteAllText(path, JsonConvert.SerializeObject(snap, Formatting.Indented));

		public static VpTreeSnapshot LoadJson(string path)
			=> JsonConvert.DeserializeObject<VpTreeSnapshot>(File.ReadAllText(path));
	}
}
