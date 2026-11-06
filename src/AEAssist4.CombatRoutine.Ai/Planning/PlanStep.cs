namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 方案里的一步：**动作步骤**或**推进步骤**，两者是不同的东西，不能互相顶替。
///
/// <para>
/// 为什么不统一记成 <see cref="PlanAction"/>：搜索里有两条边。一条是"选一个动作"——
/// 包括 <see cref="PlanActionKind.Wait"/>，它是候选域里的一等动作，必须过
/// <see cref="IPlanningKernel.IsLegal"/>；另一条是"时间跨到下一个机制边界"，
/// 它在 <see cref="PlanConstraintKind.ActionLock"/> 窗口内是**唯一**的出路，而窗口内连等待都是非法的。
/// 若把后者也写成 <see cref="PlanAction.Wait"/>，返回的方案里就会夹着一条内核自己判为非法的步骤——
/// 于是"最优性已证"与"零硬约束违反"这两句话不能同时为真。
/// </para>
/// <para>
/// 所以推进步骤**只携带它落到的那一刻**：它没有动作身份，不该被送进
/// <see cref="IPlanningKernel.IsLegal"/> 或 <see cref="IPlanningKernel.Apply"/>；
/// 执行方读到它时应当调用 <see cref="IPlanningKernel.AdvanceToNextEvent"/>。
/// 判别位是显式的（<see cref="IsAdvance"/> / <see cref="IsAction"/>），
/// 读错一侧会抛而不是悄悄给出一个默认动作——让错误在第一次读的时候就暴露。
/// </para>
/// <para>
/// 反过来也成立：等待额度是**调用方授权**的东西（<see cref="PlanOracleLimits.MaxWaits"/> 允许他等几次），
/// 而时间自然流过不是授权，所以推进步骤不占等待额度，它只占"总步数"这一个上限。
/// </para>
/// </summary>
public readonly record struct PlanStep
{
    // 动作步骤承载的动作；推进步骤不用它。
    private readonly PlanAction _action;
    // 推进步骤落到的时刻；动作步骤不用它。
    private readonly long _advancedToMs;

    /// <summary>动作步骤承载的动作。推进步骤读它会抛：它没有动作可读。</summary>
    public PlanAction Action
    {
        get => IsAdvance
            ? throw new InvalidOperationException("An advance step carries no action; read AdvancedToMs instead.")
            : _action;
        init => _action = value;
    }

    /// <summary>推进步骤落到的时刻。动作步骤读它会抛：它自己没有"跨到哪一刻"这件事。</summary>
    public long AdvancedToMs
    {
        get => IsAdvance
            ? _advancedToMs
            : throw new InvalidOperationException("An action step does not advance by itself; read Action instead.");
        init => _advancedToMs = value;
    }

    /// <summary>判别位：true 表示这是推进步骤（只跨时间，不是动作）。</summary>
    public bool IsAdvance { get; init; }

    /// <summary>判别位：true 表示这是动作步骤（必须过 <see cref="IPlanningKernel.IsLegal"/>）。</summary>
    public bool IsAction => !IsAdvance;

    /// <summary>
    /// 造一个动作步骤。等待动作也走这里——它是候选域里的一等动作，不是"时间自己走过"。
    /// </summary>
    public static PlanStep FromAction(in PlanAction action) => new() { Action = action };

    /// <summary>造一个推进步骤：只记"时间跨到了这一刻"。时刻必须已知，未知不能被当成 0。</summary>
    public static PlanStep Advance(long toMs)
    {
        if (!PlannerClock.IsKnown(toMs))
            throw new ArgumentOutOfRangeException(nameof(toMs), toMs, "An advance step must land on a known instant.");
        return new PlanStep { IsAdvance = true, AdvancedToMs = toMs };
    }

    /// <summary>
    /// 诊断用的短串。**必须自己写**：默认实现会去读两个互斥属性，
    /// 于是在断言失败打印方案时抛异常——那会把一条测试失败变成一个谜。
    /// </summary>
    public override string ToString() => IsAdvance
        ? $"advance({_advancedToMs})"
        : $"action({_action.ActionId},{_action.Kind})";
}
