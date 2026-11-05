using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 只读的逐行观察钩子：只记下世界引用，供续跑结束后读取期望伤害账。不改任何状态。
/// 世界在 <see cref="DirectWorldReplay.Run"/> 返回后仍是有效对象（尾段推进已完成），读它的账即是整场结果。
/// </summary>
internal sealed class LearnedCeilingWorldCapture : IReplayRowObserver
{
    /// <summary>第一次被观察到的世界；没有任何可执行行时为 null。</summary>
    public SimulatedCombatWorld? World { get; private set; }

    /// <summary>记下世界引用（同一场重放里世界对象不变，记一次即可）。</summary>
    public void BeforeRow(SimulatedCombatWorld world, FflogsReferenceSequence.ActionRow row)
    {
        World ??= world;
    }
}
