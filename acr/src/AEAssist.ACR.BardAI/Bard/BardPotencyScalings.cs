using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>分段威力：一个动作的威力不是一个常数，而是由打出去那一刻的状态或量谱取档。</summary>
/// <para>世界侧在 <c>BardActionTable.BardPotencyScalings</c> / <c>BardLinearPotencyScalings</c> 里声明同一张表（<c>acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs</c>），
/// 由 <c>SimulatedCombatWorld.ResolvePotency</c> 逐动作取第一档成立的值；内核侧由 <c>BardRewardModel.DirectRewardOf</c> 经 <c>PotencyOf</c> 消费，两侧的档位表必须逐位一致。</para>
/// <para><see cref="BardActionSpec.Potency"/>（事实表里的基础档）只是「未声明档位的动作」或档位输入读不到时的兜底，不是打分实际用的那个值。
/// 段数（<see cref="BardHitScalings"/>）、档位、自身增伤、发动率是四件正交的事，在 <c>DirectRewardOf</c> 里逐层相乘——分档动作（含 PP 这类 oGCD）同样吃全部增伤乘区。</para>
/// <para>四例：绝峰箭（16496）按灵魂之声线性取档 20→140、每点 +7、100→700；完美音调（7404）按诗心取档 100/220/360；
/// 影噬箭（16494）/ 广域齐射（36974）在纷乱箭下威力变 300 / 220（不是 3 段）；返场余音（36977）按 3863 的层数取 700/800/1100。</para>
/// <para>表放在代码里而不是事实表里：<c>facts.json</c> 的导出器不含分段，塞进去要改导出器、codegen 模板、生成产物与 <c>factsHash</c>，代价不划算。</para>
public static class BardPotencyScalings
{
    /// <summary>完美音调：按诗心层数取档（1/2/3 层 ⇒ 100/220/360）。</summary>
    public const int PitchPerfect = (int)BardActionIds.PitchPerfect;

    /// <summary>影噬箭（72 级以上 AoE proc 形态；纷乱箭下威力变 300，不是 3 段）。</summary>
    public const int Shadowbite = (int)BardActionIds.Shadowbite;

    /// <summary>广域齐射（72 级以下 AoE proc 形态；纷乱箭下威力变 220，不是 3 段）。</summary>
    public const int WideVolley = (int)BardActionIds.WideVolley;

    /// <summary>返场余音：按光明神留下的尾声种类数取档（1/2/3 ⇒ 700/800/1100）。</summary>
    public const int RadiantEncore = (int)BardActionIds.RadiantEncore;

    /// <summary>绝峰箭：按灵魂之声线性取档（20→140，每点 +7，100→700）。</summary>
    public const int ApexArrow = (int)BardActionIds.ApexArrow;

    /// <summary>纷乱箭状态 id（影噬箭 / 广域齐射的档位前提）。</summary>
    public const uint BarrageStatus = BardJobStatusIds.Barrage;

    /// <summary>返场余音档位读的状态 id（层数就是尾声种类数）。</summary>
    public const uint RadiantEncoreReadyStatus = BardJobStatusIds.RadiantEncoreReady;

    /// <summary>绝峰箭线性档的起点与斜率（客户端说明原文：20→140、每 +1 点 +7、100→700）。</summary>
    public const int SoulVoiceBase = 20;
    public const int SoulVoicePotencyAtBase = 140;
    public const int SoulVoicePotencyPerPoint = 7;

    /// <summary>一个动作在 <paramref name="state"/> 下的一段威力；没有声明档位的动作返回 <paramref name="basePotency"/>（事实表里的基础档）。</summary>
    /// <para>返回值语义与 <see cref="BardActionSpec.Potency"/> 相同（「一段」的威力），调用方仍要乘 <see cref="BardHitScalings.HitsOf"/> 的段数——两者正交：档位决定「一段值多少」，段数决定「打几段」。</para>
    /// <para>读不到就退回基础档，不返回 NaN：档位是下界近似，退回基础档至少不会让一发动作变成「无价值」，也不会让 NaN 传染整条奖励路径。</para>
    public static float PotencyOf(in PlannerState state, int actionId, float basePotency)
    {
        switch (actionId)
        {
            case PitchPerfect:
            {
                // 诗心层数：1/2/3 层 ⇒ 100/220/360，从高到低判（与世界的「取第一档成立」一致）。
                var stacks = BardMechanics.GaugeOf(in state, PlanGaugeField.Repertoire);
                if (stacks <= 0)
                    return basePotency;
                return stacks >= 3 ? 360f : stacks == 2 ? 220f : 100f;
            }

            case RadiantEncore:
            {
                var index = BardMechanics.IndexOfSelfStatus(in state, RadiantEncoreReadyStatus);
                if (index < 0)
                    return basePotency;
                var stacks = state.SelfStatuses[index].Stacks;
                if (stacks <= 0)
                    return basePotency;
                return stacks >= 3 ? 1_100f : stacks == 2 ? 800f : 700f;
            }

            case Shadowbite:
                return BardMechanics.IndexOfSelfStatus(in state, BarrageStatus) >= 0 ? 300f : basePotency;

            case WideVolley:
                return BardMechanics.IndexOfSelfStatus(in state, BarrageStatus) >= 0 ? 220f : basePotency;

            case ApexArrow:
            {
                var soulVoice = BardMechanics.GaugeOf(in state, PlanGaugeField.SoulVoice);
                if (soulVoice < SoulVoiceBase)
                    return basePotency;
                return SoulVoicePotencyAtBase + (SoulVoicePotencyPerPoint * (soulVoice - SoulVoiceBase));
            }

            default:
                return basePotency;
        }
    }
}
