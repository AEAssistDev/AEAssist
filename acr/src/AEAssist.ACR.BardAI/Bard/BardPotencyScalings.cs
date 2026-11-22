using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 分段威力：一个动作的威力不是一个常数，而是由**打出去那一刻**的状态或量谱取档。
///
/// <para>
/// 世界侧在 <c>SimulatedActionSpecs.BardPotencyScalings</c> /
/// <c>BardLinearPotencyScalings</c> 里声明同一张表
/// （`test/AEAssist4.Simulation/SimulatedActionSpec.cs`），由
/// <c>SimulatedCombatWorld.ResolvePotency</c> 逐动作取第一档成立的值。内核侧由
/// <c>BardRewardModel.DirectRewardOf</c> 经 <c>PotencyOf</c> 消费：
/// <see cref="BardActionSpec.Potency"/>（事实表里的基础档）只是**未声明档位的动作**、
/// 或档位输入读不到时的兜底，不是打分实际用的那个值。
/// 段数（<see cref="BardHitScalings"/>）、档位、自身增伤、发动率是四件正交的事，
/// 在 <c>DirectRewardOf</c> 里逐层相乘——分档动作（含 PP 这类 oGCD）同样吃全部增伤乘区。
/// </para>
/// <para>
/// <b>历史</b>：早期奖励模型只读基础档，于是绝峰箭满资源被低估 5 倍、完美音调 1 层高估 2.2 倍
/// 而 3 层低估 1.6 倍、影噬箭 / 百首龙牙箭在纷乱箭下被低估、返场余音的三尾声完全不值钱。
/// 把这张表接进 <c>DirectRewardOf</c> 之后这些偏差已消除，消费者端有断言覆盖
/// （见 <c>acr/src/AEAssist.ACR.BardAI/AGENTS.md</c> 的 L1 打分条目）。下面四例只作档位表说明。
/// </para>
/// <list type="bullet">
/// <item><description>绝峰箭（16496）按灵魂之声线性取档 20→140、每点 +7、100→700。</description></item>
/// <item><description>完美音调（7404）按诗心取档 100/220/360。</description></item>
/// <item><description>影噬箭（16494）/ 百首龙牙箭（36974）在纷乱箭下威力变 300 / 220（不是 3 段）。</description></item>
/// <item><description>返场余音（36977）按 3863 的**层数**取 700/800/1100。</description></item>
/// </list>
/// <para>
/// <b>为什么表在代码里而不是在事实表里</b>：与 <see cref="BardHitScalings"/> 同一个理由——
/// <c>facts.json</c> 的导出器只导 `Potency/RecastMs/Charges/.../ConsumedStatuses`，不含分段；
/// 把分段塞进事实表要改导出器、codegen 模板、生成产物与 `factsHash`，代价不划算。
/// 这里按"内核侧规则 + 世界侧对账"的方式写，两侧的档位表
/// 必须逐位一致。
/// </para>
/// </summary>
public static class BardPotencyScalings
{
    /// <summary>完美音调：按诗心层数取档（1/2/3 层 ⇒ 100/220/360）。</summary>
    public const int PitchPerfect = 7_404;

    /// <summary>影噬箭（AoE 形态；纷乱箭下威力变 300，不是 3 段）。</summary>
    public const int Shadowbite = 16_494;

    /// <summary>百首龙牙箭（AoE 形态；纷乱箭下威力变 220，不是 3 段）。</summary>
    public const int Ladonsbite = 36_974;

    /// <summary>返场余音：按光明神留下的尾声种类数取档（1/2/3 ⇒ 700/800/1100）。</summary>
    public const int RadiantEncore = 36_977;

    /// <summary>绝峰箭：按灵魂之声**线性**取档（20→140，每点 +7，100→700）。</summary>
    public const int ApexArrow = 16_496;

    /// <summary>纷乱箭状态 id（影噬箭 / 百首龙牙箭的档位前提）。</summary>
    public const uint BarrageStatus = 128u;

    /// <summary>返场余音档位读的状态 id（层数就是尾声种类数）。</summary>
    public const uint RadiantEncoreReadyStatus = 3_863u;

    /// <summary>绝峰箭线性档的起点与斜率（客户端说明原文：20→140、每 +1 点 +7、100→700）。</summary>
    public const int SoulVoiceBase = 20;
    public const int SoulVoicePotencyAtBase = 140;
    public const int SoulVoicePotencyPerPoint = 7;

    /// <summary>
    /// 一个动作在 <paramref name="state"/> 下的**一段**威力；没有声明档位的动作返回
    /// <paramref name="basePotency"/>（事实表里的基础档）。
    ///
    /// <para>
    /// 返回值语义与 <see cref="BardActionSpec.Potency"/> 相同（"一段"的威力），调用方仍要乘
    /// <see cref="BardHitScalings.HitsOf"/> 的段数——两者正交：档位决定"一段值多少"，
    /// 段数决定"打几段"。
    /// </para>
    /// <para>
    /// <b>读不到就退回基础档，不返回 NaN。</b>档位的输入（诗心 / 灵魂之声 / 状态层数）在
    /// 投影里都是"读不到则未知"，但"未知"在这里**不等于**"值为 0"会给奖励 NaN 传染整条
    /// 路径；奖励模型对真正未知的量有明确的 NaN 纪律（见 <c>BardRewardModel</c> 的注释），
    /// 而档位是一个**下界近似**：退回基础档至少不会让一发动作变成"无价值"。
    /// 这个取舍的判据是"未声明档位的动作恒等于基础档"。
    /// </para>
    /// </summary>
    public static float PotencyOf(in PlannerState state, int actionId, float basePotency)
    {
        switch (actionId)
        {
            case PitchPerfect:
            {
                // 诗心层数：1/2/3 层 ⇒ 100/220/360，**从高到低**判（与世界的"取第一档成立"一致）。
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

            case Ladonsbite:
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
