using System.Text.RegularExpressions;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 宿主文案的机械网：loc 表里每一句文案都必须真的被渲染。
//
// 判据是反的：**没被引用的键就是缺陷**，不是"留着以后用"。理由是一次实测——
// 有一大批 `combat.*` 键在生产代码里没有任何调用点（`combat.qt_toggles`、整个热键簇…），
// 它们照旧框架的界面文案搬过来、界面没建。留着的代价不是几行 JSON，而是下一个人会把
// `combat.qt_toggles` 当成"这里已经有 QT 面板"。同一张网还钉住反方向（见第三条），
// 那一侧是另一个真空：`App.Loc` 查不到时原样返回 key，界面上就是把 `combat.foo_bar` 画给用户，
// 既不抛异常也不打日志，没有任何断言会红。
//
// **S21 把第一条与第二条从 `combat.*` 扩到了全部前缀**（`home.*` / `config.*` / `module.*` /
// `bw.*` …）。理由很直接：真空不认前缀。一条 `home.verify` 死掉，症状与 `combat.qt_toggles` 一模一样
// ——表里有、界面上没有、没有任何东西会红。扩之前实测过当前面：**100 个键、0 个死键**，
// 所以这不是"先放宽再补"，是把判据对齐到它本来该有的宽度。
public sealed class HostLocalizationCoverageTests
{
    // 运行期拼出来的键：源码里**搜不到字面量**，但它们不是死键，所以不进"没被引用"清单。
    //
    // 每一条必须写清"谁拼的"（`文件:行号` 与拼法），并在这里逐键列出。**不许写成前缀通配**
    // （例如"`combat.timeline_*` 全部豁免"）——那样这张网当场等于没有：真正死掉的键会被前缀一起放过。
    // 当前为空是真的为空：宿主侧每一个 `combat.*` 键都是字面量。**但这不是"全仓没有拼接键"**
    // ——宿主侧确实有查表拼装的形态（`RotationPanel.cs:87` 的 `App.Loc(pageKeys[i])`、
    // `ConfigWindow.cs` 与 `MainWindow` 里走 `LocKey` 的那些），它们拼不出新键、只能从已声明的键里挑，
    // 所以不需要豁免；而**第一个 Fact 只看 `combat.*` 里有没有字面量，`AllKeys` 之后覆盖全部前缀，
    // 两边都只认字面量**——查表拼装那一侧（键改名/写错）没有网盯着，这是已知缺口，不是这条网的本意。
    private static readonly Dictionary<string, string> ConcatenatedKeys = new(StringComparer.Ordinal)
    {
        // ["combat.xxx_hint"] = "由 `RotationPanel.cs:123` 的 `\"combat.\" + suffix + \"_hint\"` 拼出",
    };

    [Fact]
    public void EveryHostLocKeyIsReferenced()
    {
        var root = RepositoryRoot();
        var sources = SourceTexts(root);
        Assert.NotEmpty(sources);

        var suspicious = new List<string>();
        foreach (var language in LocaleFiles)
        {
            var keys = AllKeys(LocalePath(root, language));
            // 解析本身要有个下限：正则写坏时 0 个键会让循环空转，这条网就静默失效了。
            Assert.NotEmpty(keys);

            foreach (var key in keys)
            {
                // 拼接键没有字面量，用豁免表放行（反过来见下面那段"例外清单过期"）。
                if (ConcatenatedKeys.ContainsKey(key))
                    continue;
                if (!sources.Any(text => text.Contains($"\"{key}\"", StringComparison.Ordinal)))
                    suspicious.Add($"{language}:{key}");
            }
        }

        Assert.True(suspicious.Count == 0, $"这些宿主文案没有任何渲染点，删掉或接上：{string.Join(", ", suspicious)}");

        // 豁免表也得被这张网反过来盯着：列进豁免却已经不在表里的键说明例外过期了，
        // 留着它只会让下一个真正的死键顺着一条假例外溜过去。
        foreach (var language in LocaleFiles)
        {
            var keys = AllKeys(LocalePath(root, language));
            var stale = ConcatenatedKeys.Keys.Where(key => !keys.Contains(key)).Order(StringComparer.Ordinal).ToArray();
            Assert.True(stale.Length == 0, $"{language} 里已经没有这些键了，豁免表要一起删：{string.Join(", ", stale)}");
        }

        // 每条豁免都要有理由——空理由等于一条裸前缀豁免。
        Assert.All(ConcatenatedKeys, pair => Assert.False(string.IsNullOrWhiteSpace(pair.Value), $"{pair.Key} 的豁免理由不能为空"));
    }

    [Fact]
    public void BothLanguagesDeclareTheSameKeys()
    {
        var root = RepositoryRoot();
        var zh = AllKeys(LocalePath(root, "zh-cn.json"));
        var en = AllKeys(LocalePath(root, "en.json"));
        Assert.NotEmpty(zh);
        Assert.NotEmpty(en);
        Assert.True(zh.SetEquals(en), $"两份语言表的键不一致：缺 {string.Join(", ", zh.Except(en).Order(StringComparer.Ordinal))}；多 {string.Join(", ", en.Except(zh).Order(StringComparer.Ordinal))}");
    }

    // 反方向：源码里 `App.Loc("...")` 用到的每个字面量键，都必须在 zh-cn 与 en 两份表里都存在。
    //
    // 这条补的是第二个真空，与第一条同一类：查不到键时 `App.Loc` 原样返回 key，界面上直接把
    // `combat.foo_bar` 画给用户，不抛异常也不打日志，任何测试都不会红。第一条管"表里的键有没有人用"，
    // 这条管"用的键在不在表里"，两边都空着才叫一致。
    // 覆盖**全部**前缀而不只是 `combat.`：真空不认前缀，`home.*` / `config.*` / `module.*` 漏一条
    // 在界面上是同一种症状。拼出来的键（`App.Loc(variable)`）不在本条的断言面里，那是第一条豁免表的事。
    [Fact]
    public void EveryAppLocLiteralKeyExistsInBothTables()
    {
        var root = RepositoryRoot();
        var referenced = new SortedSet<string>(
            SourceTexts(root)
                .SelectMany(text => Regex.Matches(text, "App\\.Loc\\(\"([^\"]+)\"").Select(match => match.Groups[1].Value)),
            StringComparer.Ordinal);
        Assert.NotEmpty(referenced);

        foreach (var language in LocaleFiles)
        {
            var declared = AllKeys(LocalePath(root, language));
            var missing = referenced.Where(key => !declared.Contains(key)).ToArray();
            Assert.True(missing.Length == 0, $"{language} 里缺这些键，界面会把裸键画给用户：{string.Join(", ", missing)}");
        }
    }

    private static readonly string[] LocaleFiles = ["zh-cn.json", "en.json"];

    private static string LocalePath(string root, string fileName)
        => Path.Combine(root, "src", "AEAssist4", "Config", "loc", fileName);

    // 生产源码的全部文本（`src/AEAssist4` 下的 `.cs`，跳过 `bin`/`obj`）。
    // 判据是"这串字面量在源码里出现过"，所以这里读全文而不是只抽 `App.Loc(...)` 的实参：
    // 常量表、查表、别处的字符串引用都算"有人用"。
    // 已知松弛：注释里写一次也会被算成有引用（没人会在注释里挂一个死键，所以没为它加解析）；
    // 代价是反方向（第三条）也必须一起在，它管的是"键在不在表里"这个真正会画到用户脸上的错。
    private static string[] SourceTexts(string root)
        => Directory.GetFiles(Path.Combine(root, "src", "AEAssist4"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(File.ReadAllText)
            .ToArray();


    private static HashSet<string> AllKeys(string path)
        => Regex.Matches(File.ReadAllText(path), "\"([^\"]+)\"\\s*:")
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

    // 从输出目录往上找到含 AEAssist4.sln 的那一级（与 ContractsSurfaceTests / DebugRpcSettingsTests 同法）。
    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AEAssist4.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
