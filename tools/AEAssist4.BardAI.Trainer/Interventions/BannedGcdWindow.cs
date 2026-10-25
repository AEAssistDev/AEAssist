using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 训练器专用的"时段禁用"（W1 §4.2）。**只是一条实验输入**：包侧没有注入开关，
/// 生产路径也不会构造它，它只在反事实/规划实验里被 <see cref="GcdInterventions"/> 持有。
///
/// 语义：策略的 argmax 落在 <see cref="Actions"/> 且决策时刻落在 <c>[FromMs, ToMs)</c> 内时，
/// 宿主改交它的次优候选；没有次优候选就照原样交（由宿主记一次 `BanUnaffected`）。
/// <c>ForcedGcdPlan</c> 的强制槽**优先于** ban（§4.2）。
///
/// 为什么需要它：§5.2 的"把窗外那次刷新挪进窗里"是两发动作的联动——只强制窗内那一发，
/// 窗外那一发还在，就变成"多刷一次"（clip），量的不是同一件事。
/// </summary>
public sealed class BannedGcdWindow
{
    private readonly BardAction[] _actions;

    /// <summary>构造。区间是半开的 <c>[fromMs, toMs)</c>，必须非空。</summary>
    /// <param name="actions">这段时间里不许被选中的 GCD；应覆盖同一机制的所有等价动作（例如三条 Maintain）。</param>
    /// <param name="fromMs">禁用起点（含），episode 从 0 起算的世界毫秒。</param>
    /// <param name="toMs">禁用终点（不含）。</param>
    public BannedGcdWindow(IReadOnlyList<BardAction> actions, long fromMs, long toMs)
    {
        ArgumentNullException.ThrowIfNull(actions);
        if (fromMs >= toMs)
        {
            throw new ArgumentException(
                $"A banned GCD window needs a non-empty range, got [{fromMs}, {toMs}).",
                nameof(toMs));
        }

        _actions = [.. actions];
        FromMs = fromMs;
        ToMs = toMs;
    }

    /// <summary>被禁的动作集合（只读投影）。</summary>
    public IReadOnlyList<BardAction> Actions => _actions;

    /// <summary>禁用起点（含）。</summary>
    public long FromMs { get; }

    /// <summary>禁用终点（不含）。</summary>
    public long ToMs { get; }

    /// <summary>这一发在这个时刻是否被禁：动作在名单里且 <c>from ≤ atMs &lt; to</c>。</summary>
    public bool Contains(BardAction action, long atMs)
    {
        if (atMs < FromMs || atMs >= ToMs)
            return false;
        foreach (var banned in _actions)
            if (banned == action)
                return true;
        return false;
    }
}
