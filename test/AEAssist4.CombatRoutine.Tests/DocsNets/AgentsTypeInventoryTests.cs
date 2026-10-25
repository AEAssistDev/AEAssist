using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// **每个目录的 `AGENTS.md` 有没有真的点名这个目录里的顶层类型。**
//
// 文档规则（`docs/conventions/documentation.md`）要求重要目录的 `AGENTS.md` 点名本目录顶层类型；子目录由父级目录表覆盖
// 里被描述到，且那要点名覆盖目录的顶层类型"。这件事从前只靠评审：**加一个文件、忘了写文档**
// 既不报错、也没有任何东西会红，而那恰好是"下一个人读文档做决策"最依赖的东西。
//
// 判据很窄，窄到不会有第二种解释：**`src/` 下每个自带 `AGENTS.md` 的目录，它自己的 `.cs` 文件里
// 声明的每个顶层类型名，都必须在那份文档的正文里出现过一次**。
//
// ## 为什么这条判据能成立：命名空间风格
//
// `src/` 下 **296 个 `.cs` 文件全部用 file-scoped namespace**（`namespace X;`），没有一个用块式
// `namespace X { }`。所以**顶层类型的声明一定从第 0 列开始**，而嵌套类型必然缩进——正则锚在
// `^` 上就自动把嵌套类型排除掉了，不需要解析语法树。这条前提有断言盯着
// （`EverySourceFileUsesFileScopedNamespaces`）：哪天有人写回块式命名空间，这条网会先红并说明原因，
// 而不是开始误报。
//
// ## 它**不**判什么
//
// * **不判文档写得好不好**：只判名字出现过。一份把类型名塞进一行清单的文档和一份逐条讲清了
//   "它负责什么"的文档，在这条网眼里一样合格。前半句的活归评审。


//   由父级目录表覆盖，归属无法机械判定，所以不在本网的断言面里。
//   覆盖面因此是"**自带 `AGENTS.md` 的那些目录**"。
// * **不判 `test/`**：那棵树的文档正在分卷（S21 的 T5.6），类型也以测试类为主，名字与文件一一对应，
//   加进断言面只会得到一条没有信息量的清单。
//
// ## 它抓的是哪一类缺陷
//
// S21 建网时首跑红出 **8 个目录、61 个类型**没被点名，两种形态都有：
//   * **新加的类型没补文档**（`Framework/Services/` 的 `AtomicJson*` 一族、`Framework/Windows/`
//     的 `Overlay*` 一族、`Analyzers/` 的八个分析器类）；
//   * **文档把一族兄弟类型写成了"等等"**（`Timeline/` 的 18 个条件/事实节点、`CombatRoutine/`
//     `Scheduling/` 的七个 verdict 记录）——那正是"加第 19 个节点时不会有人想起来改文档"的形状。
public sealed class AgentsTypeInventoryTests
{
    /// <summary>只扫这一棵树的 `src/` 侧：`test/` 见类头最后一条。</summary>
    private const string SourceRoot = "src";

    /// <summary>扫描面自检：自带文档的目录数低于这个数就是目录结构变了，不是"全都合格"。</summary>
    private const int MinimumDocumentedDirectories = 8;

    // 顶层类型声明的头。**锚在 `^`（第 0 列）是这条判据的全部机关**：嵌套类型必然缩进。
    //
    // 两个分支要分开写：`record struct Foo` / `record class Foo` 里的 `struct`/`class` 是 `record` 的
    // 一部分而不是关键字本身，只写一个 `(?:class|record|struct|...)` 会让 `record struct Foo`
    // 匹配出名字 `struct`——首版就是这么在 8 份报告里撒了 `struct` / `void` 两个假名字的。
    private static readonly Regex TopLevelType = new(
        @"^(?:(?:public|internal|private|protected|static|sealed|abstract|partial|readonly|ref|unsafe|file|new)\s+)*"
        + @"(?:class|record(?:\s+(?:class|struct))?|struct|interface|enum)\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)",
        RegexOptions.Compiled | RegexOptions.Multiline);

    // `public delegate void Foo(...)` / `public delegate ActionResult<T> Foo(...)`：返回类型与名字之间
    // 只隔一个"不含空格的类型写法"，所以这里不能用上面的分支（那个分支会把 `void` 当名字）。
    private static readonly Regex TopLevelDelegate = new(
        @"^(?:(?:public|internal|private|protected|static|sealed|abstract|partial|readonly|unsafe|file|new)\s+)*"
        + @"delegate\s+\S+\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)",
        RegexOptions.Compiled | RegexOptions.Multiline);

    // 块式命名空间（`namespace X {`）会让"顶层类型从第 0 列开始"这条前提失效。
    private static readonly Regex BlockScopedNamespace = new(
        @"^\s*namespace\s+[A-Za-z0-9_.]+\s*\{",
        RegexOptions.Compiled | RegexOptions.Multiline);

    [Fact]
    public void EveryDocumentedDirectoryNamesAllOfItsTopLevelTypes()
    {
        var root = RepositoryRoot();
        var directories = DocumentedDirectories(root).ToList();

        Assert.True(directories.Count >= MinimumDocumentedDirectories,
            $"只找到 {directories.Count} 个自带 AGENTS.md 的目录（期望 ≥{MinimumDocumentedDirectories}）——目录结构看起来变了");

        var offenders = new List<string>();
        var measuredTypes = 0;

        foreach (var directory in directories)
        {
            var document = File.ReadAllText(Path.Combine(directory, "AGENTS.md"));
            var types = TopLevelTypesOf(directory).ToList();
            measuredTypes += types.Count;

            var missing = MissingFrom(types, document);
            if (missing.Count == 0) continue;

            offenders.Add(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{0}（{1} / {2} 个类型没被点名）：{3}",
                Path.GetRelativePath(root, directory).Replace(Path.DirectorySeparatorChar, '/'),
                missing.Count,
                types.Count,
                string.Join(", ", missing)));
        }

        Assert.True(measuredTypes >= 80,
            $"只量到 {measuredTypes} 个顶层类型（期望 ≥80），扫描面看起来不对");

        Assert.True(offenders.Count == 0,
            $"这些目录的 AGENTS.md 没有点名它自己声明的全部顶层类型（共 {offenders.Count} 个目录）："
            + Environment.NewLine
            + "  " + string.Join(Environment.NewLine + "  ", offenders)
            + Environment.NewLine
            + "补名字就行——**判据只要求名字出现过**，不要求逐条讲清职责（那归评审）。"
            + Environment.NewLine
            + "成族的兄弟类型（条件节点、verdict 记录、分析器）写成一行清单是可接受的，"
            + Environment.NewLine
            + "但那一行必须把每个名字都写出来：写成\"等等\"就等于下一个类型不会被补进去。");
    }

    /// <summary>
    /// `src/` 下每个 `.cs` 都必须用 file-scoped namespace。
    ///
    /// 这不是风格洁癖，而是上一条断言的**前提**：块式命名空间会把顶层类型推进一层缩进，
    /// 那时 `TopLevelType` 的正则会一条都匹配不到（或者只匹配到恰好没缩进的那些），
    /// 于是这条网会**安静地变成"零个类型全部合格"**。宁可在这里红，也不要在那里绿。
    /// </summary>
    [Fact]
    public void EverySourceFileUsesFileScopedNamespaces()
    {
        var root = RepositoryRoot();
        var offenders = SourceFiles(Path.Combine(root, SourceRoot))
            .Where(file => BlockScopedNamespace.IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/'))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();

        Assert.True(offenders.Count == 0,
            "这些文件用了块式命名空间（`namespace X { }`）："
            + Environment.NewLine
            + "  " + string.Join(Environment.NewLine + "  ", offenders)
            + Environment.NewLine
            + "本仓一律用 file-scoped namespace（`namespace X;`）。`AgentsTypeInventoryTests` 的"
            + Environment.NewLine
            + "\"顶层类型从第 0 列开始\"这条前提就建立在它上面——真要改风格，先把那条断言的取名字逻辑换掉。");
    }

    /// <summary>
    /// **网自己会不会红。** 拿一个肯定不在文档里的类型名喂给同一个判据，必须被判成缺。
    ///
    /// 没有这一条，"`missing` 恒为空"这种错误（比如正则写坏、或者把 `document` 与 `types` 传反）
    /// 照样全绿，而它一眼看不出来。
    /// </summary>
    [Fact]
    public void TheInventoryCheckRejectsATypeThatIsNotInTheDocument()
    {
        var root = RepositoryRoot();
        var directory = DocumentedDirectories(root).First();
        var document = File.ReadAllText(Path.Combine(directory, "AGENTS.md"));
        var types = TopLevelTypesOf(directory).ToList();

        Assert.NotEmpty(types);

        // **必须把探针真的喂进判据。** 上一版只断言 `document` 里没有这个字符串就收工了——
        // 那和"判据能不能判出缺"没有关系：把生产里那个 `missing` 换成恒空列表，它照样绿。
        // （那条正是本文件类头点名的错误形状，而被点名的文件自己也犯了，值得记一笔。）
        // 这里喂两个名字：一个必然缺的探针、一个**确实被文档写过的**真类型。
        const string Probe = "ZzProbeTypeThatIsDefinitelyNotDocumented";
        var documented = types.First(type => IsNamed(type, document));
        var missing = MissingFrom([Probe, documented], document);

        Assert.Equal([Probe], missing);
    }

    /// <summary>
    /// **判据本体**：哪些名字没有出现在文档里。
    ///
    /// 单独抽出来是为了让它**能被直接喂输入**——上面那条自检要断的就是这个函数，而不是文档内容。
    /// </summary>
    private static List<string> MissingFrom(IEnumerable<string> names, string document)
        => names.Where(name => !IsNamed(name, document)).ToList();

    /// <summary>
    /// 文档里有没有"以独立标识符的形式"出现这个名字。
    ///
    /// **不能退化成 `document.Contains(name)`。** 子串匹配会把 `UiSection` 判成"已点名"——因为
    /// `Ui/AGENTS.md` 里写着 `UiSections`（复数，另一个类型）。这条网首版就是这么放过它的：
    /// 一个从来没被单独提过的类型，因为名字是另一个名字的前缀而得分。判据要求前后不是标识符字符。
    /// 反引号、空格、`(`、`.`、句号都算边界，所以 `` `UiSection` `` 与 `UiSection.cs` 都合格。
    /// </summary>
    private static bool IsNamed(string name, string document)
    {
        for (var index = document.IndexOf(name, StringComparison.Ordinal);
             index >= 0;
             index = document.IndexOf(name, index + name.Length, StringComparison.Ordinal))
        {
            var before = index == 0 ? '\0' : document[index - 1];
            var afterIndex = index + name.Length;
            var after = afterIndex >= document.Length ? '\0' : document[afterIndex];
            if (!IsIdentifierChar(before) && !IsIdentifierChar(after)) return true;
        }

        return false;
    }

    private static bool IsIdentifierChar(char value) => char.IsLetterOrDigit(value) || value == '_';

    /// <summary>`src/` 下自带 `AGENTS.md`、且自己声明了至少一个顶层类型的目录。</summary>
    private static IEnumerable<string> DocumentedDirectories(string root)
    {
        return Directory
            .EnumerateDirectories(Path.Combine(root, SourceRoot), "*", SearchOption.AllDirectories)
            .Where(directory => File.Exists(Path.Combine(directory, "AGENTS.md")))
            .Where(directory => TopLevelTypesOf(directory).Any())
            .OrderBy(directory => directory, StringComparer.Ordinal);
    }

    /// <summary>这个目录**自己的**（不递归）`.cs` 文件声明出的顶层类型名，去重后按序。</summary>
    private static IEnumerable<string> TopLevelTypesOf(string directory)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.TopDirectoryOnly))
        {
            var text = File.ReadAllText(file);
            foreach (var match in TopLevelType.Matches(text).Cast<Match>())
                names.Add(match.Groups["name"].Value);
            foreach (var match in TopLevelDelegate.Matches(text).Cast<Match>())
                names.Add(match.Groups["name"].Value);
        }

        return names;
    }

    /// <summary>`src/` 下全部 `.cs`（跳过 `bin` / `obj`）。</summary>
    private static IEnumerable<string> SourceFiles(string sourceRoot)
    {
        return Directory
            .EnumerateFiles(sourceRoot, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
    }

    private static string RepositoryRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "AEAssist4.sln")))
                    return directory.FullName;
            }
        }

        throw new InvalidOperationException(
            $"找不到仓库根（含 AEAssist4.sln 的目录）。BaseDirectory={AppContext.BaseDirectory}，cwd={Directory.GetCurrentDirectory()}");
    }
}
