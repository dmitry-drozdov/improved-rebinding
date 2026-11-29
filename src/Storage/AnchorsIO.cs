using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace ImprovedRebinding
{
	/// <summary>
	/// Файл разметки (подраздел 4.2 статьи): JSON-список контекстных описаний всех элементов кода, включая элементы,
	/// которые не служат точками привязки. Для элемента записываются Id, файл, положение в файле, порядковый номер
	/// в родительском типе, имя, имя родительского типа, тип результата, аргументы с типами и именами, а у функций и методов
	/// Go — сигнатура тела. Контекст соседей не записывается: он однозначно вычисляется по остальным данным и строится
	/// при загрузке.
	/// </summary>
	public static class AnchorsIO
	{
		public static void SaveJson(string path, IEnumerable<MethodAnchor> anchors)
		{
			var settings = new JsonSerializerSettings { Formatting = Formatting.Indented };
			File.WriteAllText(path, JsonConvert.SerializeObject(anchors, settings));
		}

		/// <summary>Читает описания и (по умолчанию) восстанавливает контекст соседей по всему прочитанному набору.</summary>
		public static List<MethodAnchor> LoadJson(string path, bool buildNeighborContext = true, DistanceConstants? constants = null)
		{
			var list = JsonConvert.DeserializeObject<List<MethodAnchor>>(File.ReadAllText(path)) ?? new List<MethodAnchor>();
			if (buildNeighborContext)
				NeighborContext.Build(list, constants);
			return list;
		}
	}
}
