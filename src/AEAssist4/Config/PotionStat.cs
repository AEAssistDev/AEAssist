namespace AEAssist4.Config;

/// <summary>
/// 爆发药强化的主属性。枚举值**就是**游戏 ItemFood.Params[0].BaseParam.RowId，
/// 所以从物品表读出属性编号后可以直接强转，不需要再维护一张对照表。
/// 只收录四种会出现在爆发药上的进攻属性；Vitality / Piety 一类不算爆发药，读到时会被过滤掉。
/// </summary>
public enum PotionStat : byte
{
    /// <summary>力量（BaseParam RowId = 1）。</summary>
    Strength = 1,
    /// <summary>敏捷（BaseParam RowId = 2）。</summary>
    Dexterity = 2,
    /// <summary>智力（BaseParam RowId = 4）。</summary>
    Intelligence = 4,
    /// <summary>意力（BaseParam RowId = 5）。</summary>
    Mind = 5
}
