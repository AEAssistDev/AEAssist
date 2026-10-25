using AEAssist.ACR.BardAI.Ai;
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
        Suppress(context, burst: true);

    public NamedCommandResult SuppressDot(ICombatFrame frame, INamedCommandContext context) =>
        Suppress(context, burst: false);

    private NamedCommandResult Suppress(INamedCommandContext context, bool burst)
    {
        // 时长按秒存（人按秒想事），倒计时按毫秒走；换算只在这一处。
        var seconds = (long)Math.Round(context.ReadFloat(BardAiSettings.LockSeconds));
        if (burst)
            _control.SuppressBurst(seconds * 1_000);
        else
            _control.SuppressDot(seconds * 1_000);

        // 热键没有界面反馈，必须给一条提示，否则玩家不知道"按到了没有"。
        _host?.Chat.Print($"ai.bard: {(burst ? "burst" : "dots")} suppressed for {seconds}s");
        _host?.Log.Info($"manual suppression: {(burst ? "burst" : "dots")} {seconds}s");
        return NamedCommandResult.Completed;
    }
}
