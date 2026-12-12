namespace AEAssist4.Jobs.Bard;

/// <summary>
/// 诗人动画锁档位：`Default` 沿用世界默认锁（全部 600ms、药水 1500ms）；
/// `Stress` 是人为拉开的压力档，按动作族给 500/600/700ms，不是实测值。
/// </summary>
public enum BardLockProfileKind : byte
{
    /// <summary>默认档：沿用世界的中立默认锁，读数与没有档位表时逐位相同。</summary>
    Default = 0,

    /// <summary>压力档：武器技能/普通 oGCD 600ms、咏唱与歌 700ms、短复唱 oGCD 500ms、药水保持 1500ms。</summary>
    /// <remarks>这组数字是压力档而非实测值：真机整场只有 6 条 lock 采样，分不出逐动作差异。</remarks>
    Stress = 1
}
