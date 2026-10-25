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

    // 推进虚拟时间并返回推进后的读数。只增不减：负的推进量说明调用方算错了时间差，
    // 当场拒绝比让世界悄悄往回走要好——回退会让 attempt 的超时、plan 的步骤预算全部失真。
    public long Advance(long deltaMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(deltaMs);
        _elapsedMs += deltaMs;
        return _elapsedMs;
    }
}
