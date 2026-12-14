# Улучшенный алгоритм перепривязки к коду на языках GraphQL и Go

Материалы к статье Д.С. Дроздова «Улучшенный алгоритм перепривязки к коду на языках GraphQL и Go».

- [Исходный код алгоритма](#исходный-код-алгоритма)
- [Состав выборок GraphQL: проекты, размеры схем, построение эталона и типы изменений](results/graphql_samples.md)
- [Состав выборок Go: проекты, число функций и методов, построение эталона, показатели по проектам и типам изменений](results/go_samples.md)
- [Устойчивость результатов к эвристическим константам функции расстояния](results/constants_sensitivity.md)

## Исходный код алгоритма

Реализация на C# (.NET 8) находится в каталоге [`src/`](src), тесты — в каталоге [`tests/`](tests). Библиотека зависит только
от пакета Newtonsoft.Json. Сборка и запуск тестов:

```
dotnet test ImprovedRebinding.sln -c Release
```

Это код, на котором получены результаты статьи, без средств отладки и режимов, не вошедших в статью. На всех версиях кода
из калибровочных и проверочных выборок GraphQL и Go решения о перепривязке, расстояния, кандидаты и оценки уверенности
совпадают с результатами экспериментов до последнего знака.

### Соответствие файлов разделам статьи

| Файл | Что реализует | Раздел статьи |
| --- | --- | --- |
| [`Contexts/MethodAnchor.cs`](src/Contexts/MethodAnchor.cs) | Контекстное описание элемента кода: контексты заголовка и областей, нормализация имён и типов | 4.1 |
| [`Contexts/NeighborContext.cs`](src/Contexts/NeighborContext.cs) | Контекст соседей | 4.1, 5.2, формулы (8)–(10) |
| [`Contexts/BodySignature.cs`](src/Contexts/BodySignature.cs) | Внутренний контекст функций и методов Go: сигнатура MinHash и расстояние HDist | 8, формула (27) |
| [`Storage/AnchorsIO.cs`](src/Storage/AnchorsIO.cs) | Файл разметки: запись и загрузка с восстановлением контекста соседей | 4.2 |
| [`Storage/VpTreeSnapshot.cs`](src/Storage/VpTreeSnapshot.cs) | Снимок VP-дерева: запись в файл и восстановление без перестройки | 5.1 |
| [`Search/VPTree.cs`](src/Search/VPTree.cs) | VP-дерево: построение, поиск k ближайших и поиск в радиусе | 5.1 |
| [`Search/Distance.cs`](src/Search/Distance.cs) | Функции StringDist, PairCost, ArgsDist, JaccardDist и итоговое расстояние Dist; веса и постоянные | 5.2, формулы (4)–(13); 8, формула (28) |
| [`Search/Hungarian.cs`](src/Search/Hungarian.cs) | Венгерский метод: сопоставление аргументов и задача о назначениях | 5.2, 6.2 |
| [`Rebinding/ExactMatch.cs`](src/Rebinding/ExactMatch.cs) | Этап 2: перепривязка точек с точным совпадением контекстов заголовка и областей | 4.3 |
| [`Rebinding/AssignmentRebind.cs`](src/Rebinding/AssignmentRebind.cs) | Граф кандидатов и его компоненты, задача о назначениях с отказом, разница стоимостей Δ, правило автоматической перепривязки, метод Мурти | 6.1, 6.2, формулы (14)–(20) |
| [`Rebinding/AssignmentProbabilities.cs`](src/Rebinding/AssignmentProbabilities.cs) | Оценки уверенности назначений и отдельных пар | 6.3, формулы (21)–(22) |
| [`Rebinding/Rebinder.cs`](src/Rebinding/Rebinder.cs) | Пять этапов перепривязки и параметры статьи для GraphQL и Go | 4.3, 7.2, 8 |

### Входные данные

На вход алгоритма подаются контекстные описания всех элементов кода двух версий: прежней, в которой расставлены точки привязки,
и изменённой. Описания хранятся в файле разметки, который записывает и читает [`AnchorsIO`](src/Storage/AnchorsIO.cs).
Построение описаний по исходному коду, то есть разбор GraphQL-схем и файлов Go, в репозиторий не входит. По данным разбора
описание строит `MethodAnchor.FromRaw`: передаются исходные имена, аргументы, типы результата и положение элемента.

Пример записи для поля `epoch: Uint64!` типа `EpochInfo`:

```json
{
  "Id": "boost/gql/schema.graphql::EpochInfo.Epoch#1",
  "File": "boost/gql/schema.graphql",
  "StartOffset": 396,
  "EndOffset": 409,
  "OrdinalInParent": 0,
  "MethodNameNorm": "epoch",
  "ParentNameNorm": "epoch info",
  "ParentNameRaw": "EpochInfo",
  "ReturnTypeNorm": "Uint64!",
  "Args": []
}
```

Аргументы записываются парами `{"TypeNorm": "Int", "NameNorm": "first"}`. У функций и методов Go добавляется поле `BodySig`
с сигнатурой тела (64 байта в base64). Для метода Go родителем служит тип получателя, для функции — имя пакета. Контекст соседей
в файл не записывается: он вычисляется по соседним элементам при загрузке.

### Пример

```csharp
using ImprovedRebinding;

var before = AnchorsIO.LoadJson("before.json");   // элементы прежней версии, среди них точки привязки
var after = AnchorsIO.LoadJson("after.json");     // элементы изменённой версии
var result = Rebinder.Rebind(before, after, RebindParameters.GraphQL);   // для Go — RebindParameters.Go

foreach (var p in result.Points)
    Console.WriteLine($"{before[p.Point].Id}: {p.Status} → {(p.Target >= 0 ? after[p.Target].Id : "—")}");
```

Пусть в коммите тип `User` изменился так: поле `name` переименовано в `fullName`, поле `age` удалено, у поля `posts` добавлен
аргумент `after`.

```graphql
# до коммита
type User {
  id: ID!
  name: String
  email: String
  age: Int
  posts(first: Int): [Post!]!
}

# после коммита
type User {
  id: ID!
  fullName: String
  email: String
  posts(first: Int, after: String): [Post!]!
}
```

Результат перепривязки при параметрах статьи для GraphQL (R = 0,70, m = 0,30, τ = 0,49, k = 3, T = 0,20). Тест с этим примером:
[`tests/RebinderTests.cs`](tests/RebinderTests.cs).

| Поле до коммита | Этап | Исход | Новое место | Dist | Δ | Δ / (Dist + Δ) |
| --- | --- | --- | --- | ---: | ---: | ---: |
| `id` | 2 | автоматическая перепривязка | `id` | — | — | — |
| `email` | 2 | автоматическая перепривязка | `email` | — | — | — |
| `name` | 3–5 | автоматическая перепривязка | `fullName` | 0,301 | 0,174 | 0,366 |
| `posts` | 3–5 | автоматическая перепривязка | `posts` | 0,262 | 0,168 | 0,390 |
| `age` | 3–5 | ручной выбор | — | — | — | — |

Поля `id` и `email` не изменились и перепривязаны на этапе 2. У `posts` изменилась сигнатура, поэтому точного совпадения нет,
и поле найдено в VP-дереве. Для `age` в оптимальном назначении выбран отказ. Однако его кандидат `posts` находится на
расстоянии 0,429 ≤ τ, поэтому решение остаётся за пользователем. Точки `name`, `age` и `posts` претендуют на одни и те же
кандидаты и образуют одну компоненту, поэтому компонента показывается пользователю целиком, с тремя назначениями наименьшей стоимости:

| Назначение | Стоимость | Оценка уверенности |
| --- | ---: | ---: |
| `name` → `fullName`, `age` → отказ, `posts` → `posts` | 1,263 | 0,370 |
| `name` → `fullName`, `age` → `posts`, `posts` → отказ | 1,430 | 0,162 |
| `name` → отказ, `age` → `fullName`, `posts` → `posts` | 1,437 | 0,157 |

Оценки уверенности пар для `age`: отказ — 0,538, `posts` — 0,231, `fullName` — 0,231.

### Параметры

Значения по умолчанию совпадают со значениями статьи.

| Параметр | Значение | Где задаётся |
| --- | --- | --- |
| Веса w для GraphQL | (0,20; 0,10; 0,20; 0,15; 0,35) | `DistanceWeights.GraphQL` |
| Веса w для Go | (0,230735; 0,264542; 0,210797; 0,047791; 0,063353; 0,182782); в статье они округлены до сотых | `DistanceWeights.Go` |
| R, m, τ для GraphQL | 0,70; 0,30; 0,49 | `RebindParameters.GraphQL` |
| R, m, τ для Go | 0,50; 0,10; 0,45 | `RebindParameters.Go` |
| k | 3 | `RebindParameters.K` |
| T | 0,20306 | `AssignmentProbabilities.DefaultTemperature` |
| Полный перебор назначений для оценок уверенности | компоненты не более чем из 15 точек, для более крупных — 100 назначений по методу Мурти | `AssignmentProbabilities` |
| α, λ | 0,1; 4 | `DistanceConstants.Alpha`, `Lambda` |
| s | 8 для имён, 16 для типов | `DistanceConstants.NameScale`, `TypeScale` |
| β, γ | 0,5; 1 | `DistanceConstants.Beta`, `Gamma` |
| η, θ, δ | 0,25; 0,20; 4 | `DistanceConstants.Eta`, `Theta`, `Delta` |

В коде заданы τ и m, а R вычисляется как τ / (1 − m), то есть в том виде, в каком параметры задавались в экспериментах.

## Лицензия

Код распространяется по лицензии MIT, см. файл [LICENSE](LICENSE).
