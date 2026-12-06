using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using HostBinding = AEAssist4.CombatRoutine.Contracts.Binding;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `--ai-run`：把 AI 诗人包装进生产装配跑满 120 秒，分六个阶段验收：
/// 正常循环、控制面板关爆发、控制面板关 DoT、禁用技能清单、热键"临时关爆发"到期自动恢复、
/// 倒计时归零开怪。
///
/// 与 `--combat-run` 的关系：同一条跑道、同一套 `CoreEntry.Initialize` + `SimulatorEnvironment.Apply` +
/// `MockFramework` 驱动，只有两处不同——选中的 rotation 是 `AEAssist.ACR.BardAI::ai.bard`，
/// 断言换成了"训练出来的循环 + 手动控制"该满足的不变量。
///
/// 控制走的是玩家真正会用的那几条路：mutation 派发（面板/热键开关）、`SetControl`（禁用清单）、
/// 命名命令（临时关爆发）。不直接改包内状态——那样测不到设置键、绑定名与命令名有没有接对。
///
/// 不开窗口、不碰 OpenGL：`Program.Main` 在构造 `SimulatorWindow` 之前就把它接走。
/// </summary>
public static class AiRunCheck
{
    private const string AiRotationKey = "AEAssist.ACR.BardAI::ai.bard";

    // 包内常量在这里只能写字面量：包在独立 ALC 里，Simulator 不引用它的程序集。
    // 键名/命令名对不上，下面每一条断言都会失败（这正是验收想抓的东西）。
    private const string SettingBan = "ban";
    private const string MutationBurstOn = "burst.on";
    private const string MutationBurstOff = "burst.off";
    private const string MutationDotOn = "dots.on";
    private const string MutationDotOff = "dots.off";
    private const string CommandSuppressBurst = "SuppressBurst";

    // 临时关爆发的默认时长（包的 lock_seconds 默认值）。
    private const long SuppressMs = 60_000;

    private const int PhaseSteps = 1_200;

    // 倒计时阶段：15 秒，与真机的开怪倒计时同一个量级。起手的倒计时锚点（预铺 DoT 在开怪前 1.5 秒、
    // FR 起手的药在 1 秒）只有这么长的倒计时才看得见——5 秒时锚点附近只剩几帧，看不出"倒计时里已经在打"。
    // 世界的 `Advance` 会推倒计时（`AdvanceCountdown`），所以"归零"是它自己走到的，不是这里赋值出来的。
    private const long CountdownMs = 15_000;
    private const int CountdownSteps = 150;
    // 起手会在倒计时里接管（`opener=stormbite`），归零后的第一发可能是下一个 GCD
    // （预铺 DoT 已经在倒计时里交掉了）；20 步（2 秒）不够等一个 GCD 周期，60 步（6 秒）才覆盖得到。
    private const int PullSteps = 60;

    // 归零之后再跑满 120 秒：`PullSteps` 只够断「归零后有一发」，证明不了起手交回策略之后
    // 循环还能自己走下去。这一段才是「当前权重在有起手的跑道上值多少」。
    private const int PostPullSteps = 1_200;

    // 起手 + 3G100 跑道的总威力下限。
    private const double MinPullPotency = 20_800;

    // "锚点之后"的分界：起手的第一步锚在 1.5 秒，取证 3 秒以内容下 100ms 步长与两次求值。
    private const long OpenerAnchorMs = 3_000;

    // 当前训练权重的验收下限。比训练器读数留了约 3% 余量：这里多了服务层的
    // 死亡/过场/占用门、时间轴与发布器，不该指望逐位相同。
    // 贴着读数写，任何一次无害的重排都会把它顶红；这条断言要拦的是"整类动作不出手"，不是个位数波动。
    //
    // 读数约 23 530 / 27 141 / GCD 50（2026-11-23 S1 状态落地换代后；带起手的跑道另有一套读数），
    // 它们只用来定余量，断言的是下界，不是这些数本身。
    private const double MinPotency = 20_000;
    private const long MinDamage = 22_300;
    private const int MinGcdCount = 46;
    private const double MinDotPotency = 1_500;

    // 受限场景的下限：一个场景一格，不是三处共用一个数。
    //
    // "关爆发""关 DoT""禁用两个能力技"是三件完全不同的事，共用一个数等于让最严的那一档
    // 决定其余两档：禁用 `3558`（九天连箭）与 `3562`（侧风诱导箭）本来就该比"关掉爆发窗口"
    // 掉得更多，共用下限会把"掉得合理"判成失败——这是阈值设计错误，不是策略退化。
    // 实测三档 20 710 / 21 900 / 20 610（2026-11-23 S1 状态落地换代后），中间那一档才是那个数合适的对象。
    //
    // 三档各自留约 3 % 余量，判据仍是"没有整类退化"：只要某一档掉到接近"整类不出手"，
    // 这三个数会先红；同一份跑道的 GCD 与 DoT 读数
    // 另行核对。
    private const double MinBurstOffPotency = 17_500;
    private const double MinDotOffPotency = 18_500;
    private const double MinBannedPotency = 16_200;

    private static readonly uint[] BurstActionIds = [101, 118, 25785, 107];
    private static readonly uint[] SongActionIds = [3559, 114, 116];
    private static readonly uint[] DotActionIds = [7406, 7407, 3560];
    private static readonly uint[] BannedActionIds = [3558, 3562];

    /// <summary>CLI 入口：<c>ai-run [--config=Debug|Release] [--acr-dir=&lt;path&gt;]</c>。</summary>
    public static int RunCommand(string[] args)
    {
        try
        {
            var acrDir = ResolveAcrDirectory(args);
            Run(acrDir);
            return 0;
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    /// <summary>解析 CLI 指定的 ACR 根目录；未指定时按 Output/&lt;Release|Debug&gt;/ACR 自动查找含 BardAI.dll 的目录。</summary>
    public static string ResolveAcrDirectory(string[] args)
    {
        string? explicitDir = null;
        string? config = null;
        foreach (var arg in args)
        {
            if (arg.StartsWith("--acr-dir=", StringComparison.OrdinalIgnoreCase))
            {
                explicitDir = arg["--acr-dir=".Length..].Trim();
            }
            else if (arg.StartsWith("--config=", StringComparison.OrdinalIgnoreCase))
            {
                config = arg["--config=".Length..].Trim();
            }
            else
            {
                throw new ArgumentException($"ai-run: unknown argument '{arg}'. Supported: --config=Debug|Release, --acr-dir=<path>.");
            }
        }

        if (!string.IsNullOrWhiteSpace(explicitDir))
        {
            return Path.IsPathRooted(explicitDir)
                ? Path.GetFullPath(explicitDir)
                : Path.GetFullPath(Path.Combine(RepositoryRoot.ArtifactParent, explicitDir));
        }

        if (!string.IsNullOrWhiteSpace(config))
        {
            return Path.Combine(RepositoryRoot.ArtifactParent, "Output", config, "ACR");
        }

        var release = Path.Combine(RepositoryRoot.ArtifactParent, "Output", "Release", "ACR");
        if (File.Exists(Path.Combine(release, "BardAI", "BardAI.dll")))
            return release;

        var debug = Path.Combine(RepositoryRoot.ArtifactParent, "Output", "Debug", "ACR");
        if (File.Exists(Path.Combine(debug, "BardAI", "BardAI.dll")))
            return debug;

        return release;
    }

    /// <summary>跑五个常规阶段 + 一个倒计时阶段并断言；失败抛 <see cref="InvalidOperationException"/>（进程非零退出）。</summary>
    public static void Run(string? acrRootDirectory = null)
    {
        var controller = new BardScenarioController();
        var host = new MockDalamudHost(controller.World);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        using var core = CoreEntry.Initialize(services, overrides =>
        {
            overrides.AddSingleton(controller.World);
            SimulatorEnvironment.Apply(overrides, controller.World);
            // 无头进程没有 ImGui context；生产热键输入源每帧要读 ImGui 输入状态。
            overrides.AddSingleton<ICombatHotkeyInput>(new HeadlessHotkeyInput());
        });

        var manager = App.Resolve<RotationManager>();
        var uiService = App.Resolve<IRotationUiService>();
        var dispatcher = App.Resolve<IBindingDispatcher>();
        // 先把世界铺成满级跑道，再加载/选中 AI：rotation 声明 MinLevel 100，选之前等级必须已经到位。
        // `Attach` 自己会 ReloadAll 并选中当前 rotation；顺序反了会让 AI 会话在 90 级的世界里先进一次。
        controller.SetupCombatRun();
        controller.Attach(manager, uiService, dispatcher, acrRootDirectory);
        Require(manager.SelectRotationByKey(AiRotationKey),
            $"AI rotation '{AiRotationKey}' 没有被加载。已加载的 rotation："
            + string.Join(", ", manager.Snapshot.LoadedRotations.Select(rotation => rotation.Key))
            + "。先把 `BardAI` 构建到 Output/<配置>/ACR/BardAI。");
        App.Resolve<ICombatRoutineService>().IsEnabled = true;
        // 面板是持久化的；`--bard-smoke` 的 SettingsHotkeyTimeline 会把 `dots.off` 落盘。
        // 无头验收从"爆发 + DoT 都开"起步，否则整场 DoT 威力 0 看起来像策略退化。
        controller.PinHeadlessToggles();
        // 会话可能在首帧被宿主重建（自动加载/恢复选择），所以每次写入都取当前会话，
        // 不在开头缓存一个引用：缓存到的是上一次的 Session，它已经 `_closed`，写入会静默返回 false。
        IRotationUiSession Session() => uiService.Current
                                        ?? throw new InvalidOperationException("--ai-run: 没有 UI 会话，设置改不了。");

        // ① 正常循环：基线。
        var free = RunPhase(controller, host, "free");
        Require(free.GcdCount >= MinGcdCount, $"GCD 发数 {free.GcdCount} < {MinGcdCount}。{free.Summary()}");
        Require(free.Potency >= MinPotency, $"总威力 {free.Potency:0} < {MinPotency}。{free.Summary()}");
        Require(free.Damage >= MinDamage, $"伤害 {free.Damage} < {MinDamage}。{free.Summary()}");
        Require(free.FirstGcdMs is >= 1 and <= 2_500, $"第一发 GCD 的时刻 {free.FirstGcdMs} 不在 1..2500ms（起手空转）。");
        RequireIntervals(free);
        Require(free.DotPotency >= MinDotPotency, $"DoT 威力 {free.DotPotency:0} < {MinDotPotency}（覆盖率不足）。");
        RequireUsed(free, BurstActionIds, "自由场景");
        RequireUsed(free, SongActionIds, "自由场景");

        // ② 面板关爆发：四个爆发开关一次都不该出现，DoT 与填充不受影响。
        Dispatch(dispatcher, BindingKind.Mutation, MutationBurstOff);
        var burstOff = RunPhase(controller, host, "burst-off");
        RequireUnused(burstOff, BurstActionIds, "关爆发");
        Require(burstOff.GcdCount >= MinGcdCount, $"关爆发后 GCD 发数 {burstOff.GcdCount} < {MinGcdCount}（关一个类别把循环关停了）。{burstOff.Summary()}");
        Require(burstOff.Potency >= MinBurstOffPotency, $"关爆发后总威力 {burstOff.Potency:0} < {MinBurstOffPotency}。{burstOff.Summary()}");
        Require(burstOff.DotPotency >= MinDotPotency, $"关爆发不该把 DoT 一起关掉：DoT 威力 {burstOff.DotPotency:0}。");

        // ③ 面板关 DoT：DoT 动作一次都不该出现，覆盖率归零，循环仍然满 GCD。
        Dispatch(dispatcher, BindingKind.Mutation, MutationBurstOn);
        Dispatch(dispatcher, BindingKind.Mutation, MutationDotOff);
        var dotOff = RunPhase(controller, host, "dot-off");
        RequireUnused(dotOff, DotActionIds, "关 DoT");
        Require(dotOff.DotPotency == 0, $"关 DoT 之后仍有 DoT 威力 {dotOff.DotPotency:0}。");
        Require(dotOff.GcdCount >= MinGcdCount, $"关 DoT 后 GCD 发数 {dotOff.GcdCount} < {MinGcdCount}。{dotOff.Summary()}");
        Require(dotOff.Potency >= MinDotOffPotency, $"关 DoT 后总威力 {dotOff.Potency:0} < {MinDotOffPotency}。{dotOff.Summary()}");

        // ④ 禁用清单：名单里的技能一次都不该出现（其余开关恢复，避免与前两阶段叠加）。
        Dispatch(dispatcher, BindingKind.Mutation, MutationDotOn);
        Require(Session().SetControl(SettingBan, SettingValue.FromOrderedUniqueList(["empyreal-arrow", "sidewinder"])),
            "写入禁用清单失败（控制键名或候选项与包声明对不上）。");
        var banned = RunPhase(controller, host, "banned");
        RequireUnused(banned, BannedActionIds, "禁用清单");
        Require(banned.GcdCount >= MinGcdCount, $"禁用技能后 GCD 发数 {banned.GcdCount} < {MinGcdCount}。{banned.Summary()}");
        Require(banned.Potency >= MinBannedPotency, $"禁用技能后总威力 {banned.Potency:0} < {MinBannedPotency}。{banned.Summary()}");

        // ⑤ 热键"临时关爆发"：前 60 秒不许出现爆发开关，到点必须自己恢复。
        Require(Session().SetControl(SettingBan, SettingValue.FromOrderedUniqueList([])), "清空禁用清单失败。");
        Dispatch(dispatcher, BindingKind.Command, CommandSuppressBurst);
        var timed = RunPhase(controller, host, "timed-burst");
        var early = timed.Submissions.Count(entry => entry.AtMs - timed.StartMs < SuppressMs);
        var lateBurst = timed.Submissions.Count(entry =>
            entry.AtMs - timed.StartMs >= SuppressMs && BurstActionIds.Contains(entry.ActionId));
        var earlyBurst = timed.Submissions.Count(entry =>
            entry.AtMs - timed.StartMs < SuppressMs && BurstActionIds.Contains(entry.ActionId));
        Require(earlyBurst == 0, $"临时关爆发的前 60 秒出现了 {earlyBurst} 次爆发开关（共 {early} 发提交）。");
        Require(lateBurst > 0, "临时关爆发到点之后没有恢复（没有出现任何爆发开关）。");
        Require(timed.GcdCount >= MinGcdCount, $"临时关爆发期间 GCD 发数 {timed.GcdCount} < {MinGcdCount}。{timed.Summary()}");

        // ⑥ 倒计时开怪：真机上唯一能自己开打的那条路。倒计时里宿主的 resolver 链只跑 Always 守卫/触发
        // 且只接受"请求 plan"（`planRequestsOnly`），所以倒计时里的动作只能来自起手 plan——这正是
        // "15 秒倒计时就把起手开出去"要验的东西：归零后一发都没有的故障会在这里暴露。
        var pull = RunCountdownPhase(controller, host);
        // 锚点之前（倒计时还剩 >3 秒）一发都不许出：那是"提前把 Boss 拉起来"，不是起手。
        Require(pull.EarlyCountdown == 0, $"倒计时锚点之前提交了 {pull.EarlyCountdown} 发（开怪前不该出手）。");
        // 15 秒倒计时的效果：起手必须在倒计时里就已经动起来（预铺 DoT 落在开怪前 1.5 秒）。
        Require(pull.OpenerActionId != 0,
            $"{CountdownMs}ms 倒计时里起手没有开始（包内触发规则没能在这段倒计时里请求到 plan）。");
        // 起手在倒计时里交的第一发应该是预铺的 DoT（狂风蚀箭）：它是"倒计时开"最直接的可观证据。
        Require(pull.OpenerIsGcd, $"倒计时里起手的第一发不是 GCD：action={pull.OpenerActionId}。");
        // 归零之后必须还有提交（起手继续往下走）。不再要求那一发是 GCD：预铺 DoT 已经在倒计时里交掉了，
        // 归零时轮到的是歌/爆发开关这些 oGCD。
        Require(pull.PullActionId != 0, "倒计时归零之后没有交出任何动作（倒计时结束不工作）。");
        // 这一段跑满 120 秒：只断"归零后有一发"证明不了起手交回策略
        // 之后循环还能自己走下去，也量不出当前权重在实战跑道上值多少。
        Require(pull.PostPullGcd >= MinGcdCount, $"起手之后的 GCD 发数 {pull.PostPullGcd} < {MinGcdCount}（{pull.Summary()}）。");
        Require(pull.Potency >= MinPullPotency, $"起手 + 3G100 的总威力 {pull.Potency:0} < {MinPullPotency}（{pull.Summary()}）。");
        Require(pull.DotPotency >= MinDotPotency, $"起手跑道的 DoT 威力 {pull.DotPotency:0} < {MinDotPotency}（{pull.Summary()}）。");

        Console.WriteLine($"ai-run free:      {free.Summary()}");
        Console.WriteLine($"ai-run burst-off: {burstOff.Summary()}");
        Console.WriteLine($"ai-run dot-off:   {dotOff.Summary()}");
        Console.WriteLine($"ai-run banned:    {banned.Summary()}");
        Console.WriteLine($"ai-run timed:     {timed.Summary()} restored={lateBurst}");
        Console.WriteLine($"ai-run pull:      countdown={CountdownMs}ms early={pull.EarlyCountdown} opener={ActionNames.Of(pull.OpenerActionId)} "
                          + $"action={ActionNames.Of(pull.PullActionId)} gcd={pull.PullIsGcd}");
        Console.WriteLine($"ai-run ok: potency={free.Potency:0} damage={free.Damage} gcd={free.GcdCount} "
                          + $"first={free.FirstGcdMs} dot={free.DotPotency:0} party={free.PartyDamage:0} | burst-off={burstOff.Potency:0} "
                          + $"dot-off={dotOff.Potency:0} banned={banned.Potency:0} timed={timed.Potency:0}");
        Console.WriteLine("ai-run lead-time: not connected (no per-frame GCD candidate trace in the production "
                          + "pipeline without a Contracts/SchedulerDiagnostics change; measured via eval only).");
        Console.WriteLine("actions: " + string.Join(" ",
            free.UsedActions.OrderByDescending(pair => pair.Value)
                .Select(pair => $"{ActionNames.Of(pair.Key)}={pair.Value}")));
    }

    // 一个阶段：铺一条从零开始的跑道 → 推 120 秒 → 收账。
    // 世界时钟不随 `Reset` 归零（它只保留动作序号），所以阶段之间的时间连续，
    // 定时抑制的"到点恢复"可以直接用相对时刻断言。
    private static PhaseResult RunPhase(BardScenarioController controller, MockDalamudHost host, string name)
    {
        controller.SetupCombatRun();
        var world = controller.World;
        var startMs = world.MonotonicTimeMs;
        var seen = world.ActionRequests;
        var gcdTimes = new List<long>(64);
        var submissions = new List<Submission>(128);
        for (var step = 0; step < PhaseSteps; step++)
        {
            world.Advance(CombatRunCheck.StepMs);
            for (var evaluation = 0; evaluation < CombatRunCheck.EvaluationsPerStep; evaluation++)
            {
                host.MockFramework.TriggerFrame();
                var requests = world.ActionRequests;
                if (requests == seen)
                    continue;
                seen = requests;
                var actionId = world.LastSuccessfulActionId;
                var atMs = world.MonotonicTimeMs;
                submissions.Add(new Submission(atMs, actionId));
                if (world.IsDeclared(actionId, out var kind) && kind == SimulatedActionKind.Gcd)
                    gcdTimes.Add(atMs);
            }
        }

        var statuses = world.PotencyByStatus;
        var dotPotency = statuses.GetValueOrDefault(1200u) + statuses.GetValueOrDefault(1201u);
        var used = new Dictionary<uint, int>();
        foreach (var submission in submissions)
            used[submission.ActionId] = used.GetValueOrDefault(submission.ActionId) + 1;
        return new PhaseResult(name, startMs, world.TotalPotency, world.TotalDamageDealt, world.PartyDamage,
            dotPotency, gcdTimes, submissions, used);
    }

    // 倒计时阶段：铺跑道 → 把战斗事实改成"倒计时中、还没进战斗" → 归零 → 断有一发 GCD。
    //
    // 两个读数分开断：`DuringCountdown` 证明战斗外确实什么都不交（resolver 被宿主的战斗相关性
    // gate 挡着，这是宿主的设计而不是缺陷），`PullActionId` 证明归零之后 opener 把那一发交了出去。
    // 只断后者的话，一个"倒计时期间就在乱打"的实现也能绿。
    private static CountdownResult RunCountdownPhase(BardScenarioController controller, MockDalamudHost host)
    {
        controller.SetupCombatRun();
        var world = controller.World;
        world.SetEncounter(SimulatedCombatWorld.DefaultEncounter with { InCombat = false, CountdownRemainingMs = CountdownMs });
        var seen = world.ActionRequests;
        var earlyCountdown = 0;
        var openerActionId = 0u;
        for (var step = 0; step < CountdownSteps; step++)
        {
            world.Advance(CombatRunCheck.StepMs);
            var remaining = CountdownMs - ((step + 1L) * CombatRunCheck.StepMs);
            for (var evaluation = 0; evaluation < CombatRunCheck.EvaluationsPerStep; evaluation++)
            {
                host.MockFramework.TriggerFrame();
                if (world.ActionRequests == seen)
                    continue;
                seen = world.ActionRequests;
                if (openerActionId == 0)
                    openerActionId = world.LastSuccessfulActionId;
                // 锚点之前出手 = 提前开怪；锚点之后才是"起手按自己的倒计时偏移落位"。
                if (remaining > OpenerAnchorMs)
                    earlyCountdown++;
            }
        }

        // 倒计时归零。世界已经把它推到 0，这里只把输入钉成"刚归零、还没进战斗"，
        // 与真机"倒计时归零 → 第一发落地 → 服务器把 InCombat 翻成 true"之间那几帧同形。
        world.SetEncounter(SimulatedCombatWorld.DefaultEncounter with { InCombat = false, CountdownRemainingMs = 0 });
        var pullActionId = 0u;
        var pullIsGcd = false;
        for (var step = 0; step < PullSteps && pullActionId == 0; step++)
        {
            world.Advance(CombatRunCheck.StepMs);
            for (var evaluation = 0; evaluation < CombatRunCheck.EvaluationsPerStep; evaluation++)
            {
                host.MockFramework.TriggerFrame();
                if (world.ActionRequests == seen)
                    continue;
                seen = world.ActionRequests;
                pullActionId = world.LastSuccessfulActionId;
                pullIsGcd = world.IsDeclared(pullActionId, out var kind) && kind == SimulatedActionKind.Gcd;
                break;
            }
        }

        // 归零之后继续跑满 120 秒：起手 plan 交回策略之后的那一段，才是"当前权重在实战跑道上值多少"。
        var postPullGcd = 0;
        for (var step = 0; step < PostPullSteps; step++)
        {
            world.Advance(CombatRunCheck.StepMs);
            for (var evaluation = 0; evaluation < CombatRunCheck.EvaluationsPerStep; evaluation++)
            {
                host.MockFramework.TriggerFrame();
                if (world.ActionRequests == seen)
                    continue;
                seen = world.ActionRequests;
                if (world.IsDeclared(world.LastSuccessfulActionId, out var kind) && kind == SimulatedActionKind.Gcd)
                    postPullGcd++;
            }
        }

        var statuses = world.PotencyByStatus;
        var dotPotency = statuses.GetValueOrDefault(1200u) + statuses.GetValueOrDefault(1201u);
        var openerEndIsGcd = openerActionId != 0
                             && world.IsDeclared(openerActionId, out var openerKindEnd)
                             && openerKindEnd == SimulatedActionKind.Gcd;
        return new CountdownResult(earlyCountdown, openerActionId, openerEndIsGcd, pullActionId, pullIsGcd,
            world.TotalPotency, world.TotalDamageDealt, dotPotency, postPullGcd);
    }

    private static void Dispatch(IBindingDispatcher dispatcher, BindingKind kind, string name)
    {
        var result = dispatcher.Dispatch(new HostBinding(kind, name));
        Require(result.Accepted, $"派发 {kind} '{name}' 被拒绝（绑定名/命令名与包声明对不上，或当前没有活动会话）。");
    }

    private static void RequireUsed(PhaseResult phase, uint[] actionIds, string label)
    {
        foreach (var actionId in actionIds)
            Require(phase.UsedActions.GetValueOrDefault(actionId) >= 1, $"{label}：动作 {actionId} 一次都没用。{phase.Summary()}");
    }

    private static void RequireUnused(PhaseResult phase, uint[] actionIds, string label)
    {
        foreach (var actionId in actionIds)
        {
            var used = phase.UsedActions.GetValueOrDefault(actionId);
            Require(used == 0, $"{label}：动作 {actionId} 用了 {used} 次（应当为 0）。{phase.Summary()}");
        }
    }

    private static void RequireIntervals(PhaseResult phase)
    {
        for (var index = 1; index < phase.GcdTimes.Count; index++)
        {
            var interval = phase.GcdTimes[index] - phase.GcdTimes[index - 1];
            Require(interval is >= 2_100 and <= 2_700,
                $"相邻 GCD 间隔 {interval}ms 不在 2100..2700ms（漏拍或复唱没转好）。{phase.Summary()}");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException($"--ai-run: {message}");
    }

    /// <summary>一个阶段的读数。</summary>
    private sealed record PhaseResult(
        // 阶段名（报告用）。
        string Name,
        // 阶段开始时的世界时刻（定时抑制按相对时间断言）。
        long StartMs,
        // 总威力。
        double Potency,
        // 实际伤害。
        long Damage,
        // 队友伤害（团辅口径：固定三倍于自己的基准 DPS × 玩家团辅 × 爆发窗口）。
        double PartyDamage,
        // 两条 DoT 的威力。
        double DotPotency,
        // GCD 成功提交的时刻。
        List<long> GcdTimes,
        // 全部成功提交（时刻 + 动作 id）。
        List<Submission> Submissions,
        // 每个动作 id 的提交次数。
        Dictionary<uint, int> UsedActions)
    {
        /// <summary>GCD 发数。</summary>
        public int GcdCount => GcdTimes.Count;

        /// <summary>第一发 GCD 的相对时刻。</summary>
        public long FirstGcdMs => GcdTimes.Count > 0 ? GcdTimes[0] - StartMs : -1;

        /// <summary>一行摘要。</summary>
        public string Summary() =>
            $"{Name}: potency={Potency:0} damage={Damage} party={PartyDamage:0} gcd={GcdCount} dot={DotPotency:0}";
    }

    /// <summary>一次成功提交。</summary>
    private readonly record struct Submission(long AtMs, uint ActionId);

    /// <summary>倒计时阶段的读数。</summary>
    private readonly record struct CountdownResult(
        // 倒计时锚点之前（还剩 >3 秒）成功提交的次数（应当为 0）。
        int EarlyCountdown,
        // 倒计时里交出的第一发（= 起手的第一发；0 = 倒计时里一发都没有）。
        uint OpenerActionId,
        // 倒计时里的第一发是不是 GCD（起手的第一步应该是预铺 DoT）。
        bool OpenerIsGcd,
        // 归零之后第一发成功提交的动作 id（0 = 一发都没有）。
        uint PullActionId,
        // 那一发是不是 GCD。
        bool PullIsGcd,
        // 归零之后再跑满 120 秒的读数：总威力 / 实际伤害 / 两条 DoT 的威力 / GCD 发数。
        double Potency,
        long Damage,
        double DotPotency,
        int PostPullGcd)
    {
        /// <summary>一行摘要（起手跑道）。</summary>
        public string Summary() =>
            $"potency={Potency:0} damage={Damage} dot={DotPotency:0} gcdAfterPull={PostPullGcd}";
    };

    // 无头环境没有键盘、也没有 ImGui context；替身报"什么都没按"，与窗口路径跑 120 秒时一致。
    private sealed class HeadlessHotkeyInput : ICombatHotkeyInput
    {
        private static readonly HashSet<int> EmptyKeys = [];

        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(IsFocused: true, IsTyping: false, IsPaused: isPaused, InCombat: inCombat,
                PressedKeys: EmptyKeys, Control: false, Shift: false, Alt: false);
    }
}

/// <summary>动作 id 的短名。`--ai-run` 打印用；包的动作表在独立 ALC 里，这里只做 id → 名字的本地映射。
/// `file` 作用域：它只服务本文件的报告，不构成模拟器的公开面。</summary>
file static class ActionNames
{
    /// <summary>能认出来的动作名；认不出就打成 id。</summary>
    public static string Of(uint actionId) => actionId switch
    {
        16495 => "burst-shot",
        7409 => "refulgent-arrow",
        7406 => "caustic-bite",
        7407 => "stormbite",
        3560 => "iron-jaws",
        16496 => "apex-arrow",
        25784 => "blast-arrow",
        36976 => "resonant-arrow",
        36977 => "radiant-encore",
        25783 => "ladonsbite",
        16494 => "shadowbite",
        101 => "raging-strikes",
        118 => "battle-voice",
        25785 => "radiant-finale",
        107 => "barrage",
        3558 => "empyreal-arrow",
        36975 => "heartbreak-shot",
        117 => "rain-of-death",
        3562 => "sidewinder",
        7404 => "pitch-perfect",
        3559 => "wanderers-minuet",
        114 => "mages-ballad",
        116 => "armys-paeon",
        7405 => "troubadour",
        7408 => "natures-minne",
        3561 => "wardens-paean",
        7541 => "second-wind",
        7548 => "arms-length",
        _ => actionId.ToString(),
    };
}
