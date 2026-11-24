namespace AEAssist.ACR.BardAI.Policy;

/// <summary>
/// 策略的标量面：只有排班机制本身的三个执行面容差。职业事实归 <c>BardJobFacts</c>，
/// 排班项归 <see cref="SchedulePlan"/>，逐拍「打哪个」归收益算术。
/// 没有消费者的字段不许存在——占位不产生行为变化，却会被当成第二权威源。
/// </summary>
public sealed record BardPolicyParameters
{
    /// <summary>出厂参数。</summary>
    public static readonly BardPolicyParameters Default = new();

    /// <summary>
    /// 切歌的织入余量（毫秒）：歌是 oGCD，切出点要留出本 GCD 后半段的位置；
    /// 太小会把切出点推到下一个 GCD 边界，段长随之改变。
    /// </summary>
    public long SongCutWeaveLeadMs { get; init; } = 800;

    /// <summary>
    /// 排班项过期多久就跳过它（毫秒）：到期仍不合法（同拍已交过、复唱没转好）时等这么久后跳过，
    /// 让后面的项照常排出去。取值 = 两个 GCD 格：周期锚点取自歌轴起点，开关的复唱从上一圈实际交出
    /// 那刻起转，两者最多差一个起手前置，再小就会把「复唱还差 2 秒」误判成这一轮不交。
    /// </summary>
    public long BurstStepSkipGraceMs { get; init; } = 5_000;

    /// <summary>
    /// 切歌被复唱按住时多久再问一次（毫秒），取 1 000：必须是正数（否则搁置段数越过
    /// <c>NoteSkippedSongFloor</c>）且短于最短 GCD 间隔（否则重问被推过一格，白丢一次切点）。
    /// 与 <see cref="BurstStepSkipGraceMs"/> 语义不同：歌轴被按住时挡掉的是整条歌轴，不是丢一件 oGCD。
    /// </summary>
    public long SongCutRetryMs { get; init; } = 1_000;
}
