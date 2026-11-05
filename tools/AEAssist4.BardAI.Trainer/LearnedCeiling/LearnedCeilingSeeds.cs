using AEAssist4.BardAI.Trainer.Learned;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P0.5 天花板的 CRN 种子派生：同一 (基础种子, 参考集序号, parse 排名, 决策位, 续跑序号) 永远得到同一个世界种子。
/// 候选共享同一组种子（同一状态内 CRN 成立），不同状态之间互不相关。决策位 −1 = parse 级参考，−2 = 随机帧抽取用。
/// 不用 System.Random：派生走 <see cref="LearnedScenarioRandom"/> 的 SplitMix64 + xorshift64*。
/// </summary>
internal static class LearnedCeilingSeeds
{
    /// <summary>派生一个世界种子。</summary>
    public static ulong For(ulong baseSeed, int setIndex, int rank, int gcdIndex, int seedIndex)
    {
        unchecked
        {
            var key = baseSeed;
            key ^= (ulong)(uint)setIndex * 0x9E37_79B9_7F4A_7C15UL;
            key ^= (ulong)(uint)rank * 0xC2B2_AE3D_27D4_EB4FUL;
            // +2 把 −2 / −1 两个保留位置也映射成非负，避免与真实决策位冲突。
            key ^= (ulong)(uint)(gcdIndex + 2) * 0x1656_67B1_9E37_79F9UL;
            key ^= (ulong)(uint)seedIndex * 0x94D0_49BB_1331_11EBUL;
            return new LearnedScenarioRandom(key).NextU64();
        }
    }
}
