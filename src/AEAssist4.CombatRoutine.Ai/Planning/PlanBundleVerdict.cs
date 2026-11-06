namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// **模型装载被拒绝的原因**。做成多档而不是一个 `bool`，因为**处置方向不同**：
/// 哈希不符要重新导出；形状不符要重新训练；黄金向量不符说明两份前向不是同一条（**代码缺陷**，
/// 不是数据问题）；归一统计坏了要重新算统计；上下界不符说明输入侧给了模型没见过的东西。
///
/// <para>
/// 契约要求："初始化只做必要的格式、维度、版本/特征、hash 和有限值检查。
/// 用一组参数化测试覆盖损坏或不兼容产物，统一预期为'报错，ACR 不启动'。
/// 不为每种错误设计恢复分支。"
/// </para>
/// <para>
/// <b>所以本枚举的每一档都只有一条正确反应：不装载。</b> 分档不是为了"恢复"，
/// 是为了让拒绝理由能指出该做什么——一个只说"被拒绝"的装载器无法被处置。
/// </para>
/// </summary>
public enum PlanBundleRejection : byte
{
    /// <summary>接受。</summary>
    None = 0,

    /// <summary>版本 / schema 不是这一版知道的。</summary>
    Version = 1,

    /// <summary>形状不符：权重条数与拓扑不符、特征宽不符、向量长度不符。</summary>
    Shape = 2,

    /// <summary>含非有限值（NaN / Infinity）。</summary>
    NonFinite = 3,

    /// <summary>绑定的事实表 / 机制哈希与当前环境不符。</summary>
    EnvironmentMismatch = 4,

    /// <summary>没有黄金向量，或缺少必需的类别（缺值 / 饱和）。</summary>
    GoldenMissing = 5,

    /// <summary>黄金向量对不上：**两份前向不是同一条**。</summary>
    GoldenMismatch = 6,

    /// <summary>归一统计不合法（尺度非正或非有限）。</summary>
    Normalization = 7,

    /// <summary>输入超出模型声明的上下界。</summary>
    InputOutOfBounds = 8,

    /// <summary>内容哈希与外部钉住的不符。</summary>
    HashMismatch = 9
}

/// <summary>
/// **装载结论**：接受，或一个带可读理由的拒绝。
///
/// <para>
/// 它是 <see cref="PlanDeploymentGate"/> 的姊妹类型，但职责不同：部署门回答
/// "这个产物**该不该**上线"（质量门 + 环境），本类型回答"这个文件**能不能**被读成一份模型"
/// （格式 + 形状 + 有限性 + 黄金对账）。两件事分开是因为它们的失败面完全不同：
/// 一个格式完全正确、黄金向量全对的模型仍然可能质量不过关；而一个质量很好的模型
/// 传过来时被截断了一半字节，是装载问题。
/// </para>
/// <para>
/// <b>装载失败必须是抛，不是返回这个结构。</b> 返回一个"可被忽略的拒绝值"在实践中
/// 就是"尽力而为地读下去"。本结构只在**需要把拒绝理由传出去同时保持控制流**的地方用
/// （例如参数化测试逐条核对拒载原因）。生产装载入口 <see cref="PlanModelBundleLoader.Load"/>
/// 直接抛。
/// </para>
/// </summary>
public readonly record struct PlanBundleVerdict(PlanBundleRejection Rejection, string? Detail)
{
    /// <summary>接受。</summary>
    public static PlanBundleVerdict Accepted { get; } = new(PlanBundleRejection.None, null);

    /// <summary>是不是接受。</summary>
    public bool IsAccepted => Rejection == PlanBundleRejection.None;

    /// <summary>一行可读描述（不含中文）。接受时返回 <c>"accepted"</c>。</summary>
    public string Describe() => IsAccepted
        ? "accepted"
        : string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{Rejection}: {Detail ?? "<no detail>"}");

    /// <summary>拒绝时抛；接受时什么都不做。装载入口的最后一个动作。</summary>
    /// <exception cref="InvalidDataException">拒绝。</exception>
    public void ThrowIfRejected()
    {
        if (!IsAccepted)
            throw new InvalidDataException($"Plan model bundle rejected ({Describe()}).");
    }
}
