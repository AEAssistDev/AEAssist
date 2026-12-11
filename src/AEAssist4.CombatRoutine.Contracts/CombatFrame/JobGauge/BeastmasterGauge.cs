namespace AEAssist4.CombatRoutine.Contracts;

// 驯兽师量谱相关纯值枚举与快照。

/// <summary>驯兽师兽心技属性（Affinity）。</summary>
public enum BeastmasterAffinity : byte
{
    /// <summary>无。</summary>
    None = 0,
    /// <summary>翔属性（Volant）。</summary>
    Volant = 1,
    /// <summary>猛属性（Rampant）。</summary>
    Rampant = 2,
    /// <summary>坚属性（Durant）。</summary>
    Durant = 3,
    /// <summary>魔属性（Eldritch）。</summary>
    Eldritch = 4,
    /// <summary>阳属性（Sunstrider）。</summary>
    Sunstrider = 5,
    /// <summary>月属性（Moonstalker）。</summary>
    Moonstalker = 6
}

/// <summary>驯兽师量谱内容。</summary>
public readonly record struct BeastmasterGauge(
    // 主人技力（TPGauge，0-100）。
    byte TpGauge,
    // 魔兽技力（PetTPGauge，0-100）。
    byte PetTpGauge,
    // 上次魔兽技能消耗时的魔兽技力快照（PetTPAtLastUse）。
    byte PetTpAtLastUse,
    // 当前激活的兽笛编号（ActiveBattlehorn，0=无，1..3=一至三号兽笛）。
    byte ActiveBattlehorn,
    // 兽心技连击状态（InstinctualComboState）。
    byte InstinctualComboState,
    // 当前兽心技属性（CurrentAffinity）。
    BeastmasterAffinity CurrentAffinity,
    // 连击计数（ChainCount）。
    byte ChainCount,
    // 同调状态原始字节（KinshipState：低4位为兽笛，高4位为博物学分类）。
    byte KinshipState,
    // 本能之心原始字节（InstinctState：低2位为自然/兽灵之心，第2-3位为御兽之心）。
    byte InstinctState)
{
    /// <summary>同调状态的兽笛编号（KinshipBattlehorn，低 4 位）。</summary>
    public byte KinshipBattlehorn => (byte)(KinshipState & 0x0F);

    /// <summary>同调魔兽的博物学分类（KinshipClassification，高 4 位）。</summary>
    public byte KinshipClassification => (byte)((KinshipState >> 4) & 0x0F);

    /// <summary>兽灵之心层数（NaturalInstinct，bit 0..1）。</summary>
    public byte NaturalInstinct => (byte)(InstinctState & 0x03);

    /// <summary>御兽之心层数（MasteredInstinct，bit 2..3）。</summary>
    public byte MasteredInstinct => (byte)((InstinctState >> 2) & 0x03);
}
