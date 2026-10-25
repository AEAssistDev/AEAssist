using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 术语黑名单的常驻网：活树里的文档与代码注释不许再出现这些词。
///
/// **它管的是"已经裁决过的"那几个词**，不是全部术语——判据在
/// `docs/conventions/comments-and-i18n.md` 的「裁决表」里。
/// 表里判成"两义必须拆开"的那些组（收口/归一/摊平、替身/桩/夹具/Mock、门控/闸门/关闸…）
/// 一个词都不在这里：它们**各自都是对的**，机械扫描分不出用途，收进来只会逼人写错。
///
/// 三条设计约束，改动前先读：
/// 1. **规则定义文件必须留着自己被禁的词**（`docs/conventions/comments-and-i18n.md`、根 `AGENTS.md`），
///    否则"别用哪个词"这句话说不清；所以它们整份排除。
/// 2. **历史记录整段排除**（`openspec/changes/archive/`）：那里的行号与被禁词是归档时的事实快照。
/// 3. **本文件自己排除自己**：黑名单表里就写着那些词。
/// </summary>
public sealed class TermGlossaryTests
{
    /// <summary>一个被禁的词、它的正确写法、以及为什么（review 时要能一眼看出该改成什么）。</summary>
    private sealed record BannedTerm(string Word, string Preferred, string Why, string? Pattern = null);

    private static readonly BannedTerm[] Banned =
    [
        new("在飞", "在途", "in-flight 写成「在途」，「在飞」是字面直译"),
        new("漂移", "对不上 / 变了", "「漂移」是隐喻，读者要先解码"),
        new("账本", "ledger", "`ledger` 保留英文"),
        new("台账", "ledger", "`ledger` 保留英文"),
        new("冻结目标", "锁定目标", "目标解析后固定住写「锁定」；真的冻结（`Freeze()`/采样配置冻结）才写冻结"),
        new("快捷键", "热键", "`hotkey` 一律写「热键」"),
        new("木人", "训练假人", "训练假人的 NameId 541 是游戏事实，不是简称的借口"),
        new("剑客", "剑士", "国服叫蝰蛇剑士"),
        new("疾跑", "冲刺", "游戏技能名是冲刺"),
        new("抓取", "捕获", "「捕获」是这里的固定说法"),
        new("写盘", "落盘", "持久化统一写「落盘」"),
        new("时间线", "时间轴", "同一个实体不许两个名字"),
        new("起手循环", "起手序列", "plan 的序列叫「起手序列」"),
        new("ForcedQueue", "强制", "内部枚举名漏到了用户面文案里"),
        // 「改回中文」「写回中文」是"回中文"，不是那个按钮名，所以只禁后面没有「文」的那一种。
        new("回中", "重置位置", "按钮文案改成「重置位置」", @"回中(?!文)"),
        // ── 国服技能名 / 量谱名：官方译名见 docs/ffxiv-cn-terminology-sources.md ──────────
        new("追星箭", "完美音调", "Pitch Perfect 的国服官方名是完美音调；追星箭不是游戏术语"),
        new("旅神", "放浪神", "Wanderer 国服叫放浪神（放浪神的小步舞曲）；旅神是社区叫法"),
        new("风咬", "狂风蚀箭", "Stormbite 的国服名是狂风蚀箭，包是 100 级所以用升级后的名字"),
        // 放过「烈毒咬箭」本身：那才是官方名，禁的只是被截短的那一种。
        new("毒咬", "烈毒咬箭", "Caustic Bite 的 100 级国服名是烈毒咬箭", @"(?<!烈)毒咬"),
        new("侧风箭", "侧风诱导箭", "Sidewinder 的国服名是侧风诱导箭"),
        new("广域群射", "百首龙牙箭", "Ladonsbite 的国服名是百首龙牙箭；广域群射是 7.0 之前的旧动作"),
        new("神速歌", "军神的赞美歌", "Army's Paeon 的国服名是军神的赞美歌"),
        new("灵声", "灵魂之声", "量谱上的 Soul Voice 官方叫灵魂之声"),
        new("灵泉", "尾声", "Coda 的国服名是尾声"),
        new("贤人", "贤者", "Mage's Ballad 的国服名是贤者的叙事谣，贤人是错译")
    ];

    /// <summary>
    /// 整份排除的路径（相对仓库根，`/` 分隔）。**逐条写理由**，不许改成一个通配前缀——
    /// 通配会让下一个人把整片目录顺手豁免掉，而这里每一片都有具体原因。
    /// </summary>
    private static readonly (string Path, string Why)[] ExcludedPaths =
    [
        ("docs/conventions/comments-and-i18n.md", "规则定义：必须写出被禁的词才能说明不许用哪个"),
        ("docs/ffxiv-cn-terminology-sources.md", "国服译名对照表：必须写出错译名才能说明该改成什么"),
        ("AGENTS.md", "规则定义（根）：同一条裁决表在这里也有一份摘录"),
        ("test/AEAssist4.CombatRoutine.Tests/DocsNets/TermGlossaryTests.cs", "本文件：黑名单表自己写着这些词"),
        ("openspec/changes/archive/", "已归档的变更提案：被禁词是归档时的事实快照")
    ];

    /// <summary>
    /// 任何深度都要跳过的目录段（构建中间目录是**每个工程各一份**，不在仓库根，所以不参与上面那条"必须存在"的断言）。
    /// </summary>
    private static readonly string[] ExcludedSegments = ["/obj/", "/bin/", "/.superpowers/", "/artifacts/", "/Output/"];

    // 上面三条**不能**放进 `ExcludedPaths`：它们是仓库根目录，而扫描面只有 `docs`/`src`/`test`/`openspec` + 根 `AGENTS.md`，
    // 所以它们永远不是候选文件；写进"必须存在"那份清单只会在干净检出上必红（它们都被 `.gitignore` 忽略，
    // `artifacts/` 更是只在 CI 的 benchmark 步才被创建）。放这里是"万一哪天扫描面扩到仓库根"的护栏。

    // **扫描面：`.github/` 与根目录那些不入 `docs|src|test|openspec` 的文件也在里面。**
    // S21 之前只扫那四棵树 + 根 `AGENTS.md`，于是 `gate.yml` 里写着禁用词也没人红（实测：本文件的注释里
    // 用「漂移」描述"文档与 CI 对不上"，扫描面看不见它）。**真空不认目录**——这条网要挡的是用词，
    // 不是某个目录里的用词。
    private static readonly string[] ScannedExtensions = [".md", ".cs", ".yml", ".yaml", ".props", ".editorconfig"];

    [Fact]
    public void NoBannedTermSurvivesInTheLiveTree()
    {
        var root = RepositoryRoot();
        var files = ScannedFiles(root).ToList();
        Assert.True(files.Count > 200, $"只扫到 {files.Count} 个文件，扫描面太小了——先查排除清单是不是写错成通配了。");

        var hits = Banned
            .SelectMany(term => FindHits(term, files.Select(path => (path, File.ReadAllText(path)))))
            .ToList();

        if (hits.Count > 0)
        {
            var report = string.Join(Environment.NewLine, hits.Take(40)
                .Select(hit => $"  {hit.RelativePath}:{hit.Line} 「{hit.Word}」→ 改成「{hit.Preferred}」（{hit.Why}）"));
            Assert.Fail($"术语黑名单命中 {hits.Count} 处（列前 40 条）：{Environment.NewLine}{report}{Environment.NewLine}"
                + "判据与例外见 docs/conventions/comments-and-i18n.md 的「裁决表」；"
                + "如果这一处是**故意**保留的（规则定义 / 引用被禁词），把它加进本文件的 ExcludedPaths 并写清理由。");
        }
    }

    /// <summary>
    /// 网自己会不会红。**这条不是形式主义**：一条"永远不命中"的扫描和一个全对的仓库长得一模一样，
    /// 而本仓的历史上出现过"软项永远绿"（`Contains` 大小写敏感 + 字段名当方法名）。
    /// </summary>
    [Fact]
    public void TheScanCatchesAPlantedTerm()
    {
        var planted = new[] { ("fake.md", "第一行\n这一发还挂着，所以有 3 个在飞请求\n") };
        var hits = FindHits(Banned.Single(term => term.Word == "在飞"), planted);
        var hit = Assert.Single(hits);
        Assert.Equal(2, hit.Line);
    }

    /// <summary>排除清单里的每条路径都得真的存在——写错一个字母就等于悄悄少扫一片。</summary>
    [Fact]
    public void EveryExcludedPathExists()
    {
        var root = RepositoryRoot();
        foreach (var (path, why) in ExcludedPaths)
        {
            var full = Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full) || Directory.Exists(full), $"排除清单里这条不存在：{path}（{why}）");
        }
    }

    private sealed record Hit(string RelativePath, int Line, string Word, string Preferred, string Why);

    private static IEnumerable<Hit> FindHits(BannedTerm term, IEnumerable<(string Path, string Text)> documents)
    {
        var pattern = term.Pattern ?? Regex.Escape(term.Word);
        var regex = new Regex(pattern, RegexOptions.None, TimeSpan.FromSeconds(2));
        foreach (var (path, text) in documents)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf(term.Word, StringComparison.Ordinal) < 0)
                continue;
            var lines = text.Split('\n');
            for (var index = 0; index < lines.Length; index++)
            {
                if (regex.IsMatch(lines[index]))
                {
                    var relative = Path.GetRelativePath(RepositoryRoot(), path).Replace('\\', '/');
                    yield return new Hit(relative, index + 1, term.Word, term.Preferred, term.Why);
                }
            }
        }
    }

    /// <summary>活树里要扫的文件：按扩展名取，再按排除清单与构建目录过滤（根 `AGENTS.md` 也走同一条排除判据）。</summary>
    private static IEnumerable<string> ScannedFiles(string root)
    {
        var candidates = new List<string>();
        foreach (var directory in new[] { "docs", "src", "test", "openspec", ".github" })
        {
            var full = Path.Combine(root, directory);
            if (Directory.Exists(full))
                candidates.AddRange(Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories));
        }

        candidates.Add(Path.Combine(root, "AGENTS.md"));
        candidates.Add(Path.Combine(root, "README.md"));
        candidates.Add(Path.Combine(root, "Directory.Build.props"));
        candidates.Add(Path.Combine(root, ".editorconfig"));

        foreach (var path in candidates)
        {
            if (!ScannedExtensions.Contains(Path.GetExtension(path)) || !File.Exists(path))
                continue;
            var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (IsExcluded(relative))
                continue;
            yield return path;
        }
    }

    private static bool IsExcluded(string relativePath) =>
        ExcludedPaths.Any(excluded => relativePath.StartsWith(excluded.Path, StringComparison.Ordinal)
            || relativePath.Contains($"/{excluded.Path}", StringComparison.Ordinal))
        || ExcludedSegments.Any(segment => relativePath.Contains(segment, StringComparison.Ordinal));

    // 从测试程序集与当前目录各往上找一次 `AEAssist4.sln`：`dotnet test` 的 cwd 与仓库根不一定一致。
    private static string RepositoryRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var directory = new DirectoryInfo(start);
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "AEAssist4.sln")))
                    return directory.FullName;
                directory = directory.Parent;
            }
        }

        throw new InvalidOperationException(
            $"找不到仓库根（含 AEAssist4.sln 的目录）。BaseDirectory={AppContext.BaseDirectory}，cwd={Directory.GetCurrentDirectory()}");
    }
}
