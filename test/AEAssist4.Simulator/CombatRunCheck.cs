using AEAssist4;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Framework.Log;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;

namespace AEAssist4.Simulator;

// `--combat-run`：跑满 120 秒模拟时间的生产诗人循环，然后断一组不变量。
//
// 与 `--bard-smoke` / `--combat-smoke` 的关系是互补，不是替代：那两条一条只验"十一个场景的 setup 不崩、
// 每帧链是通的"，另一条验"ACR 面板画得出来"。它们都摸不到"时间真的走了 120 秒之后循环还对不对"——
// 每场景只推一格（`Select` 里的 `Advance(DefaultAdvanceMs)`），跑不出几十个 GCD 周期的序列。
//
// 它不碰 ImGui：断言全在世界的读数上（提交账、量谱、失败原因），"画得出来"那一半归另两条。
//
// 它不模拟鼠标：没有人点的时候 ImGui 的 Selectable 恒返回 false，所以这条命令跑的是一个已经在跑的
// 循环（rotation 由 `BardScenarioController.Attach` 选中），不是"点开某个面板"。
//
// 断言与窗口解耦：推演被拆成 `Seed()`（铺跑道）与 `ObserveAndAdvance()`（推一步并观察），
// `Verify()` 在跑满时由后者自动调用。窗口路径（`SimulatorWindow` 每帧调 `Advance`）只是它的一个调用方，
// 无头调用方（xUnit 里的 `SimulatorBardScenarioTests`）是另一个——两边共用同一个 `Verify`，
// 所以无 GPU / 无显示的环境里这几条门禁照样成立，而"120 秒连续推演"也只有一个说法。
//
// "一步"的定义也在这里（`EvaluationsPerStep`）：一步 = 世界演化一次 + 生产管线在这同一份世界上被推
// 几次，只有 `ObserveAndAdvance` 说。窗口在 `--combat-run` 模式下不再自己推（`SimulatorWindow.OnUpdateFrame`
// 里那条是按模式收着的），无头调用方也不在自己那一圈里补一次——两边都只调它。计数基线是这个形状的函数：
// 每步少推一次，同一段推演就少一发 GCD（47 / 75），也就是门禁会为一件与回归无关的事变红。
//
// 形状与 `CombatSmokeCheck` 一致：每帧被调一次，返回 true 表示收工。
public sealed class CombatRunCheck
{
    // 世界与场景控制器。显式构造而不是主构造函数：这个类多了一个可选的轨迹落点，
    // 而"字段初始化器先于构造体"的顺序会让"哪个构造在什么时候跑"变成一件要读语言规则才知道的事。
    private readonly SimulatedCombatWorld _world;
    private readonly BardScenarioController _scenarios;
    // 推演长度：120 秒模拟时间。世界的虚拟钟与渲染帧数解耦，所以这里与"跑了多少帧"无关，
    // 实机耗时以秒计（1200 步 × 每步一次世界演化）。
    public const long RunLengthMs = 120_000;

    // 步长 100ms：GCD 是 2500ms、插槽窗口在亚秒级。步长不取更大——粗过插槽窗口的粒度会让
    // weaving 判定失真（循环看到的是"这一格 GCD 好了没"，格子太粗就分不出前半插与后半插）；
    // 也不取更小——那是在为一个不存在的精度付十倍的机时。与 `BardScenarioController.DefaultAdvanceMs`
    // 取同一个数，好让面板上的单步推进与这条长推演的格子对齐。
    //
    // 公开：无头调用方要与窗口路径踩同一个格子，步长就不该有第二份定义（测试里写死 100 的话，
    // 改这里不会有人发现）。
    public const long StepMs = 100;

    // 灵魂之声阈值：它证明"量谱真的被动作推起来了"，不是在评判 AI 该攒到多高。
    //
    // 阈值 30 的理由（见 `docs/combat-routine-simulator-fixtures.md`「阈值修订记录」）：
    // 60 对应的是"奖励模型不认识档位威力"的缺陷行为：
    // 那样绝峰箭按基础档 140 定价（满资源实际值 700，被低估 5 倍），于是"打绝峰箭"永远排在别的 GCD 之后，量谱一路攒到 75。
    // 补上档位之后同一场跑道的峰值降到 40——不是量谱没被推起来，而是它被及时花掉了。
    // 抬到 60 会要求 AI 继续攒着不用，等于把缺陷锁进门槛。
    private const byte SoulVoiceThreshold = 30;

    // 读"本场用过哪些动作"的缓冲。它只需装得下技能表的容量（世界那 128 条），不是实体表的容量。
    private const int UsedActionCapacity = 128;

    // 一步里生产管线求值几次。这个数字只有这一处定义：窗口路径（`SimulatorWindow.OnRenderFrame`
    // 每帧只调 `Advance`）与无头调用方都只走 `ObserveAndAdvance`，谁都不许在外面再推一次——
    // 外面多推一次，"一步"就又有了第二个定义，而那个定义由窗口循环的 update:render 比值决定，
    // 没有任何代码拥有它（这正是本类接管它的原因）。
    //
    // 为什么是两次：计数基线依赖的性质是"每个虚拟时刻两次求值、两次之间世界不演化"。模拟器窗口
    // 原来也是这个形状（`OnUpdateFrame` 在世界演化之前推一次、`OnRenderFrame` 在演化之后推一次，
    // 于是每个虚拟时刻各推两次），搬进来之后两次都跟在演化之后连着推——读数逐字相同。
    //
    // 它与基线的关系是单向的：每步少于两次会改基线（一次时同一段推演读 GCD 47 发 / 合计 75 发），
    // 两次及以上饱和（三次的读数与两次逐字相同）——所以"步形状没被改"这件事计数基线证明不了，
    // 它由 `MockFramework.FrameCount` 上的一条等式断言盯着（无头调用方里 1200 步 × 本常量那条）。
    //
    // 公开：无头调用方要按它算"这么多步应该推多少次"（与 `StepMs` 同理，形状不该有第二份定义）。
    public const int EvaluationsPerStep = 2;

    // ── 无缝隙复核的容量与阈值 ─────────────────────────────────────────
    //
    // 逐发轨迹的容量。120 秒里一个 GCD 最多 48 发（2500ms 一格），oGCD 每次 GCD 周期至多两插，
    // 所以一发不漏也就 150 发上下；给一倍余量。不设"满了就丢新的"这种兜底：丢了哪一发，
    // 下面的"相邻两发 GCD 的间隔"就当场多出一条缝，而那条缝会被当成产品问题报出来——
    // 所以满了直接抛，让人来改容量，而不是让轨迹悄悄少一截。
    private const int TraceCapacity = 2048;

    // 相邻两发 GCD 的间隔上限：一格 GCD 时长 + 一步 + 100ms 余量。
    //
    // 为什么上限是"GCD 时长 + 一步"而不是"GCD 时长"：这个环境的采样粒度就是一步 100ms，
    // 而 GCD lane 的门是"剩余 ≤ `ActionQueueWindowMs`(500)"才开——两次求值落在同一个虚拟时刻，
    // 所以提交时刻被量化到步边界上，间隔天然可以是 2500、2600 或 2700。"有没有缝"判的不是这个
    // 抖动（它由步长决定，不是循环的成绩），而是"有没有整整一格 GCD 白白过去"——那一档在
    // 2700ms 这条线下当场露出来（它至少是 2900ms）。
    //
    // 与上面基线的关系：这条断言比计数基线强。四个计数只回答"一共打了几发"，一发不发、
    // 隔一格发一发，只要总数凑得上它照样绿；而这条逐对回答"每一次都接上了没有"。
    private const long MaxGcdGapMs = (long)SimulatedActionTiming.GcdRecastMs + StepMs + 100;

    // 有 Repertoire 加速时最短的 GCD：2500ms × (1 − 4×4%) = 2100ms。`--combat-run` 的跑道会唱歌，
    // 诗心最多 4 层，所以间隔下界不能再钉 2500；没有这一条时，合法的 2100ms 会被误判成"复唱没转好"。
    // 从基准推出来，不要写 2100：基准改了（`--skill-speed` 或换版本）而这里没跟着改，断言就会在
    // "明明合法"的间隔上红——那类红看起来像"循环坏了"。
    private const float MaxGaugeSpeedup = 0.84f;
    private const long MinGcdRecastMs = (long)(SimulatedActionTiming.GcdRecastMs * MaxGaugeSpeedup);

    // 第一发 GCD 最晚可以什么时候来。跑道把 GCD 复唱组铺成"刚打出去"（剩余满格 2500ms），
    // 而 GCD lane 的门是"剩余 ≤ `ActionQueueWindowMs`(500)"才开——所以按构造它最早就是
    // 2500ms 那一格，实测也正是 2500（起手那一格不是空转：无歌恢复的 oGCD 在 100ms 就出手了）。
    // 因此这一条钉的不是"能不能更早"（更早在构造上不可能），而是"没能更晚"：它一旦变大，
    // 就是起手多等了一拍——而那正好是下面那道间隔断言看不见的一种缝（它发生在第一格之前）。
    // 同样从基准推：这一格的时长就是 GCD 基准。
    private const long MaxFirstGcdMs = (long)SimulatedActionTiming.GcdRecastMs;

    // 伶牙俐齿的动作 id：从职业包的 key 表取，不在这里再抄一遍数字（抄一遍就有两份真相）。
    private static uint IronJawsActionId => RequireBardActionId("iron-jaws");

    private static uint CausticBiteActionId => RequireBardActionId("caustic-bite");

    private static uint StormbiteActionId => RequireBardActionId("stormbite");

    // DoT 威力下界：满覆盖约 1800（120 秒 / 3 秒 × 45），实测 1740；掉档一次就掉 20–25。
    private const double DotPotencyFloor = 1_650d;

    // 辉煌箭的动作 id 与它的基础威力（100 级口径）。用来把"威力合计"折回段数：
    // 一发 280、被纷乱箭加成的一发是 3×280，所以 威力/280 减去发数就是"白赚的段数"。
    private static uint RefulgentActionId => RequireBardActionId("refulgent-arrow");
    private const float RefulgentPotency = 280f;

    // 诗人职业包必须有：`--combat-run` 的读数全部由职业包的动作表与 key 表定义，
    // 缺包时明确报出该构建哪一半，而不是静默跑一套空表。
    private static IJobWorld BardWorld() => JobPackRegistry.For(JobId.Bard)?.World
        ?? throw new InvalidOperationException(
            "模拟器场景必须装有诗人职业包：Output/<配置>/ACR/BardAI/BardAI.jobpack.dll 没有注册成功（先构建 ACR 半边，再跑模拟器）。");

    private static uint RequireBardActionId(string key)
    {
        if (!BardWorld().TryGetActionId(key, out var actionId))
            throw new InvalidOperationException($"诗人职业包的 key 表里查不到 '{key}'——动作表与 catalog 对不上。");
        return actionId.GetValueOrDefault(0u);
    }

    // 逐发轨迹：本场里每一次成功提交（按时间序）。存的是值类型，不装箱。
    private readonly List<TraceEntry> _trace = new(TraceCapacity);
    // 轨迹里 GCD 那一半的时间戳，用来算"相邻两发之间隔了多久"。oGCD 不进这里——插槽的节奏与
    // GCD 的节奏是两件事，混在一起算出来的间隔没有意义。
    private readonly List<long> _gcdSubmissionsMs = new(64);

    // 上一步收工（更准确地说：上一次求值收工）时世界的成功提交计数。两次一差就是"这一次发了几发"。
    private int _seenActionRequests;

    // 这一场里相邻两发 GCD 的最小间隔、以及"整整一格 GCD 白白过去"的次数（0 才是"没有缝"）。
    private long _minGcdIntervalMs = long.MaxValue;
    private int _gcdGaps;

    private bool _seeded;
    private long _elapsedMs;
    // 起跑那一刻"世界时钟 − 本推演步累加"的差，由 `Seed()` 定下，之后每一步都必须逐字相等
    // （`Verify` 里那道等式）。它是"世界有没有在推演之外自己走时间"的判据。
    private long _clockOffsetMs;
    // 上一步收工时 `_framework.FrameCount` 是多少。`ObserveAndAdvance` 入口拿它比对，
    // 于是"两步之间有没有人在外面又推了一帧"是每条路径都过的一道闸（见那里的注释）。
    private int _framesAtPreviousStep;
    private byte _peakSoulVoice;
    private int _peakRepertoire;
    private BardSong _firstSong = BardSong.None;
    private BardSong _secondSong = BardSong.None;
    private int _songSwitches;
    private BardSong _lastSong = BardSong.None;

    // 帧来源。构造时就持有，而不是每步收一个形参：推演的两个入口（窗口的 `Advance`、无头的
    // `ObserveAndAdvance`）必须推同一个宿主，不然"同一场推演"又有两个说法。
    private readonly MockFramework _framework;

    // 这一场的时间轴（null/木桩 = 全程可打）。它只交给世界，判据仍在世界里——
    // 这里的"被迫空转"读数只是把它读回来。
    private readonly FightSchedule _schedule;
    // 推演多长。默认仍是 120 秒的木桩基线；给了时间轴时由 `FightSchedules.DurationFor` 定。
    private readonly long _runLengthMs;
    // 跑满之后要不要验那组 120 秒木桩的不变量。带时间轴的场次不验：那组断言（GCD 50 发、
    // 相邻间隔 ≤2500ms、零漏拍）全是木桩口径，在"Boss 上天 10 秒"的场次上必然红，而红的原因是
    // 断言写错了对象，不是推演坏了。带时间轴的场次改用 `DescribeScheduleRun` 出账单。
    private readonly bool _verify;

    // 零"未声明"失败：被拒的提交里出现过的原因逐条记下来（去重，最多留几条给失败消息用）。
    private readonly List<string> _rejections = [];
    private int _notDeclaredRejections;
    private uint _lastSeenFailureActionId;

    /// <summary>
    /// 跑完之后的实测值摘要（歌切换几次、两条 lane 各提交了几个、灵魂之声峰值多少）。
    /// 成功路径也打一行日志：失败消息里的实测值只有失败时才看得到，而"当前世界的读数是多少"
    /// 在成功时同样是回归基线要的信息。
    /// </summary>
    public string Summary { get; private set; } = "not run";

    /// <summary>
    /// 可选的逐发轨迹落点（`--combat-run` 由窗口把它指到输出目录，无头调用方不传）。
    /// </summary>
    public string? TracePath { get; }

    /// <summary>
    /// 构造。轨迹落点是可选的：它的判据（下面那些不变量）不许依赖磁盘，
    /// 所以落盘失败只记一条日志、不影响任何断言——诊断产物写不出来不该让 120 秒的推演白跑。
    /// </summary>
    public CombatRunCheck(SimulatedCombatWorld world, BardScenarioController scenarios, MockFramework framework,
        string? tracePath = null, FightSchedule? schedule = null, long runLengthMs = RunLengthMs, bool verify = true)
    {
        _world = world;
        _scenarios = scenarios;
        _framework = framework;
        TracePath = tracePath;
        _schedule = schedule ?? FightSchedule.Free;
        _runLengthMs = runLengthMs;
        _verify = verify;
    }

    /// <summary>
    /// 铺设：给世界铺跑道、打开循环、验前置。只做一次，重复调用是无副作用的 no-op。
    ///
    /// 单独暴露出来是为了让"不需要窗口"的调用方（xUnit）自己驱动推演：原来它藏在 `Advance` 的第一帧里，
    /// 于是断言的唯一入口必须经过一个 OpenGL 窗口。
    /// </summary>
    public void Seed()
    {
        // 放在第一次推进之前而不是构造里：构造在 `OnLoad`，那时 rotation 还没被选中，
        // `SetupCombatRun` 之后的第一次帧发布就会按默认的运行时状态跑，白推一帧。
        if (_seeded)
            return;

        _seeded = true;
        // 这里原来要把 Demo 的持久化 `mode` 设置钉回 auto。AI 包没有这个设置（它按目标数自己选单体/AoE），
        // 所以那一步连同 `mode.auto` 一起删掉了；跑道仍然是单目标。
        _scenarios.SetupCombatRun();
        // 时间轴必须铺在跑道之后、第一次推进之前：`SetupCombatRun` 会 `Reset()` 世界（时间轴跟着
        // 回到全程可打），所以顺序反过来等于没装。
        _world.SetSchedule(_schedule);
        // 铺跑道会把世界的提交计数归零（`SetupCombatRun` 末尾那一下），这里把它记下来当起跑线：
        // 每步的"这一步发了几发"是这个数与当步读数之差，所以基线必须是铺完跑道之后的那一份。
        _seenActionRequests = _world.ActionRequests;
        // 世界时钟与本推演步累加的起点差。它不一定是 0——`SetupCombatRun` 铺跑道时推进过世界
        //（`_world.Advance`），而无头调用方在 `Attach` / `Select` 那条路上也推进过（实测 120100 对
        // 120000，差的就是那一格）。所以要钉的是"这个差从起跑到收工一个字都不变"，而不是"它等于 0"
        // ——世界自己走没走时间，只有差值不变才答得了。
        _clockOffsetMs = _world.MonotonicTimeMs - _elapsedMs;
        // 必须把循环打开：模拟器启动时 `IsEnabled` 默认 false（`ACR state: ... enabled=False`），
        // 那是交互模式的正确初值——用户没点"启用"之前循环不该自己出手。这条命令没有人点按钮，
        // 所以由它自己打开；不打开的话推演会跑满 120 秒而一个动作都不提交，
        // 断言只报"GCD lane 一次都没成功提交过"，看不出真正的原因。
        App.Resolve<ICombatRoutineService>().IsEnabled = true;
        // 面板是持久化的（`SettingsHotkeyTimeline` 会落盘 `dots.off`）：无头推演从"爆发 + DoT 都开"起步。
        _scenarios.PinHeadlessToggles();
        // 起手先验前置：缺包 / 没选中 rotation / catalog 的 key 与技能表对不上，这三件事都会让整场
        // 推演安静地跑成 0 提交，而那时的失败消息指向的是"世界坏了"。早点把它们分开报。
        RequirePreconditions();
        _lastSong = ReadActiveSong();
    }

    // 活动歌读数：世界只提供中立的量谱字段读口，`BardSong` 这层解释留在这一侧——
    // `SimulatedCombatWorld` 不再有职业专属的 `ActiveSong` 属性。
    private BardSong ReadActiveSong() =>
        _world.TryReadGaugeField(SimulatedGaugeFieldId.ActiveSong, out var value) ? (BardSong)value : BardSong.None;



    /// <summary>
    /// 推一步：世界演化 + 这一步的全部管线求值（<see cref="EvaluationsPerStep"/> 次）+ 观察。
    /// 返回 true 表示已跑满 <see cref="RunLengthMs"/>，并且这时 <see cref="Verify"/> 已经执行过
    /// （不变量不成立就从这里抛出，消息带实测值）。
    /// </summary>
    public bool ObserveAndAdvance(long stepMs)
    {
        Seed();

        // 一步的全部求值必须发生在这个方法里，所以入口先对一次账：从上一步收工到现在，
        // `FrameCount` 一次都不许动。这条检查是给窗口路径用的——无头调用方自己就是那个宿主，
        // 多推一次它当场看得见；而窗口侧的每帧钩子（`OnUpdateFrame`）如果又推了一次，被推的是
        // 窗口进程里那个 `MockFramework`，xUnit 那边的等式断言（它读的是测试自己造的那个宿主）
        // 看不见，计数基线也看不见（多推的那次读数饱和）。放在这里，两条路径都必须过同一道闸。
        var framesAtEntry = _framework.FrameCount;
        Require(framesAtEntry == _framesAtPreviousStep,
            $"本步开始前有人又推了生产管线 {framesAtEntry - _framesAtPreviousStep} 帧——"
            + $"一步的求值必须全部发生在 ObserveAndAdvance 里（每步恰好 {EvaluationsPerStep} 次）。"
            + "多半是窗口那侧又在自己的每帧钩子里触发了：`--combat-run` 模式下 `SimulatorWindow.OnUpdateFrame` "
            + "不许推（那一步的求值归这里）。**这一步的求值次数就是那四个计数基线的定义**，改了它，"
            + "`Verify` 里的基线与文档里关于推演形状的说法必须一起改。");

        // 一步 = 一帧：`_world.Advance` 让世界演化（复唱、状态、量谱、歌计时），然后生产管线在这同一份
        // 世界上被推 <see cref="EvaluationsPerStep"/> 次，两次之间世界不再演化——基线依赖的就是
        // "每个虚拟时刻两次求值"这个性质（为什么是两次、以及它与基线的关系见那个常量的注释）。
        // 形状收到这里之后，窗口与无头两条路径都不再自己决定"一步推几次"。
        //
        // 时间先累加再推进：`_elapsedMs` 的含义是"这一格落在推演的哪个时刻"，而 `ObserveSubmissions`
        // 拿它当提交时刻。它与世界时钟不一定相等（起跑时世界可能已经被推进过一格，见 `_clockOffsetMs`），
        // 钉住的是两者的差从起跑到收工一个字都不变——那才说明"世界没有在推演之外自己走过时间"。
        _elapsedMs += stepMs;
        _world.Advance(stepMs);
        for (var evaluation = 0; evaluation < EvaluationsPerStep; evaluation++)
        {
            _framework.TriggerFrame();
            // 每次求值之后各观察一次，不是一步一次：一次求值里可以同时提交一个 GCD 和它的一插，
            // 而"发了几发"只能靠 `ActionRequests` 的差看出来——一步观察一次会把同一时刻的第二发
            // 并进第一发里，逐发轨迹就少一条（实测：一步一次时 48 发 GCD 只记下 42 条，而且丢掉的
            // 那几条恰好把相邻两条的间隔撑成 5000/12500ms，看起来像四个漏拍的缝）。
            ObserveSubmissions();
        }

        // 记下这一步收工时的账，供下一步入口比对（放在求值之后、观察之前：观察与 `Verify` 都不推管线）。
        _framesAtPreviousStep = _framework.FrameCount;

        // 峰值与歌切换是按步观察的：它们是"推到这一步为止的极值"，不是"这一发造成的"，
        // 与提交的逐发轨迹不是一回事。
        ObserveStep();

        if (_elapsedMs < _runLengthMs)
            return false;

        if (_verify)
            Verify();
        else
            DescribeScheduleRun();
        return true;
    }

    /// <summary>
    /// 窗口路径的入口（`SimulatorWindow` 每帧调一次）：等价于 `Seed()` + 一次 `ObserveAndAdvance(StepMs)`。
    ///
    /// 形参保留是为了不动窗口侧的调用点；它必须就是构造时那一份，因为推的还是 `_framework`——
    /// 对不上就不是同一场推演，当场报出来，而不是安静地推错对象。
    /// </summary>
    public bool Advance(MockFramework framework)
    {
        Require(ReferenceEquals(framework, _framework), "Advance 收到的帧来源不是构造时那一份。");
        Seed();
        return ObserveAndAdvance(StepMs);
    }

    // 起手的前置检查：这三件事任一不成立，整场推演都会安静地跑成 0 提交，
    // 而 `Verify` 的失败消息会指向"GCD lane 一个动作都没成功提交过"——那是症状不是原因。
    //
    //   1. rotation 被选中了（缺包时 `Attach` 只写一句 `LastOperation`、不抛）；
    //   2. 它的 catalog 声明了动作，且每一个 key 都在环境那份技能表里找得到
    //     （key 与 id 是两份独立声明，会对不上——见 `IJobWorld.TryGetActionId`）；
    //   3. 两条 lane 都有条目（否则"两条 lane 都出过手"从一开始就不可能成立）。
    private void RequirePreconditions()
    {
        var keys = _scenarios.DeclaredActionKeys();
        Require(keys is { Count: > 0 },
            "没有选中的 rotation，或者它的 catalog 一条动作都没声明——" +
            "先 build ACR 包到 Output/<配置>/ACR/BardAI/BardAI.dll。");

        var gcd = 0;
        var ogcd = 0;
        foreach (var key in keys!)
        {
            if (!BardWorld().TryGetActionId(key, out var maybeActionId))
            {
                Require(false,
                    $"catalog 声明的 key '{key}' 在技能表里查不到对应动作——" +
                    $"职业包的 `IJobWorld.TryGetActionId` 那张 key 表漏了这一条。");
                continue;
            }

            var actionId = maybeActionId.GetValueOrDefault(0u);

            // 0 = 这类动作没有固定 id（今天只有药水：它的 catalog 条目 `CanonicalId` 声明成 0，
            // 物品 id 由宿主按插件配置解析）。所以 id 那一步跳过，但它照样要出现在技能表里——
            // 那是环境替用户挑的那瓶（`BardScenarioController.PotionSpec`），声明在 `SetupCombatRun` 里。
            if (actionId == 0)
            {
                Require(_world.ReadItemState(MockMemApiData.DexterityPotionItemId).Owned,
                    $"key '{key}' 没有固定动作 id，但它也不在技能表里——环境那一份（药水）没被声明。");
                continue;
            }

            Require(_world.IsDeclared(actionId, out var kind),
                $"key '{key}' 声明成动作 {actionId}，但它不在技能表里：这个动作在模拟器里永远打不出去。");
            if (kind == SimulatedActionKind.Gcd) gcd++;
            else if (kind == SimulatedActionKind.Ogcd) ogcd++;
        }

        Require(gcd > 0, $"rotation 声明的 {keys.Count} 条动作里一个 GCD 都没有。");
        Require(ogcd > 0, $"rotation 声明的 {keys.Count} 条动作里一个 oGCD 都没有。");
    }

    // 逐帧取峰值与"发生过什么"。这里只观察，不改世界——模拟器不得持有会随战斗变化的状态
    //（`AGENTS.md` 的约定 6），所以任何需要记住的东西都写成本类的观测字段（峰值、计数），
    // 而不是往世界里塞一个新的状态位。
    //
    // 按步观察：峰值与歌切换是"到这一步为止的极值/变迁"，而提交是按次求值观察的
    //（`ObserveSubmissions` 在求值循环里，见 `ObserveAndAdvance`）。两件事的粒度不同是有意的。
    private void ObserveStep()
    {
        if (_world.SoulVoice > _peakSoulVoice)
            _peakSoulVoice = _world.SoulVoice;
        if (_world.Repertoire > _peakRepertoire)
            _peakRepertoire = _world.Repertoire;

        var song = ReadActiveSong();
        if (song != _lastSong)
        {
            if (song != BardSong.None)
            {
                if (_firstSong == BardSong.None)
                    _firstSong = song;
                else if (song != _firstSong && _secondSong == BardSong.None)
                    _secondSong = song;
                _songSwitches++;
            }

            _lastSong = song;
        }

        // 失败原因每次新的一次失败才记（`LastFailureActionId` 是那个"新的一次"的信号：
        // 成功一次会清掉它，所以同一发失败不会被重复计数）。
        if (_world.LastFailureActionId != 0 && _world.LastFailureReason is { } reason
            && _world.LastFailureActionId != _lastSeenFailureActionId)
        {
            _lastSeenFailureActionId = _world.LastFailureActionId;
            if (reason.Contains("不在模拟世界的技能表里", StringComparison.Ordinal))
                _notDeclaredRejections++;
            else if (_rejections.Count < 8)
                _rejections.Add($"{_world.LastFailureActionId}: {reason}");
        }
    }

    // 把这一次求值发生的成功提交逐发记进轨迹，并把 GCD 那一半的间隔算出来。调用点在
    // `ObserveAndAdvance` 的求值循环里（每次 `TriggerFrame` 之后一次），所以 `_elapsedMs` 就是
    // 这一次求值所在的那个虚拟时刻。
    //
    // 为什么能靠"计数变了"判"发生了什么"：世界在一次成功提交里同时推进 `ActionRequests` 与
    // `LastSuccessfulActionId`（见世界的那个属性），所以"这一次求值发了几发"是两次读数之差，"发的是
    // 哪一发"是当前的 `LastSuccessfulActionId`。
    //
    // 一次求值里发两发时只落一条，靠 `SameMoment` 记下是两发：两次提交落在同一个瞬时，
    // 所以它们在轨迹里本来就无法区分先后——发的是哪一发只剩最后一个可读。这不是凑合：宿主
    // 每帧至多提交一次动作（`_submittedThisFrame`），两次提交只能是"两帧落在同一个虚拟时刻"，
    // 而那时的顺序对"有没有漏拍"这个问题没有意义（GCD 与它的一插本来就该挨着）。
    // 代价是这一格上如果发的是两个不同的动作，轨迹只留下后一个——`SameMoment` 那个计数就是
    // 为了让这条偏差可见（GCD 那一半还另有一条"同一时刻不许有两发 GCD"的断言）。
    //
    // 时间取 `_elapsedMs`（本推演的步累加）而不是世界的时钟：判据是"循环有没有漏拍"，
    // 而"推演走了多少"与"世界走了多少"必须逐字相等才有意义。那件事由 `Verify` 里的等式钉着，
    // 所以这里用哪个都对得上，选前者是因为它是本类自己的账。
    private void ObserveSubmissions()
    {
        var requests = _world.ActionRequests;
        var submitted = requests - _seenActionRequests;
        _seenActionRequests = requests;
        if (submitted <= 0)
            return;

        // 轨迹只在推演窗口内记：`Seed()` 之前与跑满之后都不该往里写（跑到最后一步时 `_elapsedMs`
        // 正好等于本场长度，所以 <=）。
        if (_elapsedMs <= 0 || _elapsedMs > _runLengthMs)
            return;

        var actionId = _world.LastSuccessfulActionId;
        var kindKnown = _world.IsDeclared(actionId, out var kind);
        // GCD 那一格上不许有第二发：一次成功的 GCD 提交会把 GCD 复唱组整条重置成满格
        // （2500ms），所以同一个瞬时上不可能有两发 GCD 可交——真出现了，说明记录本身把两发并成了一条
        // （而间隔账会因此少数一格，把一条真缝看没）。当场抛，别让它安静地少记一条。
        if (kindKnown && kind == SimulatedActionKind.Gcd && submitted > 1)
            throw new InvalidOperationException($"--combat-run: 同一个瞬时（{_elapsedMs}ms）上有 {submitted} 发提交，"
                + "而最后一发是 GCD——这两发被逐发轨迹并成了一条，间隔账会因此少数一格。"
                + "提交的观察粒度要更细（见 `ObserveSubmissions` 的注释），别放宽这条。");

        var entry = new TraceEntry(_elapsedMs, actionId,
            kindKnown ? kind : null, submitted);
        if (_trace.Count >= TraceCapacity)
            throw new InvalidOperationException($"--combat-run: 逐发轨迹的容量 {TraceCapacity} 不够了，"
                + "跑完的这次推演比这个容量能装的还长。改 `TraceCapacity`，别让它截断——"
                + "截断会让下面那道『GCD 之间没有缝』的断言看不见被丢掉的那一段。");
        _trace.Add(entry);

        // oGCD 不进间隔账：插槽的节奏与 GCD 的节奏是两件事。未声明的（`kind` 为 null）同样不进——
        // 那种提交的类别在这份技能表里没有答案，硬算出来的间隔是编的。
        if (kindKnown && kind == SimulatedActionKind.Gcd)
            _gcdSubmissionsMs.Add(_elapsedMs);
    }

    // 轨迹里的一条：这一次提交发生在哪个模拟时刻、发的是哪个动作、属于哪一类，以及
    // 同一个瞬时一共发生了几发（> 1 表示这一格上有过 GCD 或它的一插与另一发同时落下）。
    private readonly record struct TraceEntry(long AtMs, uint ActionId, SimulatedActionKind? Kind, int SameMoment);

    // ── 带时间轴那一场的账单（替代 `Verify`）─────────────────────────────
    //
    // 为什么另起一条而不是给 `Verify` 加 if：那组断言是120 秒木桩的口径（GCD 50 发、
    // 相邻间隔 ≤2500ms、零漏拍、总共 85 发）。在"Boss 上天 10 秒"的场次上它们必然红，而红的
    // 原因是断言写错了对象——不是推演坏了。所以带时间轴时只留两条与长度无关的不变量，其余出读数：
    //   1. 相邻两发 GCD 的间隔不短于最短复唱（否则复唱算术坏了，真机必被拒）；
    //   2. 扣掉时间轴按住的时长之后，没有整整一格被白白放过（漏拍只罚自愿的）。
    private void DescribeScheduleRun()
    {
        var gcdCount = _gcdSubmissionsMs.Count;
        var minInterval = long.MaxValue;
        var maxInterval = 0L;
        var voluntaryGaps = 0;
        for (var index = 1; index < gcdCount; index++)
        {
            var interval = _gcdSubmissionsMs[index] - _gcdSubmissionsMs[index - 1];
            if (interval < minInterval)
                minInterval = interval;
            if (interval > maxInterval)
                maxInterval = interval;
            // 与训练器 `BardEpisodeRunner.ObserveSubmissions` 同一口径：先扣窗口，再看超没超一格。
            var forced = _schedule.ForcedIdleMs(_gcdSubmissionsMs[index - 1], _gcdSubmissionsMs[index]);
            if (interval - forced > MaxGcdGapMs)
                voluntaryGaps++;
        }

        var average = gcdCount > 1 ? (_gcdSubmissionsMs[^1] - _gcdSubmissionsMs[0]) / (gcdCount - 1) : 0;
        var used = new uint[UsedActionCapacity];
        var usedCount = _world.CopyUsedActions(used);

        var summary =
            $"观测：推演 {_elapsedMs}ms（{_elapsedMs / StepMs} 步）；时间轴 {_schedule.Describe()}；"
            + $"成功提交 {_world.ActionRequests} 发；GCD {gcdCount} 发、用过 {usedCount} 种动作；"
            + $"威力合计 {_world.TotalPotency:0}（直伤 {_world.DirectPotency:0} / DoT {_world.DotPotency:0}）；"
            + $"伤害 {_world.TotalDamageDealt}；被迫空转 {_world.ForcedIdleMs}ms、免疫 {_world.InvulnerableMs}ms"
            + $"（可输出 {_world.ActiveMs}ms）；相邻 GCD 间隔 min/avg/max = "
            + $"{(minInterval == long.MaxValue ? 0 : minInterval)}/{average}/{maxInterval}ms；"
            + $"自愿漏拍 {voluntaryGaps} 次";
        Summary = summary;
        // 落盘放在自查之前：跑红的那一次恰恰最需要现场。
        WriteTrace();

        Require(gcdCount > 1, $"整场没打出 GCD。{summary}");
        Require(minInterval == long.MaxValue || minInterval >= MinGcdRecastMs,
            $"相邻两发 GCD 的间隔短于最短复唱 {MinGcdRecastMs}ms——复唱没转好就打出去了。{summary}");
        // 自愿漏拍只报不断：它是这个循环的属性（手写 ACR 在窗口结束后会慢一拍），不是世界的
        // 不变量。AI 那边由训练器的 `GcdGaps` 断言（那里必须为 0），这里粗暴地抛只会让"量一下手写
        // ACR 在窗口里的表现"这条命令跑不完——而它正是这条命令存在的理由。
        if (voluntaryGaps > 0)
        {
            CoreLogger.Warning($"--combat-run: 循环在时间轴窗口前后漏了 {voluntaryGaps} 拍（扣掉窗口后"
                               + $"相邻 GCD 间隔仍超过 {MaxGcdGapMs}ms）：这不是世界的问题，是循环没接住。{summary}");
        }
        Require(_world.MonotonicTimeMs - _elapsedMs == _clockOffsetMs,
            $"世界的模拟时钟（{_world.MonotonicTimeMs}ms）不再与本推演的步累加（{_elapsedMs}ms）保持起步差"
            + $"（{_clockOffsetMs}ms）——时间在推演之外自己走过，逐发轨迹的间隔因此没有意义。{summary}");
    }

    // ── 断言 ─────────────────────────────────────────────────────────
    //
    // 分两类：结构类防"世界退化"（这条命令真正的探针），计数类是回归基线。
    // 所有失败消息都带上观测到的实际值——跑完 120 秒才失败的情况下，"预期 X 实得 Y"
    // 等于要人再跑一遍才能开始查。

    private void Verify()
    {
        Span<uint> used = stackalloc uint[UsedActionCapacity];
        var usedCount = _world.CopyUsedActions(used);

        // 两种计法都留着，它们是不同的事实：
        //   `...Kinds` = 这一类有几个动作被用过（覆盖面的探针）；
        //   `...Submissions` = 这一类一共提交了几发（节奏的探针——一个动作打很多发也能让前者为 1）。
        var gcdSubmissions = 0;
        var ogcdSubmissions = 0;
        var gcdKinds = 0;
        var ogcdKinds = 0;
        for (var index = 0; index < usedCount; index++)
        {
            var submitted = used[index];
            if (!_world.IsDeclared(submitted, out var kind))
                continue;
            var count = _world.UsedActionCount(submitted);
            if (kind == SimulatedActionKind.Gcd)
            {
                gcdKinds++;
                gcdSubmissions += count;
            }
            else if (kind == SimulatedActionKind.Ogcd)
            {
                ogcdKinds++;
                ogcdSubmissions += count;
            }
        }

        // 等级进账单：计数基线只在满级 100 成立（见下面那条注释），而"少铺了等级"的唯一症状就是
        // 一组对不上的数字——所以失败消息里得能直接看见它，不用回头去读跑道的构造。
        var level = _world.ReadPlayer()?.Level;
        // 面板与由它折算出的基准命中率：伤害数字离开这两行就没法解释（"为什么这一发暴击了"）。
        var stats = _world.CombatStats;
        var baseRates = stats.ToHitRates();
        var statsText = $"面板暴击 {stats.CriticalHit}（{baseRates.CriticalHitRate:P1} / ×{baseRates.CriticalHitMultiplier:0.000}）、"
            + $"直击 {stats.DirectHit}（{baseRates.DirectHitRate:P1} / ×{baseRates.DirectHitMultiplier:0.00}）、"
            + $"信念 {stats.Determination}（×{stats.DeterminationMultiplier:0.000}）";
        // 用过的动作 id 也进账单：种数变了的时候，"多/少的是哪一个"是唯一有用的信息，
        // 而它没法从四个计数里推出来（换一个等价的填充技，计数一个都不变）。
        var usedIds = new System.Text.StringBuilder();
        for (var index = 0; index < usedCount; index++)
        {
            if (index > 0)
                usedIds.Append('/');
            usedIds.Append(used[index]);
        }
        // 纷乱箭 3 段是否真的在推演里发生过：威力合计折回段数，减去发数就是"白赚的段数"。
        // 这条只进账单、不进断言——它取决于爆发窗口与 GCD 相位是否撞上，属于推演结果而不是不变量。
        var refulgentCasts = _world.UsedActionCount(RefulgentActionId);
        var refulgentHits = refulgentCasts > 0
            ? (int)Math.Round(_world.PotencyByAction.GetValueOrDefault(RefulgentActionId) / RefulgentPotency)
            : 0;
        var barrageBonusHits = Math.Max(0, refulgentHits - refulgentCasts);
        var actual = $"观测：推演 {_elapsedMs}ms（{_elapsedMs / StepMs} 步）；等级 {level?.ToString() ?? "?"}；{statsText}；"
                     + $"成功提交 {_world.ActionRequests} 发；" +
                     $"用过 {usedCount} 个动作（{usedIds}；GCD {gcdKinds} 个 / {gcdSubmissions} 发，oGCD {ogcdKinds} 个 / {ogcdSubmissions} 发）；" +
                     $"歌切换 {_songSwitches} 次（先 {_firstSong}，后 {_secondSong}）；灵魂之声峰值 {_peakSoulVoice}；" +
                     $"诗心峰值 {_peakRepertoire}；未声明类失败 {_notDeclaredRejections} 次；" +
                     // 总威力是"这段推演的输出量"的读数（不含增伤与暴击/直击，与 ACT 的 potency 同口径）；
                     // `TotalAdjustedPotency` 是同一份威力乘上实际判出的暴击/直击倍率（不含增伤/信念）；
                     // 伤害那三个数乘过增伤/信念/暴击/直击，只用来验倍率有没有乘对。
                     $"威力合计 {_world.TotalPotency:0}（直伤 {_world.DirectPotency:0} / DoT {_world.DotPotency:0}；"
                     + $"暴击/直击调整后 {_world.TotalAdjustedPotency:0}，"
                     + $"伤害事件 {_world.DamageEvents} 个、伤害 {_world.TotalDamageDealt}、"
                     + $"总威力系数 {_world.DamageCoefficient:0.0000}）；"
                     + $"辉煌箭 {refulgentCasts} 发 / {refulgentHits} 段（纷乱箭加成 {barrageBonusHits} 段）";
        // 非"未声明"的拒绝也要报出来（最多 8 条）：它们本身不是失败条件（复唱没转好、前提不满足都是正常等待），
        // 但"这次推演里循环都在被什么挡住"是排序问题的第一手材料，而跑完 120 秒才失败时人不想再跑一遍去看。
        if (_rejections.Count > 0)
            actual += $"；被拒样例：{string.Join(" | ", _rejections)}";
        Summary = actual;

        Require(_elapsedMs >= RunLengthMs, $"没跑满 {RunLengthMs}ms 模拟时间。{actual}");
        Require(gcdKinds > 0, $"GCD lane 一个动作都没成功提交过。{actual}");
        Require(ogcdKinds > 0, $"oGCD lane 一个动作都没成功提交过。{actual}");
        Require(_songSwitches >= 1, $"歌一次都没切换过（量谱活动歌字段从未出现第二个非空取值）。{actual}");
        Require(_peakSoulVoice >= SoulVoiceThreshold,
            $"灵魂之声从未到过循环读的阈值 {SoulVoiceThreshold}（量谱没被动作推起来？）。{actual}");
        Require(_peakRepertoire > 0, $"诗心从未到过非零。{actual}");
        Require(_world.TotalPotency > 0, $"整场一个威力都没记到——伤害记账没有接上动作提交。{actual}");
        Require(_notDeclaredRejections == 0,
            $"有被拒的提交报『不在技能表里』——声明齐了就不该有这一类。{actual}");

        // ── 逐发复核：循环有没有漏拍 ──────────────────────────────────
        //
        // 上面那些计数回答"一共打了几发"，这里回答"每一次都接上了没有"。两件事不一样：
        // 一发不发、隔一格发一发，只要总数凑得上，计数类基线照样绿。
        //
        // 判据是相邻两发 GCD 的时间间隔（只有 GCD 进这个账，oGCD 的插槽节奏是另一件事）：
        //   · 下界 = 一格 GCD 时长——复唱没转好就不可能提交，短于它就说明世界的复唱算术坏了
        //     （或者有人在绕过复唱记账），而不是"循环变快了"；
        //   · 上界 = 一格 + 一步 + 余量——见 `MaxGcdGapMs` 的长注释：采样粒度是 100ms，
        //     所以正常的量化抖动可以有 100~200ms；整整一格白白过去（≥ 2900ms）才叫缝。
        for (var index = 1; index < _gcdSubmissionsMs.Count; index++)
        {
            var interval = _gcdSubmissionsMs[index] - _gcdSubmissionsMs[index - 1];
            if (interval < _minGcdIntervalMs)
                _minGcdIntervalMs = interval;
            if (interval > MaxGcdGapMs)
                _gcdGaps++;
        }

        var maxIntervalMs = 0L;
        for (var index = 1; index < _gcdSubmissionsMs.Count; index++)
        {
            var interval = _gcdSubmissionsMs[index] - _gcdSubmissionsMs[index - 1];
            if (interval > maxIntervalMs)
                maxIntervalMs = interval;
        }

        var averageIntervalMs = _gcdSubmissionsMs.Count > 1
            ? (_gcdSubmissionsMs[^1] - _gcdSubmissionsMs[0]) / (_gcdSubmissionsMs.Count - 1)
            : 0;
        // 同一个瞬时上落了两发的格数。它不为 0 不一定是错（GCD 与它的一插本来就该挨着），
        // 所以它进账单而不进断言——但"同一时刻两发 GCD"是错的，那一条单独断。
        var sharedMoments = 0;
        foreach (var entry in _trace)
        {
            if (entry.SameMoment > 1)
                sharedMoments++;
        }

        var cadence = $"逐发复核：提交轨迹 {_trace.Count} 条（其中 {sharedMoments} 格是同一瞬时的两发），"
            + $"GCD {_gcdSubmissionsMs.Count} 发，相邻间隔 min/avg/max = "
            + $"{(_minGcdIntervalMs == long.MaxValue ? 0 : _minGcdIntervalMs)}/{averageIntervalMs}/{maxIntervalMs}ms，"
            + $"空掉一格的次数 {_gcdGaps}";
        Summary = actual + "；" + cadence;

        // 轨迹的落盘放在自查之前：跑红的那一次恰恰是最需要现场的一次。
        WriteTrace();

        // 一个瞬时两发 GCD 被并成一条这件事，在记的时候就抛了（见 `ObserveSubmissions`）：
        // 那会让间隔账少数一格，把一条真缝看没——所以它不能只进账单。这里只如实报出并过几条。
        Require(_world.MonotonicTimeMs - _elapsedMs == _clockOffsetMs,
            $"世界的模拟时钟（{_world.MonotonicTimeMs}ms）不再与本推演的步累加（{_elapsedMs}ms）保持起步时的差"
            + $"（{_clockOffsetMs}ms）——时间在推演之外自己走过。逐发轨迹的时间戳与间隔因此没有意义。{Summary}");
        Require(_gcdSubmissionsMs.Count * MinGcdRecastMs <= RunLengthMs + MinGcdRecastMs,
            $"GCD {_gcdSubmissionsMs.Count} 发超过了 {RunLengthMs}ms 里即使按最短 {MinGcdRecastMs}ms 一格也算不出的格数——同一个时刻提交了两次 GCD？{Summary}");
        Require(_minGcdIntervalMs >= MinGcdRecastMs,
            $"相邻两发 GCD 的间隔短于最短复唱 {MinGcdRecastMs}ms（4 层 Repertoire 的 2100ms）——"
            + $"复唱没转好就打出去了，这一发在真机上会被服务器拒。{Summary}");
        Require(_gcdGaps == 0,
            $"有 {_gcdGaps} 次整整一格 GCD 白白过去（间隔超过 {MaxGcdGapMs}ms）——这就是缝隙："
            + $"循环在那一拍上没接住。{Summary}");
        Require(maxIntervalMs <= MaxGcdGapMs,
            $"最长的 GCD 间隔 {maxIntervalMs}ms 超过了 {MaxGcdGapMs}ms。{Summary}");
        Require(_gcdSubmissionsMs.Count >= RunLengthMs / SimulatedActionTiming.GcdRecastMs,
            $"这一场里的 GCD 发数少于无加速时的最小格数（{RunLengthMs / SimulatedActionTiming.GcdRecastMs} 发）——"
            + $"有整整一格 GCD 从头到尾没被用上。{Summary}");
        Require(_gcdSubmissionsMs.Count > 1 && _gcdSubmissionsMs[0] <= MaxFirstGcdMs,
            $"第一发 GCD 来得太晚（{(_gcdSubmissionsMs.Count > 0 ? _gcdSubmissionsMs[0] : -1)}ms > {MaxFirstGcdMs}ms）——"
            + $"起手空转了。{Summary}");

        // 计数类：AI 包的决策面在并行调整，所以这里钉下界而不是精确值（精确阈值归 `--ai-run` 与
        // `AiBardCombatRunTests`）。下界的意思很窄：掉到线以下说明某条 lane 停了或整场退化，而不是"换了选择"。
        // 只在满级 100 成立：跑道由 `BardScenarioController.SetupCombatRun` 铺成 `CombatRunLevel = 100`。
        // 这条跑道选中的是 `AEAssist.ACR.BardAI::ai.bard`，
        // 而 AI 包的决策面（搜索/估值）正在被并行改动——精确计数归它自己的 `AiBardCombatRunTests` 与
        // `--ai-run` 阈值（GCD/威力/伤害/DoT 覆盖）。这里只钉"这条跑道还在正常出手"的下界：
        // 计数一旦掉到这些线以下，说明的不是"AI 换了选择"而是"某条 lane 停了 / 整场退化"。
        // 精确观测值仍然逐字进 `Summary`，读账单的人看得到变化。
        Require(gcdSubmissions >= 48, $"GCD lane 的成功提交数 {gcdSubmissions} 低于下界 48（120s / 2500ms 的最少格数）。{Summary}");
        Require(ogcdSubmissions >= 24, $"oGCD lane 的成功提交数 {ogcdSubmissions} 低于下界 24（每两格 GCD 至少一插）。{Summary}");
        Require(usedCount >= 15, $"用过的动作种数 {usedCount} 低于下界 15（循环退化成少数几发填充）。{Summary}");
        Require(gcdKinds >= 6 && ogcdKinds >= 8,
            $"两条 lane 各自的**动作种数**低于下界（GCD {gcdKinds}/≥6，oGCD {ogcdKinds}/≥8）——某类技能整类消失了。{Summary}");
        Require(_world.ActionRequests >= 70, $"成功提交总数 {_world.ActionRequests} 低于下界 70（整场在空转）。{Summary}");

        // 纷乱箭 → 辉煌箭的 3 段必须真的在推演里发生过：这是这条联动唯一的端到端证据（世界侧的单发
        // 用例只证明"机制实现对了"，证明不了"循环会用"）。它变成 0 通常是两件事之一：
        // ACR 在纷乱箭窗口里先打掉了共鸣箭（优先级），或者某个 proc 状态没被 `ConsumedStatuses` 吃掉
        // （循环在反复重打同一发，等于把 3 段挤掉）。两者都该当场红，而不是让威力合计悄悄变小。
        Require(barrageBonusHits > 0,
            $"整场没有一发辉煌箭吃到纷乱箭的 3 段加成（{refulgentCasts} 发 / {refulgentHits} 段）。{Summary}");

        // DoT 覆盖必须真的被维持住。
        //
        // 判据曾是"整场必须用过伶牙俐齿"，理由是"两条 DoT 只能靠
        // 单补维持，每周期多花一个 GCD"。现在的口径：安全层只在**两条都快到期**
        // （另一条也在刷新窗口内）时用伶牙俐齿合并续期，另一条还有十几秒时单补急的那条——把一条
        // 还剩十几秒的 DoT 顶掉换对齐是净亏（`dot-clip-per-min` 从 9.3 顶到 21–35 s/min，参考 8.8–10.8，
        // `burst-window-actions` 从 18 顶到 26–28）。改完之后这条 120 秒跑道里两条 DoT 的相位一直是
        // 错开的，整场一次伶牙俐齿都用不上，但两条都没掉过档。
        //
        // 所以这里钉的是这条判据真正想保护的东西：**DoT 不在整场里掉档**。满覆盖的理论上限是
        // 120 秒 / 3 秒 × (20 + 25) = 1800 威力，扣掉开场铺 DoT 的前两秒与终局截断，实测 1740；
        // 掉档一次（一条 DoT 断 3 秒）就会掉 20–25，所以 1 650 这条线下界抓得住"某条 DoT 断了"。
        Require(_world.DotPotency >= DotPotencyFloor,
            $"DoT 威力合计 {_world.DotPotency:0.##} 低于下界 {DotPotencyFloor}——整场有 DoT 掉过档。{Summary}");
        Require(IsUsed(used, usedCount, CausticBiteActionId) || IsUsed(used, usedCount, StormbiteActionId)
                || IsUsed(used, usedCount, IronJawsActionId),
            "整场没有补过任何一条 DoT（烈毒咬箭 / 狂风蚀箭 / 伶牙俐齿都没用过）。" + Summary);
    }

    // 用过的动作表里有没有这一发。表是按动作 id 存的，直接线性找（容量固定、调用点极少）。
    private static bool IsUsed(ReadOnlySpan<uint> used, int usedCount, uint actionId)
    {
        for (var index = 0; index < usedCount; index++)
            if (used[index] == actionId)
                return true;
        return false;
    }

    // 把逐发轨迹写下来（`--combat-run` 的产物之一）。落盘失败不抛：轨迹是给人查的诊断产物，
    // 它写不出来（目录只读、被占用）不该让一次跑满 120 秒的推演在最后一步变成红的——
    // 判据是上面那些不变量，它们在落盘之前就已经全部断过了。
    //
    // 两段：`#` 开头的是参数与账单（读了它的人不必再去看 `CombatRunCheck.cs`），之后是逐发一行。
    // 表头用英文（CSV 给工具读），注释用中文（给人读）。
    private void WriteTrace()
    {
        if (TracePath is not { } path)
            return;

        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            using var writer = new StreamWriter(path, append: false);
            writer.WriteLine($"# AEAssist4 --combat-run trace (generated by CombatRunCheck)");
            // 跑长报这一场的长度（带时间轴时是 `_runLengthMs`，不是 120 秒的默认值）：
            // 表头报错会让"6000 步的推演"看起来像"1200 步"。
            writer.WriteLine($"# runMs={_runLengthMs} stepMs={StepMs} evaluationsPerStep={EvaluationsPerStep} "
                + $"gcdRecastMs={SimulatedActionTiming.GcdRecastMs} maxGcdGapMs={MaxGcdGapMs}");
            writer.WriteLine($"# submissions={_trace.Count} gcds={_gcdSubmissionsMs.Count} gcdGaps={_gcdGaps} "
                + $"minGcdIntervalMs={(_minGcdIntervalMs == long.MaxValue ? 0 : _minGcdIntervalMs)}");
            writer.WriteLine($"# summary={Summary}");
            // 威力分表进表头（`#` 开头，工具读 CSV 时不会把它当数据行）：一行合计、两段按源头列。
            // 直伤按动作 id、DoT 按状态 id——它们是两个不同的 id 域，所以分两段写。
            writer.WriteLine($"# potency total={_world.TotalPotency:0.##} direct={_world.DirectPotency:0.##} "
                + $"dot={_world.DotPotency:0.##} events={_world.DamageEvents}");
            foreach (var (actionId, potency) in _world.PotencyByAction.OrderByDescending(pair => pair.Value))
                writer.WriteLine($"# potencyByAction {actionId} {potency:0.##}");
            foreach (var (statusId, potency) in _world.PotencyByStatus.OrderByDescending(pair => pair.Value))
                writer.WriteLine($"# potencyByStatus {statusId} {potency:0.##}");
            writer.WriteLine("atMs,actionId,kind,sameMoment");
            foreach (var entry in _trace)
                writer.WriteLine($"{entry.AtMs},{entry.ActionId},{entry.Kind?.ToString() ?? "Unknown"},{entry.SameMoment}");
        }
        catch (Exception exception)
        {
            CoreLogger.Error($"--combat-run: 逐发轨迹写不到 '{path}'（{exception.GetType().Name}: {exception.Message}）。"
                + "断言已经全部过了，这次失败只是产物没落盘。");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException($"--combat-run: {message}");
    }
}
