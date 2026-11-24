using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一条状态读数：把世界的"这一刻"（量谱 + 状态剩余 + 已用次数）搬进 <see cref="PriorityModel"/>，让 rollout 从真实局面出发。
/// 只装当帧可观测的量；未来的 proc 与复唱由模型自己推。
/// </summary>
internal readonly record struct PriorityModelSeed(
    long AtMs,
    int SoulVoice,
    int Repertoire,
    BardSong Song,
    long SongRemainingMs,
    int CodaCount,
    IReadOnlyList<PriorityModelSeedStatus> Statuses,
    IReadOnlyList<PriorityModelSeedUse> Uses,
    int WeaponUses);

/// <summary>单个技能已经用过的次数：鹰眼 proc 脚本按"第几发"裁决，rollout 从当前序号接着往下走才对得上世界。</summary>
internal readonly record struct PriorityModelSeedUse(uint ActionId, int Uses);

/// <summary>迁入模型的单条状态：剩余时长、层数；DoT 还要带上每跳威力（1200/1201 的每跳威力在 facts 里是常数）。</summary>
internal readonly record struct PriorityModelSeedStatus(uint StatusId, long RemainingMs, int Stacks, double DotPotency);
