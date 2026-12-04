using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI;

/// <summary>
/// 手动控制命令：爆发交由框架限时关闭，DoT 由诗人循环限时关闭。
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

    public NamedCommandResult SuppressBurst(ICombatFrame frame, INamedCommandContext context)
    {
        if (frame.Header.RuntimeSessionId == 0)
            return NamedCommandResult.Rejected;
        var seconds = (long)Math.Round(context.ReadFloat(BardAiSettings.LockSeconds));
        _host?.Chat.Print($"ai.bard: burst suppressed for {seconds}s");
        return NamedCommandResult.SuppressBurstFor(seconds * 1_000);
    }

    public NamedCommandResult SuppressDot(ICombatFrame frame, INamedCommandContext context)
    {
        var seconds = (long)Math.Round(context.ReadFloat(BardAiSettings.LockSeconds));
        _control.SuppressDot(seconds * 1_000, frame.Header.SampledAtMs);
        _host?.Chat.Print($"ai.bard: dots suppressed for {seconds}s");
        _host?.Log.Info($"manual suppression: dots {seconds}s");
        return NamedCommandResult.Completed;
    }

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
}
