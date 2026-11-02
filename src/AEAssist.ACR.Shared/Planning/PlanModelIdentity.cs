using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **模型产物的环境身份**：事实表哈希与机制哈希的唯一出处。
///
/// <para>
/// 这两个哈希决定一份 <see cref="PlanModelBundle"/> 能不能装进这一版代码。它们曾经有**两份**
/// 互不相同的算法同时存在于同一棵树里：生成器写进 <c>GeneratedFacts.FactsHash</c> 的一份，
/// 与 CLI 自己按动作表拼串算的一份。后果不是"算错了"，而是**装载判据永远无法成立**——
/// 运行时手里只有 <c>GeneratedFacts.FactsHash</c>，拿它去比一份用另一套算法算出来的 `factsHash`，
/// 结果恒为不匹配；于是要么把校验注释掉，要么让产物永远装不进去。两种结局都等于没有校验。
/// 实测那两个值确实不同：bundled `factsHash` 是 <c>a3a4d9b2…</c>，
/// 而 <c>GeneratedFacts.FactsHash</c> 是 <c>a1fba106…</c>。
/// </para>
/// <para>
/// 所以这里把算法收成**一处**，CLI、训练器、装载侧都调这里。判据是：
/// 同一份代码在任何宿主上算出同一对字符串；换一张事实表或一套机制，两个字符串都变。
/// </para>
/// </summary>
public static class PlanModelIdentity
{
    /// <summary>
    /// 事实表哈希：**直接取生成器写进事实表的那个值**，不在这里另算一遍。
    ///
    /// <para>
    /// 这一条是刻意的：事实表是生成产物，只有生成器知道它自己覆盖了什么；在这里按动作表
    /// 重新拼串只会得到"看起来像事实哈希"的第二个值。复核口径见
    /// <c>test/AEAssist4.CombatRoutine.Tests/Bard/MechanicsProfileManifestTests.cs</c>，
    /// 它要求 profile 的 `factsHash` 等于这个常量。
    /// </para>
    /// </summary>
    public static string FactsHash => GeneratedFacts.FactsHash;

    /// <summary>
    /// 机制哈希：定视界下起手状态的量谱与资源读数。
    ///
    /// <para>
    /// 取"起点状态里那些由机制决定、又不随战斗进程变化的量"：GCD 时长、生命、魔力、量谱槽数。
    /// 机制改了（例如 GCD 从 2 500 变成 2 400、量谱多一格），这个串就会变；
    /// 只改动作威力或收益权重则不变——那些属于模型内容，不进环境身份。
    /// </para>
    /// <para>
    /// 参数是状态而不是内核：起点状态的形状是内核的实现细节，而"拿哪几个量做身份"是本类型的判断。
    /// 调用方拿 <c>kernel.CreateStart()</c> 交进来即可，**不要**在调用侧各写一份拼串。
    /// </para>
    /// </summary>
    public static string MechanicsHashOf(in PlannerState state)
    {
        var builder = new System.Text.StringBuilder(capacity: 96);
        builder.Append("gcd=").Append(state.GcdDurationMs)
            .Append(";hp=").Append(state.Hp)
            .Append(";mp=").Append(state.Mp)
            .Append(";gauges=").Append(state.GaugeSlotCount);
        return Sha256(builder.ToString());
    }

    /// <summary>
    /// 当前这一版代码认为"什么算对"的装载环境。
    ///
    /// <para>
    /// 运行时的初始化校验用这一个入口；**不要**在包的启动路径上手写
    /// <c>new PlanModelLoadEnvironment(某哈希, 某哈希)</c>，那正是两套算法能重新长出来的缝。
    /// </para>
    /// </summary>
    public static PlanModelLoadEnvironment Environment(in PlannerState startState) =>
        new(FactsHash, MechanicsHashOf(in startState));

    /// <summary>小写十六进制的 SHA-256；用于本类型内部的机制哈希。</summary>
    internal static string Sha256(string value) =>
        Convert.ToHexStringLower(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
}
