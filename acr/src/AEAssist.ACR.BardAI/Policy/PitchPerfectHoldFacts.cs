namespace AEAssist.ACR.BardAI.Policy;

/// <summary>
/// PP 持层 gate 需要的当帧事实：诗心层数、本首歌曲剩余、GCD 剩余。
///
/// <para>
/// 三个数都是观测层已经给出的读数，这里只做搬运：gate 的判据在
/// <see cref="BardScheduler.HoldsPitchPerfect"/>，它不该知道 <c>BardState</c> 的形状；
/// 裁剪入口拿到的就是这三个数。
/// </para>
/// </summary>
/// <param name="Stacks">此刻的诗心层数（0–4）。</param>
/// <param name="SongRemainingMs">本首歌曲剩余毫秒。</param>
/// <param name="GcdRemainingMs">当前 GCD 剩余毫秒（0 = 已就绪）。</param>
public readonly record struct PitchPerfectHoldFacts(int Stacks, long SongRemainingMs, long GcdRemainingMs);
