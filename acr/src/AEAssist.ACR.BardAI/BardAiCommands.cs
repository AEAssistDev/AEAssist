using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI;

/// <summary>
/// 手动控制的命令面：热键绑到这两个命名命令上，按设置里的时长临时关掉一个类别。
/// 为什么走命令而不是 mutation：mutation 只能写一个**固定值**（开/关），表达不了"从现在起 60 秒"。
/// 命令回调拿到 context，可以读设置里的秒数、写 <see cref="BardControl"/> 的倒计时，再给玩家一条聊天提示。
/// </summary>
public sealed class BardAiCommands
{
    private readonly BardControl _control;
    private readonly ICombatRoutineHostAbilities? _host;

    /// <summary>构造：<paramref name="host"/> 为 null 时（测试/训练器）不输出提示。</summary>
    public BardAiCommands(BardControl control, ICombatRoutineHostAbilities? host)
    {
        _control = control;
        _host = host;
    }

    public NamedCommandResult SuppressBurst(ICombatFrame frame, INamedCommandContext context) =>
        Suppress(frame, context, burst: true);

    public NamedCommandResult SuppressDot(ICombatFrame frame, INamedCommandContext context) =>
        Suppress(frame, context, burst: false);

    // 时间轴请求的防御动作是"下一格交这件"，有效窗口只有三秒：防御减伤靠的是命中帧，
    // 而副本轴写的是"机制落地前多久拉一下"。取得比一个 GCD 长、比一次复唱短，
    // 于是轴写早了会被下一格立刻认领，写晚了也不会在十几秒后才生效。
    // 为什么不用设置项：它是外部数据给的**时刻**，不是一个玩家偏好。
    private const long DefensiveRequestWindowMs = 3_000;

    /// <summary>时间轴命令：请求行吟（团队减伤）。</summary>
    public NamedCommandResult Troubadour(ICombatFrame frame, INamedCommandContext context) =>
        RequestDefensive(frame, BardAction.Troubadour);

    internal static MitigationAction? SelectMitigation(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        var key = BardActions.Of(BardAction.Troubadour).Key;
        if (!FrameQuery.ActionReady(frame, key))
            return null;
        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        foreach (ref readonly var status in frame.Statuses.Span)
        {
            // 行吟、策动和防守之桑巴互斥，已覆盖本次命中就保留技能。
            if (status.TargetObjectId == frame.Player.ObjectId && status.StatusId is 1934 or 1951 or 1826
                && status.RemainingMs > remaining)
                return null;
        }
        return new(key, ActionTarget.Self);
    }

    /// <summary>时间轴命令：请求大地神的抒情恋歌（治疗量提升）。</summary>
    public NamedCommandResult NaturesMinne(ICombatFrame frame, INamedCommandContext context) =>
        RequestDefensive(frame, BardAction.NaturesMinne);

    /// <summary>时间轴命令：请求光阴神的礼赞凯歌（解除可驱散减益）。</summary>
    public NamedCommandResult WardensPaean(ICombatFrame frame, INamedCommandContext context) =>
        RequestDefensive(frame, BardAction.WardensPaean);

    /// <summary>时间轴命令：请求亲疏自行（防击退）。</summary>
    public NamedCommandResult ArmsLength(ICombatFrame frame, INamedCommandContext context) =>
        RequestDefensive(frame, BardAction.ArmsLength);

    private NamedCommandResult RequestDefensive(ICombatFrame frame, BardAction action)
    {
        // 时基与消费方同一个（resolver 每帧 `BardControl.Advance(frame.Header.SampledAtMs)`）。
        _control.RequestDefensive(action, DefensiveRequestWindowMs, frame.Header.SampledAtMs);
        _host?.Log.Info($"defensive request: {BardActions.Of(action).Key.Value}");
        return NamedCommandResult.Completed;
    }

    private NamedCommandResult Suppress(ICombatFrame frame, INamedCommandContext context, bool burst)
    {
        // 时长按秒存（人按秒想事），时间按毫秒走；换算只在这一处。
        var seconds = (long)Math.Round(context.ReadFloat(BardAiSettings.LockSeconds));

        // **按下那一刻的帧时刻就是抑制窗口的起点**：抑制现在是绝对区间
        // [按下, 按下 + 时长)，规划器的约束直接读它。编一个 0 或"从现在算"
        // 会把窗口起点变成一个没人验证过的猜测，所以起点只从帧里取——
        // 拿不到时传 UnknownMs，于是 `SuppressBurst` 不写任何东西（"不知道起点" ≠ "起点是 0"）。
        // **与消费方同一个时基**：resolver 每帧用 `frame.Header.SampledAtMs` 判定约束
        // （`BardResolver.ResolveGcd` → `BardControl.Advance`）。这里若改用
        // `Encounter.CombatElapsedMs`，真机上两者相差"插件启动到开怪"的时长，
        // 抑制窗口会落在一个消费方读不到的位置——按一次热键就是空操作。
        var nowMs = frame.Header.SampledAtMs;
        if (burst)
            _control.SuppressBurst(seconds * 1_000, nowMs);
        else
            _control.SuppressDot(seconds * 1_000, nowMs);

        // 热键没有界面反馈，必须给一条提示，否则玩家不知道"按到了没有"。
        _host?.Chat.Print($"ai.bard: {(burst ? "burst" : "dots")} suppressed for {seconds}s");
        _host?.Log.Info($"manual suppression: {(burst ? "burst" : "dots")} {seconds}s");
        return NamedCommandResult.Completed;
    }
}

