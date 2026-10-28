using AEAssist.ACR.Shared.Planning;

namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **优势数据集**：一份带产物头的优势样本集合，落盘前必须能被版本校验拒载。
///
/// <para>
/// 它是 P4 第 2 条"保存版本测试"的载体。动机是一条真实的失败模式：优势标签由
/// **某一版**教师与内核产出（<c>facts</c> / <c>mechanics</c> / <c>model</c> / <c>policy</c> 四个哈希），
/// 而训练读到的可能是**另一版**。两者不一致时训练不会报错——它只会学到一套过时的口径，
/// 而读数（损失、R²）看起来完全正常。
/// </para>
/// <para>
/// 所以装载**只有一个**入口：<see cref="Load"/>。它先校验 <see cref="PlannerArtifactHeader"/>，
/// 任何哈希或版本不匹配都抛 <see cref="InvalidDataException"/>，绝不"尽量装载"。
/// 这与本仓既有的产物纪律一致（CLI 的约定 3：
/// "产物拒绝哈希不匹配：schema / version / factsHash / 产物 hash 全对才装载"）。
/// </para>
/// <para>
/// <b>它自己不计算哈希。</b> 头的构造在 <see cref="PlannerArtifactHeader.Create"/> 里，
/// 哈希内容由调用方按世界事实算好后传入；本类型只负责"**拿到的头必须与期望的头逐字段相同**"。
/// 两件事分开的理由：算哈希要认识世界，而装载只该认识产物。
/// </para>
/// </summary>
public sealed class PlanAdvantageDataset
{
    /// <summary>产物头（schema + 版本 + 四个哈希）。</summary>
    public PlannerArtifactHeader Header { get; }

    /// <summary>样本（只读）。</summary>
    public ReadOnlyMemory<PlanAdvantageLabel> Labels { get; }

    /// <summary>
    /// 构造一份数据集。**私有**：装载只能走 <see cref="Load"/>，否则版本门可被绕过。
    ///
    /// <para>
    /// 这里踩过一次：第一版是 `public`，于是 `new PlanAdvantageDataset(任意的头, 任意样本)`
    /// 完全跳过了头校验——而类文档与提交信息都写着"装载只有一个入口"。
    /// **文档说的是意图，可见性才是事实**；两者不一致时只有事实被强制。
    /// 改成私有后，"唯一入口"这句话在**编译期**成立，而不是靠约定。
    /// </para>
    /// </summary>
    private PlanAdvantageDataset(PlannerArtifactHeader header, ReadOnlyMemory<PlanAdvantageLabel> labels)
    {
        Header = header;
        Labels = labels;
    }

    /// <summary>样本条数。</summary>
    public int Count => Labels.Length;

    /// <summary>
    /// **装载的唯一入口**：头不匹配就拒载。
    ///
    /// <para>
    /// 判据用 <see cref="PlannerArtifactHeader.MatchesExactly"/>（版本 + 四个哈希一起比），
    /// 不是自己逐个字段比——那样每加一个哈希就要在两处同步，漏一次就多一条静默通道。
    /// </para>
    /// </summary>
    /// <param name="header">产物自带的头。</param>
    /// <param name="expected">调用方期望的头（来自当前的 facts/mechanics/model/policy）。</param>
    /// <param name="labels">样本。</param>
    /// <exception cref="InvalidDataException">头与期望不一致。</exception>
    public static PlanAdvantageDataset Load(
        PlannerArtifactHeader header,
        PlannerArtifactHeader expected,
        ReadOnlyMemory<PlanAdvantageLabel> labels)
    {
        // 先各自自检：一个连自己 schema 都不合法的头，不该走到"比两个头"那一步。
        header.Validate();
        expected.Validate();

        if (!header.MatchesExactly(expected))
        {
            throw new InvalidDataException(
                $"Advantage dataset rejected: header does not match the expected one. "
                + $"artifact: {header.ToCanonicalString()}; expected: {expected.ToCanonicalString()}");
        }

        return new PlanAdvantageDataset(header, labels);
    }

    /// <summary>
    /// 这份数据集能不能当训练输入：至少一条可用样本。
    ///
    /// <para>
    /// "装载成功"与"能训练"是两件事：一份头完全正确、但**每条样本都是 `NaN` 优势**的数据集
    /// 是合法产物且完全无用。把它们压成一个布尔会让"训练集为空"看起来像"训练通过了"。
    /// </para>
    /// </summary>
    public bool HasTrainableLabels
    {
        get
        {
            for (var index = 0; index < Labels.Length; index++)
            {
                if (Labels.Span[index].IsUsable)
                    return true;
            }

            return false;
        }
    }
}
