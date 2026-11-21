namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 状态表策略在一条车道上的接受记账：被问到多少格、按表打出多少、桶缺失多少、桶有但候选里没有多少。
///
/// <para>
/// 与 <see cref="PriorityPlanLaneStats"/> 的区别是这里没有"过期"——状态表不看时刻，
/// 只回答"这个桶在求解轨迹里打的是什么"，所以错位这一类失效在形态上就不存在。
/// </para>
/// </summary>
internal sealed class PriorityStateLaneStats
{
    /// <summary>表里给出的第一个可行动作被采纳的次数。</summary>
    public int Accepted { get; set; }

    /// <summary>当前状态桶不在表里的次数（轨迹没走过这个桶）。</summary>
    public int NoBucket { get; set; }

    /// <summary>桶在表里，但它列出的动作一条都不在当帧候选里的次数。</summary>
    public int NoCandidate { get; set; }

    /// <summary>表里显式要求这一拍扣住（空的裁决不是"没学过"）的次数。</summary>
    public int Held { get; set; }

    /// <summary>被问到的格子数（= 采纳 + 桶缺失 + 候选不匹配）。</summary>
    public int Waits => Accepted + NoBucket + NoCandidate + Held;

    /// <summary>接受率：按表打出的占比。</summary>
    public double Acceptance => Waits == 0 ? 0 : (double)Accepted / Waits;
}
