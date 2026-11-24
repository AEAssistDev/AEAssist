namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 孪生的按轴缓存：键 = `(boss, 目标数, 长度, 运气脚本)`。
/// 孪生本身没有死亡，同一根轴下所有死亡格子的孪生是同一场；长度进键是扩展矩阵的轴。
/// </summary>
internal sealed class DeathRecoveryTwinCache
{
    /// <summary>矩阵场景使用的运气脚本标记（默认档）。</summary>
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
