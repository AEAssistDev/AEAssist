using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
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

    private NamedCommandResult Suppress(ICombatFrame frame, INamedCommandContext context, bool burst)
    {
        // 时长按秒存（人按秒想事），时间按毫秒走；换算只在这一处。
        var seconds = (long)Math.Round(context.ReadFloat(BardAiSettings.LockSeconds));

        // **按下那一刻的帧时刻就是抑制窗口的起点**：抑制现在是绝对区间
        // [按下, 按下 + 时长)，规划器的约束直接读它。编一个 0 或"从现在算"
        // 会把窗口起点变成一个没人验证过的猜测，所以起点只从帧里取——
        // 拿不到时传 UnknownMs，于是 `SuppressBurst` 不写任何东西（"不知道起点" ≠ "起点是 0"）。
        // **与消费方同一个时基**：resolver 每帧用 `frame.Header.SampledAtMs` 判定约束
        // （`BardResolver.Refresh` → `BardControl.Advance`）。这里若改用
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
