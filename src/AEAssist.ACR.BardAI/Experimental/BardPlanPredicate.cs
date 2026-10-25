namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// plan 层四台谓词机的选择掩码。**默认 <see cref="All"/>**：既有调用方（包侧 `Arbitrate`、
/// 训练器 `--plans=on`）四台全开，读数逐位不变。
/// <para>
/// 掩码只决定"这一帧哪些谓词机参与求值"：被禁用的那一台不推进、不加 bias、不计入
/// <see cref="BardPlanLayer.ActiveCount"/>。它不改变任何一台自己的进入 / 退出 / 迟滞语义，
/// 也不新增参数、不动布局。
/// </para>
/// </summary>
[Flags]
public enum BardPlanPredicate
{
    /// <summary>一台都不开：层仍在位，但恒返回 0（`Idle` 的零回退探针与它同义）。</summary>
    None = 0,

    /// <summary>爆发：至少三件技能就绪，或爆发窗已开。</summary>
    Burst = 1,

    /// <summary>刷新 DoT：任一条进了刷新窗口，且目标可攻击。</summary>
    DotRefresh = 2,

    /// <summary>为队友支援窗口留爆发：窗口临近、还没进窗口、且手上有一件技能。</summary>
    HoldForPartyBuff = 4,

    /// <summary>窗末 DoT clip：猛者窗最后一发 GCD 上把 DoT 剪一次。</summary>
    WindowDotClip = 8,

    /// <summary>四台全开：既有 `On` / `Arbitrate` 的语义。</summary>
    All = Burst | DotRefresh | HoldForPartyBuff | WindowDotClip,
}
