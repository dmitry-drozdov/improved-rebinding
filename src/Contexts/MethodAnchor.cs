using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace ImprovedRebinding
{
	/// <summary>
	/// Контекстное описание элемента кода (подраздел 4.1 статьи): поле GraphQL-схемы, функция или метод Go.
	///
	/// Контекст заголовка H: имя <see cref="MethodNameNorm"/>, аргументы <see cref="Args"/> и тип результата
	/// <see cref="ReturnTypeNorm"/>. Контекст областей S: имя родительского типа <see cref="ParentNameNorm"/>
	/// (у метода Go — тип получателя, у функции Go — имя пакета). Контекст соседей N: <see cref="NeighborBag"/>,
	/// вычисляется по описаниям соседей (<see cref="NeighborContext"/>) и в файл не сохраняется. Внутренний контекст I:
	/// сигнатура тела <see cref="BodySig"/>, только у функций и методов Go (раздел 8).
	///
	/// Остальные поля в функции расстояния не участвуют. Id — идентификатор элемента; File, StartOffset, EndOffset
	/// и OrdinalInParent — положение элемента, по ним строится контекст соседей и ищется точное совпадение;
	/// ParentNameRaw — имя родительского типа до нормализации, оно входит в ключ точного совпадения (<see cref="ExactMatch"/>).
	/// </summary>
	public sealed class MethodAnchor
	{
		public string Id;
		/// <summary>Путь к файлу относительно корня проекта.</summary>
		public string File { get; set; }
		public int StartOffset;
		public int EndOffset;
		/// <summary>Порядковый номер элемента среди элементов того же родительского типа в файле.</summary>
		public int OrdinalInParent { get; set; }

		public string MethodNameNorm;
		public string ParentNameNorm;
		public string ParentNameRaw { get; set; }
		/// <summary>Типы результата через запятую (у функций Go их может быть несколько).</summary>
		public string ReturnTypeNorm;
		public List<Arg> Args;

		/// <summary>Сигнатура тела (<see cref="BodySignature"/>, 64 байта, в JSON — base64). У полей GraphQL — null и не сохраняется.</summary>
		public byte[]? BodySig { get; set; }
		public bool ShouldSerializeBodySig() => BodySig != null;

		/// <summary>Контекст соседей: описание заголовка соседа → вес (формулы (8)–(10)). Восстанавливается при загрузке.</summary>
		[JsonIgnore]
		public Dictionary<string, double>? NeighborBag { get; set; }

		public sealed class Arg
		{
			public string TypeNorm;
			public string NameNorm;
		}

		/// <summary>
		/// Описание по данным разбора: исходные имя, аргументы (тип, имя), типы результата и имя родителя. Имена нормализуются
		/// <see cref="NormalizeName"/>, типы — <see cref="NormalizeTypeName"/>; так же строились описания в экспериментах статьи.
		/// </summary>
		public static MethodAnchor FromRaw(
			string id,
			int startOffset,
			int endOffset,
			string methodName,
			IEnumerable<Tuple<string, string>> args,
			IEnumerable<string> returns,
			string parentName,
			string file = "",
			int ordinalInParent = 0)
		{
			var a = new MethodAnchor
			{
				Id = id ?? "",
				File = file ?? "",
				StartOffset = startOffset,
				EndOffset = endOffset,
				OrdinalInParent = ordinalInParent,
				MethodNameNorm = NormalizeName(methodName),
				ParentNameNorm = NormalizeName(parentName ?? ""),
				ParentNameRaw = parentName ?? "",
				ReturnTypeNorm = NormalizeReturnTypes(returns),
				Args = new List<Arg>()
			};
			if (args != null)
			{
				foreach (var t in args)
				{
					a.Args.Add(new Arg
					{
						TypeNorm = NormalizeTypeName(t != null ? (t.Item1 ?? "") : ""),
						NameNorm = NormalizeName(t != null ? (t.Item2 ?? "") : "")
					});
				}
			}
			return a;
		}

		/// <summary>Имя: разбиение camelCase/PascalCase и snake_case на слова в нижнем регистре через пробел («userId» → «user id»).</summary>
		public static string NormalizeName(string s)
		{
			if (string.IsNullOrWhiteSpace(s)) return "";
			var withSpaces = Regex.Replace(s, "([a-z0-9])([A-Z])", "$1 $2");
			withSpaces = withSpaces.Replace('_', ' ');
			var tokens = withSpaces.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
			return string.Join(" ", tokens);
		}

		/// <summary>Обозначение типа: без лишних пробелов вокруг «*», «[», «]» и «,» («[ User ]» → «[User]»).</summary>
		public static string NormalizeTypeName(string t)
		{
			if (string.IsNullOrWhiteSpace(t)) return "";
			var s = t.Trim();
			s = Regex.Replace(s, @"\s+", " ");
			s = s.Replace(" *", "*").Replace("* ", "*");
			s = s.Replace(" [", "[").Replace("[ ", "[");
			s = s.Replace(" ]", "]").Replace("] ", "]");
			s = s.Replace(" ,", ",").Replace(", ", ",");
			return s;
		}

		public static string NormalizeReturnTypes(IEnumerable<string> returns)
		{
			if (returns == null) return "";
			var arr = returns.Select(NormalizeTypeName).ToArray();
			if (arr.Length == 0) return "";
			return string.Join(",", arr);
		}
	}
}
