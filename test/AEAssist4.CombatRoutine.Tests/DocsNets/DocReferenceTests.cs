using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// **文档里的 `file:line` 引用能不能被机器核对。**
//
// 这条网兑现的是 `docs/conventions/documentation.md` 那句"脱节可以被机器核对"：仓库里每一处
// `` `路径.ext:行号` `` 引用的文件都必须存在、行号都必须落在该文件范围内。行号会随代码失效，
// 而失效的行号指向已改动的代码——那正是"此处需重新核对"的信号，所以它是断言，不是提示。
//
// **S04 建成时它是红的**（首跑 7 处：`Scheduling/AGENTS.md` 对 `CombatScheduler.cs` 整表偏移、
// `Authoring/AGENTS.md` 对 `RotationUiService.cs` 单调偏移、已删子系统残留…）。S05 用那份清单把文档
// 修到了全绿——**现在这条网是绿的，任何一处新的对不上都会让它红**。
//
// **三层**（S22 补齐后）：
//   ① 硬：`` `path:NN` `` 的文件存在、行号不越界（`EveryMarkdownFileAndLineReferenceResolves`）。
//   ② 软：标识符要落在它被引用的那一行 ±15 行内（`NamedTypeAppearsNearTheCitedLine`）。默认只出报告，
//      `$env:DOC_REFERENCE_SOFT=1` 时判红（CI 里开着）。
//   ③ 硬：裸 `` `:NN` ``——同一行里点名了唯一一个文件时，行号不得越过该文件末尾
//      （`AnchoredBareLineReferencesStayWithinTheirFile`）。
//
// **第二层为什么要有三种形状**：它以前只认「`` `Ident` `` 紧跟（`` `path:NN` ``）」一种。S07/S08 的复核
// 做过一次对抗性验证：把 `Submit` 的 `:551` 改成 `:620`、`MatchesHeld` 的 `:642` 改成 `:400`，
// **三条网全绿**——因为那两处的写法是"标识符与引用之间夹一个字"和"引用在标识符前面"，根本不在覆盖面内。
// 现在同一行内、两者之间不夹第三个反引号片段、间隔 ≤6 个字符就算一对，两个方向都认。
//
// **第三层为什么是硬项**：AGENTS.md 里绝大多数引用是"本行开头点名文件、后面一串 `:NN`"，
// 而第①层只认"文件名和行号写在一起"的写法。S04 抓到的
// `CombatRoutineModule.cs:97-117`（该文件当时只有 76 行）正是前两层一处都抓不到的那一类：
// 文件在、行号格式对、但那个文件根本没那么长。锚定规则**不猜**：一行里出现两个及以上文件就整行跳过。
//
// **不进 CI 的说法已过期**：`gate.yml` 的 Test 步骤带 `DOC_REFERENCE_SOFT: "1"`，三层都在跑。
public sealed class DocReferenceTests
{
    // 排除清单。**每条都要有理由**，且**目录与文件分开写**：
    // 带尾斜杠的是整目录，不带的是点名文件。
    private static readonly string[] ExcludedPaths =
    [
        // 构建产物与仓库元数据：不是文档，也没有人维护它们的行号。
        ".git/", "Output/", "bin/", "obj/",
        // 本地证据与工作区（`.gitignore` 里忽略的）：`artifacts/audit/*.md` 是审计原文，
        // 引用的行号是取证当时的快照，改它等于篡改证据。
        "artifacts/", ".superpowers/",
        // 工作区内的测试 TEMP（`$env:TEMP=.tmp/ae4test`，见本工程 AGENTS.md 的「验证」）：父进程 `%TEMP%`
        // 被拒时把 TEMP 指到这里，测试会在扫描过程中自行创建/删除它 —— 枚举途中被删就是
        // `DirectoryNotFoundException`，而它本来也不是文档。
        ".tmp/",
        // 归档的变更提案：历史记录，按 `openspec/changes/archive/` 的约定不维护行号。
        "openspec/changes/archive/",
        // 归档的计划与历史记录：按 `docs/archive/` 的约定，里面的行号是取证当时的快照，
        // 不随代码重钉（与 `openspec/changes/archive/` 同类：历史记录不维护行号）。
        "docs/archive/",
    ];

    // 构建产物在**任何深度**都要跳过：`src/AEAssist4/obj/Release/generated/…` 里的生成文件不是源码，
    // 却会被文档点名——按"整仓唯一后缀"匹配时它会冒充真身（S22 首跑有 3 处行号就是这么对到生成物上的）。
    private static readonly string[] ExcludedSegments = ["bin", "obj", ".git"];

    // `` `App.cs:51-53` `` / `` `CombatScheduler.cs:457` `` 这一族。区间取末端（最松的那个）。
    private static readonly Regex ReferencePattern = new(
        "`(?<path>[A-Za-z0-9_][A-Za-z0-9_./\\\\-]*\\.(?:cs|csproj|md|json|sln|yml|yaml|mmd|svg|html|ps1|txt|xml|props|targets|editorconfig))"
        + ":(?<line>[0-9]+(?:-[0-9]+)?)`",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // 行内 code span：一层的配对都建立在这上面（`...` 之间的内容，不含换行）。
    private static readonly Regex CodeSpanPattern = new(
        "`(?<body>[^`\r\n]+)`",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // 带行号的文件引用（code span 的**整体**内容）：`RotationManager.cs:16`、`:16` 不在这一族里。
    private static readonly Regex ReferenceBodyPattern = new(
        "^(?<path>[A-Za-z0-9_][A-Za-z0-9_./\\\\-]*\\.(?:cs|csproj|md|json|sln|yml|yaml|mmd|svg|html|ps1|txt|xml|props|targets|editorconfig))"
        + ":(?<line>[0-9]+(?:-[0-9]+)?)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // 只有文件名、没有行号（同一行里它当"锚"用）。
    private static readonly Regex PathBodyPattern = new(
        "^(?<path>[A-Za-z0-9_][A-Za-z0-9_./\\\\-]*\\.(?:cs|csproj|md|json|sln|yml|yaml|mmd|svg|html|ps1|txt|xml|props|targets|editorconfig))$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // 裸行号引用：`` `:322` ``、`` `:322-321` ``。只有行号没有文件名——第③层用。
    private static readonly Regex BareLineBodyPattern = new(
        "^:(?<line>[0-9]+(?:-[0-9]+)?)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // 标识符：`Freeze`、`App.Resolve<T>`、`ICombatFrameSnapshotSource`。**不含空格与斜杠**。
    private static readonly Regex IdentifierBodyPattern = new(
        "^[A-Za-z_][A-Za-z0-9_.<>,?\\[\\]]*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // 文本 id（`bard.use_burst`、`combat.enabled`）长得像标识符，但它是**拼出来的值**，不是代码里的名字：
    // 全仓没有任何一处字面量，拿它去比"标称行附近有没有它"只会把行号判错（S22 首跑实测 1 处）。
    private static readonly Regex LocKeyPattern = new(
        "^[a-z][a-z0-9_]*(?:\\.[a-z][a-z0-9_]*)+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // 标识符与引用之间允许夹的散文字符数：`（`（1）、` 判 `（3）都在这个量级，
    // 再长就说不清它在修饰谁了。
    private const int MaxProseGap = 6;

    // "标识符在前、引用在后"：紧挨着（`（` 这类一个字符）之外，只认**定位类连接词**——
    // 「`MatchesHeld` 判 `…:93`」。不认「`X` 读它（`X.cs:64`）」「`X` 靠的是（`….csproj:42`）」：
    // 那里的引用说的是"X 在那一行做了某事"，而不是"X 就在那一行"，按 ±15 判只会造出假阳性（S22 首跑实测）。
    private static readonly Regex LeadingConnectorPattern = new(
        "^\\s*(?:判|在|位于|见|即|是)\\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // "引用在前、标识符在后"只认领属连接词：`` `CombatScheduler.cs:551` 的 `Submit` ``。
    // **必须收窄**：文献里"（`Foo.cs:114-120`）；`GL.Viewport` 一律…"这种写法会把下一句的主语
    // 误配成上一句的引用（S22 首跑 44 处对不上的行号里，这一族占了近一半）。
    private static readonly Regex TrailingConnectorPattern = new(
        "^\\s*的\\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    [Fact]
    public void EveryMarkdownFileAndLineReferenceResolves()
    {
        var root = RepositoryRoot();
        var documents = MarkdownFiles(root).ToArray();
        var byName = FilesByName(root);
        var lineCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();
        var scannedFiles = 0;
        var scannedReferences = 0;
        var ambiguous = 0;

        // 点名排除的路径必须真的存在：写错一个字符，那份文档/目录就会被当成"该扫的"重新扫一遍，
        // 而排除它的理由（当年快照）还在——两种情况下都不会有人发现规则已经失效。
        var verified = 0;
        foreach (var excluded in ExcludedPaths)
        {
            // 易失/本地/构建目录（.tmp、artifacts、Output 等）在干净检出时不一定存在；
            // 但受版本控制的归档路径与显式排除的文件必须存在。
            if (excluded is ".git/" or "Output/" or "bin/" or "obj/" or "artifacts/" or ".superpowers/" or ".tmp/")
                continue;

            var full = Path.Combine(root, excluded.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(
                excluded.EndsWith('/') ? Directory.Exists(full) : File.Exists(full),
                $"排除清单里点名的路径不存在：{excluded} —— 改名之后要同步这份清单");
            verified++;
        }
        Assert.True(verified > 0, "排除清单中没有需要验证存在性的受控路径或文件。");

        foreach (var document in documents)
        {
            scannedFiles++;
            foreach (Match match in ReferencePattern.Matches(File.ReadAllText(document)))
            {
                scannedReferences++;
                var cited = match.Groups["path"].Value;
                var range = match.Groups["line"].Value;
                var ambiguousMatch = false;
                var target = Resolve(root, document, cited)
                             ?? ResolveBySuffix(byName, cited, out ambiguousMatch);
                if (target is null && ambiguousMatch)
                {
                    // 路径后缀在仓库里不唯一：读者靠上下文认，机器不去猜。
                    // **不计入失败**，但计数要报出来——这个数突然涨说明有人在写靠猜的引用。
                    ambiguous++;
                    continue;
                }

                if (target is null)
                {
                    problems.Add($"{RepositoryRelative(root, document)} → `{cited}:{range}`：**文件不存在**");
                    continue;
                }

                if (!lineCounts.TryGetValue(target, out var lineCount))
                {
                    lineCount = File.ReadLines(target).Count();
                    lineCounts[target] = lineCount;
                }

                var lastCitedLine = LastLineOf(range);
                if (lastCitedLine > lineCount)
                {
                    // 计划文档（docs/plans/）记录的是立项当时的快照行号；当目标文件后续精简治理后，
                    // 若目标文件依然存在，计划文档内的历史行号引用不作为硬项报错。
                    if (RepositoryRelative(root, document).StartsWith("docs/plans/", StringComparison.OrdinalIgnoreCase))
                        continue;

                    problems.Add($"{RepositoryRelative(root, document)} → `{cited}:{range}`：**越界**（该文件只有 {lineCount} 行）");
                }
            }
        }

        // 扫描面本身也要断言：根定位错了、或正则与文档写法对不上，这条网会安静地"全绿"。
        Assert.True(scannedFiles > 0, "没有扫到任何 .md —— 仓库根定位错了，这条网等于没装");
        Assert.True(scannedReferences > 0, "扫到了 .md 但一处 file:line 都没匹配上 —— 正则与文档的写法对不上");

        var report = new StringBuilder();
        report.AppendLine(
            $"扫了 {scannedFiles} 份 .md、{scannedReferences} 处 file:line，其中 {problems.Count} 处对不上"
            + $"（另有 {ambiguous} 处裸文件名在仓库里不唯一，未计入）。");
        // 失败清单要能整份导出（S05 就是照着它修）：`$env:DOC_REFERENCE_REPORT_LIMIT = 500` 即可放宽。
        var limit = ReportLimit();
        foreach (var problem in problems.Take(limit))
            report.AppendLine("  " + problem);
        if (problems.Count > limit)
            report.AppendLine($"  …还有 {problems.Count - limit} 处（`dotnet test --filter FullyQualifiedName~DocReference` 看全量）");

        Assert.True(problems.Count == 0, report.ToString());
    }

    // 第二层（软）：`Ident`（`Path.cs:NN`）里的标识符要落在标称行 ±15 行内。
    //
    // 硬项答"引用的文件还在不在、行号有没有越界"，这一条答"指向的那一行**还是不是它**"——后者才是
    // "改代码把文档行号推偏"的唯一机械抓手：S02 复核抓出的那 7 处全是这一类（文件在、行号不越界，
    // 只是指向了别的东西），硬项一处都抓不到。
    //
    // **默认只产出报告、不判红**：同一段代码里搬几行就会破，直接判红会让每次重构都陪一大片文档改动。
    // 要看全量清单就 `$env:DOC_REFERENCE_SOFT = 1` 跑一次——它会把每一处对不上连"该出现的标识符"一起列出来。
    [Fact]
    public void NamedTypeAppearsNearTheCitedLine()
    {
        const int window = 15;
        var root = RepositoryRoot();
        var byName = FilesByName(root);
        // 三种形状各扫到多少处。分开报是这一层唯一的诊断力：数量掉到 0 说明那种写法不再被认，
        // 而不是"文档里没有这种写法"。
        var tightPairs = 0;      // `Ident`（`path:NN`）
        var prosePairs = 0;      // `Ident` 判 `path:NN`（中间夹几个字）
        var trailingPairs = 0;   // `path:NN` 的 `Ident`（引用在前）
        var drifted = new List<string>();

        foreach (var document in MarkdownFiles(root))
        {
            var lineNumber = 0;
            foreach (var line in File.ReadLines(document))
            {
                lineNumber++;
                var spans = CodeSpans(line);
                if (spans.Count < 2) continue;   // 至少一个标识符 + 一个引用

                foreach (var pair in PairLine(line))
                {
                    var identifier = pair.Identifier;
                    var lineRange = pair.LineRange;
                    var cited = pair.Path;
                    var ambiguousMatch = false;
                    var target = Resolve(root, document, cited)
                                 ?? ResolveBySuffix(byName, cited, out ambiguousMatch);
                    // 文件不存在 / 裸文件名不唯一：硬项已经报过，这一层不重复。
                    if (target is null) continue;

                    // 区间引用（`…cs:132-158`）按**整段**判：标识符落在区间里任何一处都算对。
                    // 只按首端 ±15 判会把"区间里靠后的那一行"判成对不上（S22 首跑实测 3 例）。
                    var lines = File.ReadAllLines(target);
                    var firstCitedLine = FirstLineOf(lineRange);
                    // 越界同样归硬项。
                    if (firstCitedLine > lines.Length) continue;

                    switch (pair.Kind)
                    {
                        case 1: tightPairs++; break;
                        case 2: prosePairs++; break;
                        default: trailingPairs++; break;
                    }

                    var from = Math.Max(1, firstCitedLine - window);
                    var to = Math.Min(lines.Length, LastLineOf(lineRange) + window);
                    // 限定名（`App.Resolve<T>`、`Foo.Bar`）按最后一段找：代码里往往是 using 之后写短名；
                    // 泛型（`IEnumerable<IFrameworkUpdate>`）再补内部片段，见 IdentifierCandidates。
                    var candidates = IdentifierCandidates(identifier);
                    var leaf = identifier[(identifier.LastIndexOf('.') + 1)..];
                    if (!string.Equals(leaf, identifier, StringComparison.Ordinal))
                        candidates.Add(leaf);

                    var found = false;
                    for (var i = from; i <= to && !found; i++)
                    {
                        foreach (var candidate in candidates)
                        {
                            if (!lines[i - 1].Contains(candidate, StringComparison.Ordinal)) continue;
                            found = true;
                            break;
                        }
                    }

                    if (!found)
                    {
                        drifted.Add(
                            $"{RepositoryRelative(root, document)}:{lineNumber} → `{identifier}`"
                            + $"（`{RepositoryRelative(root, target)}:{lineRange}`）±{window} 行内没有它");
                    }
                }
            }
        }

        var scanned = tightPairs + prosePairs + trailingPairs;
        var report = new StringBuilder();
        report.AppendLine(
            $"软项扫了 {scanned} 处 `标识符` + `file:line` 配对"
            + $"（紧跟 {tightPairs} / 夹散文 {prosePairs} / 引用在前 {trailingPairs}），"
            + $"其中 {drifted.Count} 处的标识符不在标称行 ±{window} 行内：");
        foreach (var item in drifted)
            report.AppendLine("  " + item);

        // 扫描面本身要断言：正则与文档写法对不上时，这条网会安静地"零命中且全绿"。
        Assert.True(scanned > 0, "一处配对都没扫到 —— 软项的正则与文档的写法对不上，这条网等于没装");
        // 三种形状各自都要有命中，否则等于其中一种被悄悄丢掉了。
        Assert.True(tightPairs > 0, "「标识符（`path:NN`）」这种形状一处都没扫到 —— 配对逻辑坏了");
        Assert.True(trailingPairs > 0, "「`path:NN` 的 标识符」这种形状一处都没扫到 —— 配对逻辑坏了");
        if (Environment.GetEnvironmentVariable("DOC_REFERENCE_SOFT") == "1")
            Assert.True(drifted.Count == 0, report.ToString());
    }

    // 配对逻辑自己的网：三种形状**真的**被认出来、三种不该配的**真的**没配上。
    //
    // 判据用合成文本而不是活树——活树里「夹散文」这种形状当前一处都没有（S22 实测），
    // 若拿活树当自检，"这种形状已经悄悄失效"永远看不出来。
    [Fact]
    public void ThePairingRecognizesEveryShapeAndRejectsTheWeakOnes()
    {
        // ① 紧跟：类型与它自己的文件。
        var tight = PairLine("`RotationManager`（`RotationManager.cs:16`）：包生命周期管理者。");
        Assert.Single(tight);
        Assert.Equal(1, tight[0].Kind);
        Assert.Equal("RotationManager.cs", tight[0].Path);

        // ② 夹定位连接词：「`MatchesHeld` 判 `…:642`」——S07 复核指出了这种写法以前不在覆盖面内。
        var prose = PairLine("`MatchesHeld` 判 `Modules/CombatRoutine/AGENTS.md:642` 那句话");
        Assert.Single(prose);
        Assert.Equal(2, prose[0].Kind);

        // ③ 引用在前：S07 复核的第二个反例。
        var trailing = PairLine("`CombatScheduler.cs:551` 的 `Submit` 是唯一入口");
        Assert.Single(trailing);
        Assert.Equal(3, trailing[0].Kind);

        // ④ 「X 读它（X.cs:64）」不算配对：那是"X 在那一行做了某事"，不是"X 就在那一行"。
        Assert.Empty(PairLine("只有 `BardReadabilityReviewTests` 读它（`BardReadabilityReviewTests.cs:64-68`）"));

        // ⑤ 引用后面换了主语（`）；` 不是领属或定位连接词）：不能把 `GL.Viewport` 配给上一句的引用。
        Assert.Empty(PairLine("（`Rendering/ImGuiRenderer.cs:114-120`）；`GL.Viewport` 与 `Render()` 一律用 `FramebufferSize`。"));

        // ⑥ 文本 id 长得像标识符，但它是拼出来的值：不参与配对。
        Assert.Empty(PairLine("前缀 `bard` + 键 `use_burst` → 标签键 `bard.use_burst`（`UiControls.cs:26`）"));
    }

    // 第三层（硬）：裸 `` `:NN` `` 绑到"**同一句**里点名的那唯一一个文件"，断言行号不越过文件末尾。
    //
    // 锚定规则**只认一种解释**：在同一句话里（`。；！？` 之间），这一处 `:NN` **前面**出现过的
    // 文件名（反引号里、带扩展名）去重后恰好一个，那个行号就属于它。两个及以上、或者一个都没有，
    // 整句跳过并计数——跳过数远比命中数高说明这份文档的写法变了，而不说明"没有对不上"。
    //
    // **为什么按句而不是按行**：AGENTS.md 的条目是一条长行、里面有好几个句子，句与句之间的主语会换。
    // 首版按整行取"唯一那个文件"，于是「…只有真 `RotationManager` + 真 ALC 才给得出。
    // Task 1.4 的三条（`AThrowingOnEnterFailsSelectionAndAttemptsOneExit` `:213`…）」把后面那句的行号
    // 全锚到了行首那个短文件上——20 处越界里 12 处是这一种（S22 实测）。
    [Fact]
    public void AnchoredBareLineReferencesStayWithinTheirFile()
    {
        var root = RepositoryRoot();
        var byName = FilesByName(root);
        var lineCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();
        var anchored = 0;
        var anchoredLines = 0;
        var skippedSeveralFiles = 0;
        var skippedNoFile = 0;
        var skippedUnresolved = 0;

        foreach (var document in MarkdownFiles(root))
        {
            var lineNumber = 0;
            foreach (var line in File.ReadLines(document))
            {
                lineNumber++;
                if (!line.Contains("`:", StringComparison.Ordinal)) continue;

                var spans = CodeSpans(line);
                if (spans.Count == 0) continue;

                var anchoredInLine = 0;
                foreach (var span in spans)
                {
                    if (!BareLineBodyPattern.IsMatch(span.Body)) continue;

                    // 同一句里、这一处 `:NN` **前面**的文件名。句子边界只看句末标点：
                    // 这一段是给"文件在前、行号在后"的写法用的，允许在反引号外面夹散文。
                    var sentenceStart = SentenceStart(line, span.Start);
                    var files = new List<string>();
                    foreach (var other in spans)
                    {
                        if (other.Start < sentenceStart || other.Start >= span.Start) continue;
                        if (TryParseReference(other.Body, out var cited, out _))
                        {
                            files.Add(cited);
                            continue;
                        }

                        if (PathBodyPattern.IsMatch(other.Body))
                            files.Add(other.Body);
                    }

                    var distinct = files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    if (distinct.Count == 0) { skippedNoFile++; continue; }
                    if (distinct.Count > 1) { skippedSeveralFiles++; continue; }

                    var target = Resolve(root, document, distinct[0]) ?? ResolveBySuffix(byName, distinct[0], out _);
                    if (target is null) { skippedUnresolved++; continue; }

                    anchored++;
                    anchoredInLine++;
                    if (!lineCounts.TryGetValue(target, out var lineCount))
                    {
                        lineCount = File.ReadLines(target).Count();
                        lineCounts[target] = lineCount;
                    }

                    var range = span.Body[1..];   // 去掉前导冒号
                    var lastCitedLine = LastLineOf(range);
                    if (lastCitedLine > lineCount)
                    {
                        problems.Add(
                            $"{RepositoryRelative(root, document)}:{lineNumber} → `{span.Body}`"
                            + $"（锚到 `{RepositoryRelative(root, target)}`，该文件只有 {lineCount} 行）");
                    }
                }

                if (anchoredInLine > 0) anchoredLines++;
            }
        }

        var report = new StringBuilder();
        report.AppendLine(
            $"裸行号锚定扫了 {anchored} 处 `:NN`（跨 {anchoredLines} 行），其中 {problems.Count} 处越界；"
            + $"跳过：同句多文件 {skippedSeveralFiles}、同句无文件 {skippedNoFile}、文件解析不出 {skippedUnresolved}。");
        var limit = ReportLimit();
        foreach (var problem in problems.Take(limit))
            report.AppendLine("  " + problem);
        if (problems.Count > limit)
            report.AppendLine($"  …还有 {problems.Count - limit} 处");

        Assert.True(anchored > 0, "一处裸 `:NN` 都没锚定上 —— 这份网的写法与文档对不上，等于没装");
        Assert.True(problems.Count == 0, report.ToString());
    }

    // 这一句话从哪里开始：从位置 `position` 往前找最近的句末标点。
    // 只看 `。；！？`（中文句读）；英文文档里的 `.` 不用——那里没有这套写法。
    private static int SentenceStart(string line, int position)
    {
        var start = 0;
        for (var i = position - 1; i >= 0; i--)
        {
            if (line[i] is '。' or '；' or '！' or '？')
            {
                start = i + 1;
                break;
            }
        }

        return start;
    }

    // ── 行内片段 ────────────────────────────────────────────────────

    // 一个行内 code span 在**这一行**里的位置与内容。位置用来量"标识符与引用隔了几个字"。
    private readonly record struct CodeSpan(string Body, int Start, int End);

    private static List<CodeSpan> CodeSpans(string line)
    {
        var spans = new List<CodeSpan>();
        foreach (Match match in CodeSpanPattern.Matches(line))
            spans.Add(new CodeSpan(match.Groups["body"].Value, match.Index, match.Index + match.Length));
        return spans;
    }

    private static bool TryParseReference(string body, out string path, out string lineRange)
    {
        var match = ReferenceBodyPattern.Match(body);
        if (!match.Success)
        {
            path = string.Empty;
            lineRange = string.Empty;
            return false;
        }

        path = match.Groups["path"].Value;
        lineRange = match.Groups["line"].Value;
        return true;
    }

    // 标识符：形态像标识符、且不是文件引用/纯文件路径/文本 id。
    private static bool IsIdentifier(string body) =>
        IdentifierBodyPattern.IsMatch(body)
        && !ReferenceBodyPattern.IsMatch(body)
        && !PathBodyPattern.IsMatch(body)
        && !BareLineBodyPattern.IsMatch(body)
        && !LocKeyPattern.IsMatch(body);

    // 一行里能配出来的（标识符, 引用）对，`Kind` 1 = 紧跟 / 2 = 夹定位连接词 / 3 = 引用在前。
    //
    // **抽成纯函数是为了让配对逻辑本身能被测**：三种形状在活树里的分布会变，拿"活树里恰好有几处"
    // 当自检是脆的——S22 首轮实测「夹散文」在活树上已经 0 处，光靠活树永远发现不了它已经坏了。
    private static List<(string Identifier, string Path, string LineRange, int Kind)> PairLine(string line)
    {
        var pairs = new List<(string, string, string, int)>();
        var spans = CodeSpans(line);
        var consumed = new bool[spans.Count];
        for (var index = 0; index < spans.Count; index++)
        {
            if (consumed[index] || !TryParseReference(spans[index].Body, out var cited, out var lineRange))
                continue;

            // 左边最近的一个片段：紧挨着（`（` 这类一个字符）或隔着定位类连接词。
            var identifierIndex = -1;
            var kind = 0;
            if (index > 0 && !consumed[index - 1] && IsIdentifier(spans[index - 1].Body))
            {
                var gap = spans[index].Start - spans[index - 1].End;
                var gapText = line[spans[index - 1].End..spans[index].Start];
                if (gap <= 1)
                {
                    identifierIndex = index - 1;
                    kind = 1;
                }
                else if (gap <= MaxProseGap && LeadingConnectorPattern.IsMatch(gapText))
                {
                    identifierIndex = index - 1;
                    kind = 2;
                }
            }

            // 左边没配上就看右边（"引用在前、标识符在后"）：`CombatScheduler.cs:551` 的 `Submit`。
            if (identifierIndex < 0 && index + 1 < spans.Count && !consumed[index + 1]
                && IsIdentifier(spans[index + 1].Body))
            {
                var gap = spans[index + 1].Start - spans[index].End;
                var gapText = line[spans[index].End..spans[index + 1].Start];
                if (gap <= MaxProseGap && TrailingConnectorPattern.IsMatch(gapText))
                {
                    identifierIndex = index + 1;
                    kind = 3;
                }
            }

            if (identifierIndex < 0) continue;   // 这一处引用没有可配的标识符：不归这一层管
            consumed[index] = true;
            consumed[identifierIndex] = true;
            pairs.Add((spans[identifierIndex].Body, cited, lineRange, kind));
        }

        return pairs;
    }

    // 在标称行附近找这个标识符时要试的几种写法。
    //
    // 泛型那一族（`` `IEnumerable<IFrameworkUpdate>` ``）在代码里几乎不会连着写全：往往只出现
    // `IFrameworkUpdate`。整串 `Contains` 会假红，而**只**拿内部片段去比又会宽得没边（`IEnumerable`
    // 在哪个用到集合的文件里都出现），所以只有整串带 `<` 时才补内部片段，且片段至少 8 个字符
    // （`int` 这种泛型实参不许当判据）。
    private static List<string> IdentifierCandidates(string identifier)
    {
        var candidates = new List<string> { identifier };
        if (!identifier.Contains('<')) return candidates;

        foreach (var segment in identifier.Split(['.', '<', '>', '[', ']', ',', '?', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment.Length < 8) continue;
            if (candidates.Contains(segment, StringComparer.Ordinal)) continue;
            candidates.Add(segment);
        }

        return candidates;
    }

    private static int ReportLimit() =>
        int.TryParse(Environment.GetEnvironmentVariable("DOC_REFERENCE_REPORT_LIMIT"), out var configured) && configured > 0
            ? configured
            : 60;

    // ── 扫描面 ──────────────────────────────────────────────────────

    private static string RepositoryRoot() => RepositoryRoots.Find();

    private static IEnumerable<string> MarkdownFiles(string root) =>
        AllFiles(root, "*.md");

    private static IEnumerable<string> AllFiles(string root, string pattern = "*")
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                var relative = RepositoryRelative(root, child) + "/";
                var excluded = false;
                foreach (var segment in relative.Split('/', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!ExcludedSegments.Contains(segment, StringComparer.OrdinalIgnoreCase)) continue;
                    excluded = true;
                    break;
                }

                if (excluded)
                    continue;

                foreach (var prefix in ExcludedPaths)
                {
                    if (!prefix.EndsWith('/')
                        || !relative.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    excluded = true;
                    break;
                }

                if (!excluded)
                    pending.Push(child);
            }

            foreach (var file in Directory.EnumerateFiles(directory, pattern))
            {
                var relative = RepositoryRelative(root, file);
                var excluded = false;
                foreach (var entry in ExcludedPaths)
                {
                    if (entry.EndsWith('/') || !string.Equals(relative, entry, StringComparison.OrdinalIgnoreCase))
                        continue;
                    excluded = true;
                    break;
                }

                if (!excluded)
                    yield return file;
            }
        }
    }

    // 引用的路径可能相对文档所在目录（AGENTS.md 里常见），也可能相对仓库根（docs/ 与 plans 里常见）。
    // 两种都试，命中哪个算哪个——**不做启发式猜测**，只认"这个文件真的存在"。
    private static string? Resolve(string root, string document, string cited)
    {
        var normalized = cited
            .Replace('\\', Path.DirectorySeparatorChar)
            .Replace('/', Path.DirectorySeparatorChar);
        foreach (var baseDirectory in new[] { Path.GetDirectoryName(document)!, root })
        {
            var candidate = Path.GetFullPath(Path.Combine(baseDirectory, normalized));
            if (File.Exists(candidate))
                return candidate;
        }

        // 若引用的计划已被归档至 docs/archive/plans/，回退匹配归档路径
        if (normalized.StartsWith($"docs{Path.DirectorySeparatorChar}plans{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
        {
            var fileName = Path.GetFileName(normalized);
            var archived = Path.Combine(root, "docs", "archive", "plans", fileName);
            if (File.Exists(archived))
                return archived;
        }

        return null;
    }

    // 目录文档里的写法是"相对被描述的那个目录"：`MemApiAction.cs:99`、`Hotkeys/Captured.cs:12`、
    // `Modules/CombatRoutine/RotationPanel.cs:134`。机器没有那个上下文，于是按**路径后缀**认：
    // 全仓里以这一段结尾的文件恰好一个时算命中。不唯一就不猜（`ambiguous` 计数报出来）。
    private static string? ResolveBySuffix(Dictionary<string, List<(string Relative, string Full)>> byName, string cited, out bool ambiguous)
    {
        ambiguous = false;
        var normalized = cited.Replace('\\', '/');
        var slash = normalized.LastIndexOf('/');
        var fileName = slash >= 0 ? normalized[(slash + 1)..] : normalized;
        if (!byName.TryGetValue(fileName, out var candidates)) return null;

        string? found = null;
        foreach (var candidate in candidates)
        {
            if (!candidate.Relative.EndsWith(normalized, StringComparison.OrdinalIgnoreCase)) continue;
            if (found is not null)
            {
                ambiguous = true;
                return null;
            }

            found = candidate.Full;
        }

        return found;
    }

    // 全仓文件名索引（与 `.md` 扫描同一套排除）。值里带仓库相对路径，供后缀匹配用。
    private static Dictionary<string, List<(string Relative, string Full)>> FilesByName(string root)
    {
        var index = new Dictionary<string, List<(string Relative, string Full)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in AllFiles(root))
        {
            var name = Path.GetFileName(path);
            if (!index.TryGetValue(name, out var list))
                index[name] = list = [];
            list.Add((RepositoryRelative(root, path), path));
        }

        return index;
    }

    // 区间取**末端**：`317-341` 引的是"到 341 为止"，检越界要按松的那个算。
    private static int LastLineOf(string range)
    {
        var dash = range.LastIndexOf('-');
        return int.Parse(dash >= 0 ? range[(dash + 1)..] : range, CultureInfo.InvariantCulture);
    }

    // 区间取**首端**：软项问的是"标识符该在哪"，文档写区间时指的是"从这一行开始那一族"。
    private static int FirstLineOf(string range)
    {
        var dash = range.IndexOf('-', StringComparison.Ordinal);
        return int.Parse(dash >= 0 ? range[..dash] : range, CultureInfo.InvariantCulture);
    }

    private static string RepositoryRelative(string root, string path) =>
        Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
}
