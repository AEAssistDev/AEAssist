using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// **`openspec/specs/` 能不能被机器核对"是用中文写的、且只写行为"。**
//
// 这条网兑现 `openspec/config.yaml` 的两条规矩：仓库文档用中文写（`config.yaml` 的「语言与风格」
// 一节），以及"结构性落位属于实现外貌，不要写进 specs"（同文件的 `rules.specs` 第二条）。
// 这两条由本文件机械核对。
//
// 五件事，各一条 `[Fact]`：
// 1. 每份 spec 的**散文**汉字占比 ≥ 0.6（量法见 `ChineseProseRatio` 的注释）；
// 2. 每份 spec 的**形状**没被翻译打断（一级标题、Purpose/Requirements、每条 Requirement 都有 Scenario）；
// 3. 没有 spec 描述实现外貌（`.csproj`、行数上限、`--include=*.cs` 这类命令）；
// 4. 每份 spec 的 `## Purpose` 都**长到说清自己是干什么用的**（≥ 50 字符，与 `openspec validate --strict`
//    的 `MIN_PURPOSE_LENGTH` 同一条规则）；
// 5. **网自己会红**：拿一份纯英文样品喂给同一个量法，必须落在门槛以下。
//
// 第 5 条不是形式主义：这条网的核心是一个**阈值**——阈值写错（比如分母取错、或者把汉字数也计入分母两次）
// 会让它恒真，那种错误只有"喂一份必然不合格的样品"才照得出来。
//
// 第 4 条挡的是一个**只有外部校验器看得见**的回归：中文比英文短，Purpose 容易低于
// `openspec validate --all --strict` 的 `MIN_PURPOSE_LENGTH`，而前三条不会红。
public sealed class SpecLanguageTests
{
    /// <summary>汉字占比的门槛。<b>含义是"散文主导语言是中文"，不是"一个英文词都不许有"</b>。</summary>
    private const double MinimumChineseProseRatio = 0.6;

    // 围栏代码块：里面的东西是示例，不是散文。
    private static readonly Regex FencedCodeBlock = new(@"(?ms)^```.*?^```", RegexOptions.Compiled);

    // 行内代码：`` `CombatFrame` `` 这类**契约标识符一律保留英文原文**（`rules.specs` 第三条），
    // 所以它们不该拉低占比——把它们从分母里摘出去，门槛才是"叙述句是中文"。
    private static readonly Regex InlineCode = new(@"`[^`]*`", RegexOptions.Compiled);

    // 规格格式自身要求保留的英文关键字（`SHALL` / `SHALL NOT` 是规范动词，`WHEN`/`THEN`/`AND`
    // 是 scenario 的固定形状）。翻译时不许改它们，所以也不计入分母。
    private static readonly Regex StructuralKeyword = new(
        @"\b(?:SHALL\s+NOT|SHALL|WHEN|THEN|AND|MAY)\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // **裁决表裁定"保留英文"的词，与游戏／行业缩写。它们在中文散文里出现是规定，不是"没翻译"。**
    //
    // 不加这一段，量法会与仓库自己的术语裁决互相打架：`comments-and-i18n.md` 的裁决表要求
    // `lane` / `epoch` / `generation` / `attempt` / `ledger` / `plan` / `resolver` / `catalog` / `rotation`
    // 一律保留英文，而一份正常的中文 spec 里 `resolver` 可能正经出现二十几次——把它算进分母，
    // 等于用"必须写英文"的东西去扣"是不是中文"的分。S20 建这条网时就撞到了这一格：
    // `combat-routine-resolver-pipeline` 已经全篇中文，只因 `resolver` 出现 28 次而被判 0.577。
    //
    // 逐项出处：前九个词来自裁决表（`docs/conventions/comments-and-i18n.md`）；`Always`/`Gcd`/`Ogcd`
    // 是 lane 的契约取值；`ACR`/`ABI`/`ALC`/`DLL`/`API`/`IPC`/`RPC`/`HTTP`/`JSON`/`UI`/`GCD`/`oGCD`/`FFXIV`
    // 是本领域没有中文替代的缩写；`Dalamud`/`Core` 是专名。
    private static readonly Regex ReservedEnglish = new(
        @"(?i)\b(?:lane|lanes|epoch|epochs|generation|generations|attempt|attempts|ledger|ledgers"
        + @"|plan|plans|resolver|resolvers|catalog|catalogs|rotation|rotations"
        + @"|Always|Gcd|Ogcd|GCD|oGCD|ACR|ABI|ALC|DLL|API|IPC|RPC|HTTP|JSON|UI|FFXIV|Dalamud|Core)\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // 一级标题一行：`# combat-routine-xxx Specification`。能力名与 `Specification` 这个词是格式，不是散文。
    private static readonly Regex TitleLine = new(@"^#[^#].*$", RegexOptions.Compiled | RegexOptions.Multiline);

    // `## Purpose` / `## Requirements` 两行。
    private static readonly Regex SectionHeading = new(
        @"^##[ \t]*(?:Purpose|Requirements)[ \t]*$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    // `### Requirement:` / `#### Scenario:` 这两个**标签**，标签留着、后面的标题算散文。
    private static readonly Regex HeadingLabel = new(
        @"^#{3,4}[ \t]*(?:Requirement|Scenario)[ \t]*:[ \t]*",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex ChineseCharacter = new(@"[\u4e00-\u9fff]", RegexOptions.Compiled);

    private static readonly Regex LatinLetter = new("[A-Za-z]", RegexOptions.Compiled);

    // ---- 形状断言用 ----
    private static readonly Regex RequirementHeading = new(
        @"^###[ \t]+Requirement[ \t]*:[ \t]*(?<title>.+)$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex ScenarioHeading = new(
        @"^####[ \t]+Scenario[ \t]*:[ \t]*(?<title>.+)$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex WhenBullet = new(@"^[ \t]*-[ \t]*\*\*WHEN\*\*", RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex ThenBullet = new(@"^[ \t]*-[ \t]*\*\*THEN\*\*", RegexOptions.Compiled | RegexOptions.Multiline);

    // ---- Purpose 长度断言用（与 `openspec` 的 `MIN_PURPOSE_LENGTH` 同值）----
    private const int MinimumPurposeLength = 50;

    // `\r?` 不能省：`Multiline` 的 `$` 匹配在 `\n` 之前，而 CRLF 文件的行尾带着 `\r`——
    // 少了它，CRLF 那几份 spec 的 `## Purpose` 会一个都匹配不上（首版就是这么漏掉 8 份的，
    // 症状是它们报"0 字符"而不是报长度不够）。
    private static readonly Regex PurposeHeading = new(
        @"^##[ \t]+Purpose[ \t]*\r?$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex RequirementsHeading = new(
        @"^##[ \t]+Requirements[ \t]*\r?$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    // ---- 题材越界（`config.yaml` 的 `rules.specs` 第二条）----
    //
    // 判断口径：spec 只说"系统该怎样表现"，所以**点名构建文件、点名源码文件、给行数上限、
    // 给可执行命令**这四类都是实现外貌。判据宁可窄一点、每条都写得出来由，不要写成
    // "spec 里不许出现 `.cs`"——那会把 `IRoutinePackage` 这类契约名一起扫掉。
    private static readonly (Regex Pattern, string Why)[] OutOfScopePatterns =
    [
        (new Regex(@"\.csproj\b", RegexOptions.Compiled),
            "点名构建文件：spec 管行为，工程文件长什么样归 AGENTS.md / docs"),
        (new Regex(@"\.cs\b", RegexOptions.Compiled),
            "点名源码文件：文件怎么切分是外貌，行为契约不该依赖它"),
        (new Regex(@"不超过[ \t]*[0-9]+[ \t]*行|[0-9]+[ \t]*行[ \t]*(?:的)?上限|exceeds[ \t]+[0-9]+[ \t]+lines", RegexOptions.Compiled),
            "行数上限是外貌判据：一个文件多少行不影响可验收的行为"),
        (new Regex(@"--include=|grep[ \t]+-r", RegexOptions.Compiled),
            "可执行命令不是行为：spec 的 WHEN/THEN 要能被任何手段验收，不绑定某条 shell")
    ];

    [Fact]
    public void EverySpecIsWrittenInChinese()
    {
        var offenders = new List<string>();
        var measured = 0;

        foreach (var (capability, path) in SpecFiles())
        {
            measured++;
            var ratio = ChineseProseRatio(File.ReadAllText(path));
            if (ratio >= MinimumChineseProseRatio) continue;
            offenders.Add(string.Format(
                CultureInfo.InvariantCulture,
                "{0}（{1:F3}）",
                capability,
                ratio));
        }

        // 扫描面自己也要被盯住：`openspec/specs/` 被改名或清空时，上面那个循环一次都不跑、
        // 一条 offender 都不产生，这条网会退化成"零份 spec 全部合格"。
        Assert.True(measured >= 30, $"只量到 {measured} 份 spec，扫描面看起来不对（期望 ≥30）");

        Assert.True(offenders.Count == 0,
            $"散文汉字占比低于 {MinimumChineseProseRatio} 的 spec（共 {offenders.Count} 份，量了 {measured} 份）："
            + Environment.NewLine
            + "  " + string.Join(Environment.NewLine + "  ", offenders)
            + Environment.NewLine
            + "量法：先摘掉行内代码、围栏代码块、结构性英文关键字（SHALL / SHALL NOT / WHEN / THEN / AND / MAY）、"
            + "格式标题，以及裁决表裁定保留英文的词与领域缩写（lane / plan / resolver / catalog / rotation / ACR / GCD…），"
            + "再用「汉字数 ÷ (汉字数 + 拉丁字母数)」算。契约标识符放在反引号里就照原样保留英文。");
    }

    [Fact]
    public void EverySpecKeepsTheRequirementScenarioShape()
    {
        var problems = new List<string>();
        var specs = 0;

        foreach (var (capability, path) in SpecFiles())
        {
            specs++;
            var text = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);

            var title = TitleLine.Match(text);
            if (!title.Success || !title.Value.Contains(capability, StringComparison.Ordinal))
                problems.Add($"{capability}/spec.md：一级标题必须是 `# {capability} Specification`");

            foreach (var heading in new[] { "## Purpose", "## Requirements" })
            {
                if (!SectionHeading.IsMatch(text) || !text.Contains(heading, StringComparison.Ordinal))
                    problems.Add($"{capability}/spec.md：缺 `{heading}`");
            }

            var requirements = RequirementHeading.Matches(text);
            if (requirements.Count == 0)
                problems.Add($"{capability}/spec.md：一条 `### Requirement:` 都没有");

            for (var i = 0; i < requirements.Count; i++)
            {
                var name = requirements[i].Groups["title"].Value.Trim();
                if (name.Length == 0)
                    problems.Add($"{capability}/spec.md：第 {i + 1} 条 Requirement 没有标题");

                // 这条 Requirement 的正文到"下一条 Requirement 或文件末尾"为止。
                var start = requirements[i].Index;
                var end = i + 1 < requirements.Count ? requirements[i + 1].Index : text.Length;
                var body = text[start..end];

                if (ScenarioHeading.Matches(body).Count == 0)
                    problems.Add($"{capability}/spec.md：Requirement「{name}」没有 `#### Scenario:`");

                if (!WhenBullet.IsMatch(body))
                    problems.Add($"{capability}/spec.md：Requirement「{name}」没有 `- **WHEN**`");

                if (!ThenBullet.IsMatch(body))
                    problems.Add($"{capability}/spec.md：Requirement「{name}」没有 `- **THEN**`");
            }

            // 规格是 WHEN/THEN 的可验收行为：整份文件里三样缺任何一样都不成立。
            if (!WhenBullet.IsMatch(text))
                problems.Add($"{capability}/spec.md：整份文件没有一条 `- **WHEN**`");
            if (!ThenBullet.IsMatch(text))
                problems.Add($"{capability}/spec.md：整份文件没有一条 `- **THEN**`");
        }

        Assert.True(specs >= 30, $"只读到 {specs} 份 spec，扫描面看起来不对（期望 ≥30）");

        Assert.True(problems.Count == 0,
            $"规格形状有问题（共 {problems.Count} 处）："
            + Environment.NewLine
            + "  " + string.Join(Environment.NewLine + "  ", problems));
    }

    [Fact]
    public void NoSpecDescribesImplementationAppearance()
    {
        var problems = new List<string>();

        foreach (var (capability, path) in SpecFiles())
        {
            var text = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
            // 行内代码里的标识符不算"点名文件"：`` `AEAssist4.ACR.Demo.csproj` `` 与裸写一样是外貌，
            // 所以**不**先摘掉反引号——这里要的正是"连反引号里点名构建文件也不行"。
            var lines = text.Split('\n');
            foreach (var (pattern, why) in OutOfScopePatterns)
            {
                for (var i = 0; i < lines.Length; i++)
                {
                    if (!pattern.IsMatch(lines[i])) continue;
                    problems.Add($"{capability}/spec.md:{i + 1}：{why}（命中 `{pattern}`）");
                }
            }
        }

        Assert.True(problems.Count == 0,
            $"spec 里出现实现外貌（共 {problems.Count} 处）："
            + Environment.NewLine
            + "  " + string.Join(Environment.NewLine + "  ", problems)
            + Environment.NewLine
            + "这些条款该挪进各目录的 `AGENTS.md` 或 `docs/`；`openspec/config.yaml` 的 `rules.specs` 第二条写明了这个边界。");
    }

    [Fact]
    public void EveryPurposeSaysWhatTheCapabilityIsFor()
    {
        var offenders = new List<string>();
        var measured = 0;

        foreach (var (capability, path) in SpecFiles())
        {
            measured++;
            var purpose = PurposeSection(File.ReadAllText(path));
            if (purpose is not null && purpose.Length >= MinimumPurposeLength) continue;
            offenders.Add(string.Format(
                CultureInfo.InvariantCulture,
                "{0}（{1} 字符）",
                capability,
                purpose?.Length ?? 0));
        }

        Assert.True(measured >= 30, $"只量到 {measured} 份 spec，扫描面看起来不对（期望 ≥30）");

        Assert.True(offenders.Count == 0,
            $"`## Purpose` 短于 {MinimumPurposeLength} 字符的 spec（共 {offenders.Count} 份）："
            + Environment.NewLine
            + "  " + string.Join(Environment.NewLine + "  ", offenders)
            + Environment.NewLine
            + "这是 `openspec validate --all --strict` 的 `MIN_PURPOSE_LENGTH` 规则，不是本仓自定的："
            + Environment.NewLine
            + "  " + "openspec validate --all --strict"
            + Environment.NewLine
            + "Purpose 要回答\"这个能力是干什么用的、读者据此能判断什么\"，不是一句标题。"
            + Environment.NewLine
            + "**注意中文比英文短**：同一句话翻成中文，字符数通常只剩六到七成——S20 有 20 份就是"
            + Environment.NewLine
            + "这么从 73~155 字符掉到 24~49 的，外部校验器当场从 36/0 变成 14/20 失败。"
            + Environment.NewLine
            + "所以翻译完 Purpose 要**按字符数量一遍**，别按\"意思到了\"判。");
    }

    /// <summary>
    /// `## Purpose` 与 `## Requirements` 之间的正文，按 `openspec` 的口径取 `Trim()` 之后的样子。
    /// 段落标题本身不算。找不到 `## Purpose` 时返回 null——形状那一条会先报它。
    /// </summary>
    private static string? PurposeSection(string text)
    {
        var match = PurposeHeading.Match(text);
        if (!match.Success) return null;
        var rest = text[(match.Index + match.Length)..];
        var end = RequirementsHeading.Match(rest);
        var body = end.Success ? rest[..end.Index] : rest;
        return body.Trim();
    }

    [Fact]
    public void TheRatioMeasureRejectsAPlainEnglishSpec()
    {
        // 样品里**故意带上裁决表裁定保留英文的词**（resolver / lane / plan / catalog / rotation）：
        // 这份量法把它们摘出分母，所以"带这些词也不能当挡箭牌"必须由这条断言证明，否则
        // 摘除清单就成了"只要每句塞几个 reserved 词就能混过去"的后门。
        var english = string.Join(
            Environment.NewLine,
            "# combat-routine-sample Specification",
            string.Empty,
            "## Purpose",
            string.Empty,
            "Define deterministic behaviour for a sample capability.",
            string.Empty,
            "## Requirements",
            string.Empty,
            "### Requirement: The sample preserves behaviour",
            "The sample resolver SHALL preserve observable behaviour across every lane and SHALL NOT return a fallback for a plan or catalog entry; the rotation keeps the declared order.",
            string.Empty,
            "#### Scenario: A caller asks for a value",
            "- **WHEN** a caller asks for a value",
            "- **THEN** the resolver returns the declared value without falling back");

        Assert.True(
            ChineseProseRatio(english) < MinimumChineseProseRatio,
            "量法把一份纯英文 spec 判成了合格——阈值或分母算错了，这条网会恒真");

        // 反面也要钉：同一份内容换成中文叙述，量法必须判合格。只钉一头的话，
        // "永远返回 0" 也能让上面那条通过。
        var chinese = string.Join(
            Environment.NewLine,
            "# combat-routine-sample Specification",
            string.Empty,
            "## Purpose",
            string.Empty,
            "规定这个示例能力的行为。",
            string.Empty,
            "## Requirements",
            string.Empty,
            "### Requirement: 示例保持原有行为",
            "示例 SHALL 保持可观测行为，SHALL NOT 返回兜底值。",
            string.Empty,
            "#### Scenario: 调用方要一个值",
            "- **WHEN** 调用方要一个值",
            "- **THEN** 示例返回声明的值，不回落");

        Assert.True(
            ChineseProseRatio(chinese) >= MinimumChineseProseRatio,
            "量法把一份中文 spec 判成了不合格——门槛或摘除规则写错了");
    }

    /// <summary>
    /// 散文里汉字占（汉字 + 拉丁字母）的比例。**"散文"= 摘掉下面六样之后的剩余文本**：
    /// 1. 围栏代码块（示例，不是叙述）；
    /// 2. 行内代码（契约标识符一律保留英文，`rules.specs` 第三条）；
    /// 3. 结构性英文关键字（`SHALL` / `SHALL NOT` / `WHEN` / `THEN` / `AND` / `MAY`）；
    /// 4. 一级标题整行（能力名 + `Specification` 是格式）；
    /// 5. `## Purpose` / `## Requirements` 两行与 `Requirement:` / `Scenario:` 两个标签（标题文字本身算散文）；
    /// 6. **裁决表裁定保留英文的词与领域缩写**（见 <see cref="ReservedEnglish"/>——它们是"规定写英文"，
    ///    拿它们去扣"是不是中文"的分，量法就与仓库自己的术语裁决打架了）。
    /// </summary>
    private static double ChineseProseRatio(string text)
    {
        var prose = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        prose = FencedCodeBlock.Replace(prose, " ");
        prose = InlineCode.Replace(prose, " ");
        prose = StructuralKeyword.Replace(prose, " ");
        prose = ReservedEnglish.Replace(prose, " ");
        prose = TitleLine.Replace(prose, " ");
        prose = SectionHeading.Replace(prose, " ");
        prose = HeadingLabel.Replace(prose, " ");

        var chinese = ChineseCharacter.Matches(prose).Count;
        var latin = LatinLetter.Matches(prose).Count;
        var total = chinese + latin;
        return total == 0 ? 1d : (double)chinese / total;
    }

    /// <summary>`openspec/specs/` 下每一份 `<capability>/spec.md`，按能力名排序。</summary>
    private static IEnumerable<(string Capability, string Path)> SpecFiles()
    {
        var specs = Path.Combine(RepositoryRoot(), "openspec", "specs");
        Assert.True(Directory.Exists(specs), $"找不到规格目录：{specs}");

        return Directory
            .EnumerateDirectories(specs)
            .Select(directory => (Capability: Path.GetFileName(directory), Path: Path.Combine(directory, "spec.md")))
            .Where(entry => File.Exists(entry.Path))
            .OrderBy(entry => entry.Capability, StringComparer.Ordinal);
    }

    // 与 `DocReferenceTests.RepositoryRoot` 同一套口径：从 `AppContext.BaseDirectory` 与 cwd
    // 各向上找一次含 `AEAssist4.sln` 的目录。**不猜工作目录**——按 cwd 相对路径找会在
    // `dotnet test` 与"在仓库根跑 `dotnet run`"两种情形下给出不同答案。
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
