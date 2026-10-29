using AEAssist4.Framework.Services;

namespace AEAssist4.Simulation;

// 虚拟时钟：模拟环境的唯一时基。它的读数**只在被显式推进时**变，与渲染帧、与墙钟都无关。
//
// 它实现 IClock 而不是另开一个接口：`framework-monotonic-clock` 要求全仓只有一个"现在"，
// 模拟器把单例换成它之后，"帧时间戳从注入的 IClock 取基准"这条要求一个字都不用改。
//
// 它是全仓唯一不需要进 AEAS0008 白名单的时钟实现——本类一行取时间的 API 都没有，
// 时间是被别人送进来的（Advance），不是它自己去问的。分析器那条规则管的是后者。
internal sealed class VirtualClock : IClock
{
    private long _elapsedMs;

    public long ElapsedMs => _elapsedMs;

    // 微秒读数由毫秒推导，**刻意**保持 1ms 粒度：模拟环境要的是可复现，不是分辨率。
    // 让虚拟时钟自己走得更细，会让"同一份输入跑两遍读数不同"重新变成可能，而模拟器存在的
    // 全部意义就是那件事不发生。代价是在模拟器里做按时间截止的实验时，预算必须取毫秒整数倍，
    // 否则会被静默量化到最近的毫秒——这条写在 framework-monotonic-clock 规格里。
    public long ElapsedMicroseconds => _elapsedMs * 1_000L;

    // 推进虚拟时间并返回推进后的读数。只增不减：负的推进量说明调用方算错了时间差，
    // 当场拒绝比让世界悄悄往回走要好——回退会让 attempt 的超时、plan 的步骤预算全部失真。
    public long Advance(long deltaMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(deltaMs);
        _elapsedMs += deltaMs;
        return _elapsedMs;
    }
}
