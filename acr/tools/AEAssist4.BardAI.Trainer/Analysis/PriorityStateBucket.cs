using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 求解器与回放共用的一层"可观测状态桶"：把连续的量谱压成几个格，让同一条决策键能在两边对得上。
///
/// <para>
/// 键只有五项，都是**世界与模型都能直接读到**的量：当前战歌、灵魂之声档、诗心档、proc 有没有、两条 DoT 各自的剩余档。
/// DoT 档分成「还长」「过半」「该补了」三档而不是"健康/不健康"两档：两档只能表达"要不要补"，
/// 表达不了"现在补会不会浪费"——补早了白丢一跳，补晚了断档，这一格必须看得见。
/// </para>
/// <para>
/// 这是给 S3 蒸馏用的形态：<see cref="Key"/> 就是"状态桶 → 动作优先级"表里那一行的键。
/// </para>
/// </summary>
internal readonly record struct PriorityStateBucket(BardSong Song, int SoulVoiceTier, int RepertoireTier, bool Proc, int DotTier)
{
    /// <summary>DoT 剩余低于这么多就算"该补了"（与铁颚箭的提前量对齐）。</summary>
    public const long DotHealthyMs = 10_000;

    /// <summary>DoT 剩余还有这么多就算"还长"；介于两者之间是"过半"。</summary>
    public const long DotFreshMs = 20_000;

    /// <summary>灵魂之声档的下界（与绝峰箭的 20 门槛、爆破箭窗口的 80 对齐）。</summary>
    public static int SoulVoiceTierOf(int soulVoice) => soulVoice >= 80 ? 2 : soulVoice >= 20 ? 1 : 0;

    /// <summary>诗心档：0 是空，1 是有（≥1），够两发的档在优先级里由动作本身表达。</summary>
    public static int RepertoireTierOf(int repertoire) => repertoire >= 1 ? 1 : 0;

    /// <summary>单条 DoT 的剩余档：0 = 还长，1 = 过半，2 = 该补了（含已经断了）。</summary>
    public static int DotRemainingTierOf(long remainingMs) =>
        remainingMs > DotFreshMs ? 0 : remainingMs > DotHealthyMs ? 1 : 2;

    /// <summary>DoT 档：0..8，`caustic * 3 + storm`。</summary>
    public static int DotTierOf(long causticRemainingMs, long stormRemainingMs) =>
        (DotRemainingTierOf(causticRemainingMs) * 3) + DotRemainingTierOf(stormRemainingMs);

    /// <summary>从可观测的五项造桶。</summary>
    public static PriorityStateBucket From(BardSong song, int soulVoice, int repertoire, bool proc, int dotTier) =>
        new(song, SoulVoiceTierOf(soulVoice), RepertoireTierOf(repertoire), proc, dotTier);

    /// <summary>桶的稳定键（表里那一行、S3 蒸馏出来的一行都用它）。</summary>
    public string Key => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"s{(int)Song}-v{SoulVoiceTier}-r{RepertoireTier}-p{(Proc ? 1 : 0)}-d{DotTier}");
}
