namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 孪生的**按轴缓存**（成本控制）：键 = `(boss, 目标数, 长度, 运气脚本)`。
///
/// <para>
/// 为什么键里没有死亡时刻与死亡窗：孪生就是"把死亡段去掉"的那一场，它本身没有死亡，所以同一
/// boss、同一目标数、同一长度、同一运气脚本下，所有死亡格子的孪生是**同一场**。把长度也放进键
/// 是因为扩展矩阵的长度是轴（120/175/300/390），不同长度就是不同的一场。
/// </para>
///
/// <para>
/// 运气脚本目前只有一份：矩阵里的场景都不显式给 `ProcScript`，全部走
/// <c>EpisodeScenarios</c> 的默认运气档，所以键里的运气段是常量
/// <see cref="DefaultLuck"/>——把运气放进键里，是为了多档运气共用这一个缓存类时不必改键的形状。
/// </para>
/// </summary>
internal sealed class DeathRecoveryTwinCache
{
    /// <summary>矩阵场景使用的运气脚本标记（默认档；见类型注释）。</summary>
    internal const string DefaultLuck = "default";

    private readonly Dictionary<(string Boss, int Targets, int DurationMs, string Luck), DeathRecoveryTwin> _entries = [];

    /// <summary>已经跑过（并被复用）的孪生场数。</summary>
    internal int Count => _entries.Count;

    /// <summary>取这一根轴的孪生；没有就跑一次 <paramref name="run"/> 并记住。</summary>
    /// <param name="boss">boss 轴 id。</param>
    /// <param name="targets">目标数（1 或 2）。</param>
    /// <param name="durationMs">这一场的时长（= 该轴的有效战斗长度）。</param>
    /// <param name="run">真正跑一场孪生的委托（只在第一次命中时调）。</param>
    internal DeathRecoveryTwin GetOrRun(
        string boss,
        int targets,
        int durationMs,
        Func<DeathRecoveryTwin> run)
    {
        var key = (boss, targets, durationMs, DefaultLuck);
        if (_entries.TryGetValue(key, out var cached))
            return cached;

        var twin = run();
        _entries[key] = twin;
        return twin;
    }
}
