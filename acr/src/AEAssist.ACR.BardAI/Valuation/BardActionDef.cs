using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Valuation;

/// <summary>
/// 一个候选动作的静态事实。**只放不随战斗变化的量**（id / 种类 / 复唱 / 基础威力 / 标签）；
/// 随帧变化的量（剩余 CD、层数、DoT 剩余）全部由 <see cref="BardObservation"/> 现算。
/// </summary>
public readonly record struct BardActionDef(
    BardAction Id,
    ActionCatalogKey Key,
    // 规范动作 id（100 级形态；不做替换解析）。
    uint CanonicalId,
    ActionKind Kind,
    ActionTargetCompatibility Target,
    // 单次复唱毫秒（GCD 用 2500 基准，训练器会按世界实际值另算）。
    float RecastMs,
    byte MaxCharges,
    // 基础威力（无 proc / 无资源时的口径，只给特征当先验）。
    float BasePotency,
    BardActionTag Tags);

/// <summary>动作标签：策略用它判断"这一发吃的是哪一类资源/机制"。</summary>
[Flags]
public enum BardActionTag : ushort
{
    None = 0,
    Gcd = 1,
    Ogcd = 2,
    /// <summary>施加 DoT（毒/风）。</summary>
    Dot = 4,
    /// <summary>一次刷新两条 DoT（伶牙俐齿）。</summary>
    DotRefresh = 8,
    Aoe = 16,
    Song = 32,
    BurstBuff = 64,
    Defensive = 128,
    Proc = 256,
    /// <summary>爆发窗口的开关（猛者/战斗之声/光明神/纷乱箭）。</summary>
    BurstCooldown = 512,
}

