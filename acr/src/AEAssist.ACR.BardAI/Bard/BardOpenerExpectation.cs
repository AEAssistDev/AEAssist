namespace AEAssist.ACR.BardAI.Bard;

/// <summary>起手的期望形状：只记「双团辅应该落在第几个 GCD」，不记「第几步打哪个动作」。</summary>
/// <para>固定序列的问题不是顺序写错了，而是它把时间编码成了步骤：第 4 步被机制挡 1 秒，后面整条链就整体后移；
/// 而真机上「猛者 + 双团辅」该落在第几个 GCD 是被爆发窗和 GCD 相位决定的。期望只保留那个序数，顺序与时机由 L1/L2 决定。</para>
/// <para>序数从 1 起算（<c>3g100</c> = 第 3 拍开双团辅），由调用方从 GCD 周期计数减起手基址算出（<see cref="OrdinalOf"/>）——<c>GcdCycleTracker</c> 的计数单调、从不复位。</para>
internal readonly record struct BardOpenerExpectation(byte TargetBurstGcd)
{
    /// <summary>没有起手（稳态）：所有"该开团辅"的问句都答否。</summary>
    public static readonly BardOpenerExpectation None = new(0);

    /// <summary>`2g100` / `3g100` / `4g100` 的期望；未知 key（含 null）报 <see cref="None"/>。</summary>
    public static BardOpenerExpectation For(string? openerKey) => openerKey switch
    {
        BardOpeners.TwoG100 => new BardOpenerExpectation(2),
        BardOpeners.ThreeG100 => new BardOpenerExpectation(3),
        BardOpeners.FourG100 => new BardOpenerExpectation(4),
        _ => None,
    };

    /// <summary>这一段有没有起手（false = 稳态）。</summary>
    public bool IsActive => TargetBurstGcd > 0;

    /// <summary>双团辅（战斗之声 + 光明神）的窗口：只有目标那一拍。</summary>
    /// <para>宽一格都不行：早一拍等于把最后 15 秒里的一拍丢在窗外，晚一拍等于开场那拍不吃增伤；它们也必须与猛者的 20 秒同拍收尾。</para>
    public bool PartyBuffsDueAt(int ordinal) => IsActive && ordinal == TargetBurstGcd;

    /// <summary>猛者的允许窗口：<c>[max(1, target − 2), target − 1]</c>。</summary>
    /// <para>三件开关只有两个插槽，猛者必须先落地才包得住双团辅；真机上「前一拍」可能被 DoT 刷新或机制占掉，退到再前一拍仍覆盖 8 个 GCD。</para>
    public bool RagingStrikesDueAt(int ordinal)
    {
        if (!IsActive)
            return false;

        var earliest = Math.Max(1, TargetBurstGcd - 2);
        return ordinal >= earliest && ordinal <= TargetBurstGcd - 1;
    }

    /// <summary>到了第 <paramref name="ordinal"/> 拍时这段起手是否已经过期（目标拍已过）。</summary>
    /// <para>过期不是失败：起手被机制打断或玩家手动改了顺序时，消费方要退回稳态（按爆发窗排），而不是继续等一个永远不会来的第 3 拍。</para>
    public bool IsExpiredAt(int ordinal) => IsActive && ordinal > TargetBurstGcd;

    /// <summary>从 GCD 周期计数算起手序数：<c>cycle − baseCycle + 1</c>（第一拍 = 1）。</summary>
    /// <para><c>baseCycle</c> 是起手第一拍所在周期的计数；计数从不复位，直接拿计数当序数会在战斗第 10 分钟得到 300 之类的数。未知（&lt; 0）时报 0。</para>
    public static int OrdinalOf(long gcdCycle, long baseCycle)
    {
        if (baseCycle < 0)
            return 0;

        var ordinal = gcdCycle - baseCycle + 1;
        return ordinal < 1 ? 1 : (int)Math.Min(ordinal, int.MaxValue);
    }
}
