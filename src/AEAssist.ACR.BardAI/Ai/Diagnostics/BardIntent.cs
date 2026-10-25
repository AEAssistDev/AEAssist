namespace AEAssist.ACR.BardAI.Ai;

/// <summary>意图标签：只进 trace / 报告，不参与打分（第一层决策已由搜索接管）。顺序只用于稳定输出，追加落在末尾。</summary>
public enum BardIntent : byte
{
    /// <summary>填充：没有爆发窗口、DoT 也不需要处理时，把 GCD 用价值最高的技能填满。</summary>
    Filler,
    /// <summary>维持：补 DoT / 刷伶牙俐齿 / 补歌，优先级高于一般填充。</summary>
    Maintain,
    /// <summary>爆发：猛者/战斗之声/光明神/纷乱箭窗口内，优先把爆发资源与 proc 打出去。</summary>
    Burst,
    /// <summary>防御：Boss 读条/队友低血/自身低血时，先处理减伤、驱散与自保。</summary>
    Defend,
}
