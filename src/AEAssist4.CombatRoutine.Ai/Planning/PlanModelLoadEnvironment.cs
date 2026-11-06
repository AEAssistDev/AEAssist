namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// **装载环境**：当前这一版代码认为"什么算对"。模型装载时拿它逐项比。
///
/// <para>
/// 它存在的理由与 <see cref="PlanDeploymentGate"/> 相同，但更窄：部署门比的是
/// "产物属于这个环境吗"，本类型还多带**当前版本自己声明的黄金向量口径**——
/// 容差是代码的事，不是产物的事。产物里存容差只是为了让"导出时用的容差"可追溯；
/// 装载时**以代码声明的容差为准**，否则一份把容差写成 <c>1e9</c> 的产物可以自证清白。
/// </para>
/// </summary>
/// <param name="FactsHash">当前事实表哈希。</param>
/// <param name="MechanicsHash">当前机制哈希。</param>
/// <param name="PinnedHash">外部钉住的内容哈希；<c>null</c> 表示不钉。</param>
/// <param name="GoldenTolerance">本版代码接受的黄金向量容差。</param>
public readonly record struct PlanModelLoadEnvironment(
    string FactsHash,
    string MechanicsHash,
    string? PinnedHash = null,
    float GoldenTolerance = PlanModelBundle.DefaultGoldenTolerance)
{
    /// <summary>当前环境的默认装载口径（用现行事实/机制哈希）。</summary>
    public static PlanModelLoadEnvironment Current(string factsHash, string mechanicsHash) =>
        new(factsHash, mechanicsHash);

    /// <summary>校验：两个哈希都必须非空、容差必须为正。</summary>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(FactsHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(MechanicsHash);
        if (!float.IsFinite(GoldenTolerance) || GoldenTolerance <= 0f)
            throw new ArgumentOutOfRangeException(nameof(GoldenTolerance), GoldenTolerance, "the golden tolerance must be finite and positive");
    }
}
