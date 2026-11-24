using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI;

/// <summary>
/// 手动控制的命令面：热键绑到这两个命名命令，按设置里的时长临时关掉一个类别。
/// 走命令而非 mutation，因为 mutation 只能写固定值，表达不了「从现在起 60 秒」。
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

    // 时间轴写的「机制落地前拉一下」，窗口要能覆盖一次 GCD 落点又不跨复唱；不用设置项是因为它是外部数据给的时刻。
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
        // 时基与消费方同一个（resolver 每帧用 frame.Header.SampledAtMs 判定）。
        _control.RequestDefensive(action, DefensiveRequestWindowMs, frame.Header.SampledAtMs);
        _host?.Log.Info($"defensive request: {BardActions.Of(action).Key.Value}");
        return NamedCommandResult.Completed;
    }

    private NamedCommandResult Suppress(ICombatFrame frame, INamedCommandContext context, bool burst)
    {
        // 时长按秒存（人按秒想事），时间按毫秒走；换算只在这一处。
        var seconds = (long)Math.Round(context.ReadFloat(BardAiSettings.LockSeconds));

        // 抑制窗口起点只从帧里取：拿不到时传 UnknownMs，于是什么都不写（「不知道起点」≠「起点是 0」）。
        var nowMs = frame.Header.SampledAtMs;
        if (burst)
            _control.SuppressBurst(seconds * 1_000, nowMs);
        else
            _control.SuppressDot(seconds * 1_000, nowMs);

        // 热键没有界面反馈，必须给一条提示，否则玩家不知道按到了没有。
        _host?.Chat.Print($"ai.bard: {(burst ? "burst" : "dots")} suppressed for {seconds}s");
        _host?.Log.Info($"manual suppression: {(burst ? "burst" : "dots")} {seconds}s");
        return NamedCommandResult.Completed;
    }
}
