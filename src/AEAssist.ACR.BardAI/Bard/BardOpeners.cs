using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Ai;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 诗人**起手（opener）序列的唯一一份数据**：`BardAI` 包的 `BardAiPlans` 把它翻译成 plan 步骤。
///
/// <para>
/// 100 级的固定形状与 FFLogs top-20 对齐（`artifacts/fflogs/reference-101`，20 份 top-aDPS 序列）：
/// 倒计时预铺狂风蚀箭 → 第 1 个 GCD 唱放浪神 → DoT2 那拍开猛者 → 第 3 个 GCD 开战斗之声 + 光明神 →
/// 紧接的一拍插九天连箭 → 然后才是返场余音。top-20 的第一发九天落在开怪后 **8.2–9.3 秒**
/// （中位数 8.9），其中 17/20 在猛者 + 战斗之声 + 光明神三件之后、返场余音之前。
/// </para>
///
/// <para>
/// **为什么九天要早、而且不能排在返场余音后面**：九天连箭会立即给一次诗心（放浪神 = 一层完美音调，
/// 期望约 100 威力；诗心还带 5 点灵魂之声），所以它的期望不是 260，而是 `260 × 当前增伤 + 诗心`；
/// 它同时是 15 秒复唱，晚 4 秒等于把之后每一发九天的相位整体后移，第二发就会掉出开场爆发窗。
/// 返场余音要等光明神（3863）落地，把九天排在它后面会**连坐**：真机 2026-10-25 的 3G100 里
/// 光明神被插槽挡住 → 返场余音等资源 → 策略插了两拍 → 第一发九天拖到 12.7 秒。
/// 现在九天自己占一拍 GCD 的插槽（填充一击），不依赖光明神。
/// </para>
///
/// <para>
/// **同一个 GCD 里的两发 oGCD：第一发 `Asap`、第二发 `SecondHalf`**。两发都写 `SecondHalf` 时，
/// 第二发要等第一发的 600 ms 动画锁 + 本 GCD 只剩不到一个插槽预算，调度器按"从此刻起还能插几发"
/// 判 0（真机 2026-10-25：战斗之声后面光明神被 window-blocked 1 秒后 Skip）。
/// </para>
///
/// <para>
/// 谱系：这六段来自 Wotou（`G:\Work\3rd-acr\Wotou\Bard\Opener\`）的 2G/3G/3G7080/5G70/FR 五套，
/// 加上本仓自己拆出来的 1G100（把四件爆发压进更少的 GCD 拍）。命名沿用"第几个 GCD 起爆发"的口径：
///   * `2g100` —— 第 2 个 GCD 进爆发（DoT2 那拍带战斗之声 + 光明神，下一拍猛者）；
///   * `3g100` —— 第 3 个 GCD 进爆发（DoT2 那拍带猛者，下一拍战斗之声 + 光明神）；
///   * `fr100` —— 开场药 + 九天连箭的"快开"版（药水在倒计时 1 秒时喝，九天提前到 buff 之前）；
///   * `3g7080` / `5g70` —— 70/80 级没有光明神与返场余音，序列里不出现它们；
///   * `1g100` —— 最少 GCD 的压缩版。
/// </para>
///
/// <para>
/// **动作只写 catalog key 字符串**：plan 的目录由调用方给，key 是同一套（`stormbite`、`battle-voice`…）。
/// **这里只写 100 级规范 key**：AI 包的 catalog 不声明替换源（`windbite`/`venomous-bite`），写了它只会
/// 在第一步 `Abort(LiveValidation)`；70/80 级的 key 由 70/80 那两套自己的规范名给出。
/// </para>
/// </summary>
internal static class BardOpeners
{
    // 六套序列里的 `heartbreak-shot` 都显式 `Skip`：它排在第一个 GCD 之后的第二/第三插，
    // 起手 GCD 的 600ms 动画锁会把那一格挤到只剩一个插槽；`Retry` 在 1 秒预算里耗尽后
    // `Abort` 整段起手（2026-10-19：`StepTimedOut` 停在 `03.heartbreak-shot`，后面 RS/BV/RF/Encore 全丢）。
    // 跳过只损失一发 180 威力，序列继续。

    // plan key（也是设置里 `opener` 选项的取值）。
    public const string OneG100 = "opener.1g100";
    public const string TwoG100 = "opener.2g100";
    public const string ThreeG100 = "opener.3g100";
    public const string ThreeG7080 = "opener.3g7080";
    public const string FiveG70 = "opener.5g70";
    public const string Fr100 = "opener.fr100";

    /// <summary>缺省起手：3G100（Wotou 的 3G 就是它的默认选择）。</summary>
    public const string Default = ThreeG100;

    /// <summary>全部内置起手，声明序即设置页里的显示序。</summary>
    public static readonly IReadOnlyList<string> All =
    [
        OneG100,
        TwoG100,
        ThreeG100,
        ThreeG7080,
        FiveG70,
        Fr100
    ];

    // 用 key 构造动作（字符串相等即同一个动作；plan 的目录由调用方给）。
    private static ActionCatalogKey Key(string key) => new(key);

    /// <summary>设置项取值（`2g100` / `3g100` / `fr100` …）→ plan key；未知值报 null。</summary>
    /// <remarks>
    /// 设置里存的是**短名**而不是 plan key：短名是玩家在面板上看到的那几个字（"2G100"），
    /// plan key 是 `opener.2g100`。两边的映射只写这一处。
    /// </remarks>
    public static string? KeyForSetting(string? value) => value switch
    {
        "1g100" => OneG100,
        "2g100" => TwoG100,
        "3g100" => ThreeG100,
        "3g7080" => ThreeG7080,
        "5g70" => FiveG70,
        "fr100" => Fr100,
        _ => null
    };

    /// <summary>取一段起手序列；未知 key 报 null（调用方决定回退到 <see cref="Default"/>）。</summary>
    public static SequenceStep[]? Sequence(string openerKey) => openerKey switch
    {
        OneG100 => OneG100Sequence(),
        TwoG100 => TwoG100Sequence(),
        ThreeG100 => ThreeG100Sequence(),
        ThreeG7080 => ThreeG7080Sequence(),
        FiveG70 => FiveG70Sequence(),
        Fr100 => Fr100Sequence(),
        _ => null
    };

    // 1G100：两件爆发压进第 1 个 GCD（放浪神 + 战斗之声），光明神 + 猛者落在第 2 个 GCD。
    // 一个 GCD 只有两个插槽，三件爆发塞不进去；真机里塞第三件的结果是最后那件被 Skip。
    private static SequenceStep[] OneG100Sequence() => SequenceStep.Number(
        SequenceStep.Gcd(Key("stormbite"),        countdown: 1_500),
        SequenceStep.Ogcd(Key("wanderers-minuet")),
        SequenceStep.Ogcd(Key("battle-voice"), WeaveTiming.SecondHalf),
        SequenceStep.Gcd(Key("caustic-bite")),
        SequenceStep.Ogcd(Key("radiant-finale"), failure: PlanFailurePolicy.Skip),
        SequenceStep.Ogcd(Key("raging-strikes"), WeaveTiming.SecondHalf),
        SequenceStep.Gcd(Key("burst-shot")),
        SequenceStep.Ogcd(Key("potion")),
        SequenceStep.Ogcd(Key("heartbreak-shot"), failure: PlanFailurePolicy.Skip),
        SequenceStep.Gcd(Key("burst-shot")),
        SequenceStep.Ogcd(Key("empyreal-arrow"), failure: PlanFailurePolicy.Skip),
        SequenceStep.Gcd(Key("radiant-encore"),   failure: PlanFailurePolicy.Skip));

    // 2G100：第 2 个 GCD 开爆发（战斗之声 + 光明神），下一拍猛者。
    private static SequenceStep[] TwoG100Sequence() => SequenceStep.Number(
        SequenceStep.Gcd(Key("stormbite"),        countdown: 1_500),
        SequenceStep.Ogcd(Key("wanderers-minuet")),
        SequenceStep.Ogcd(Key("heartbreak-shot"), failure: PlanFailurePolicy.Skip),
        SequenceStep.Gcd(Key("caustic-bite")),
        SequenceStep.Ogcd(Key("battle-voice")),
        SequenceStep.Ogcd(Key("radiant-finale"), WeaveTiming.SecondHalf, failure: PlanFailurePolicy.Skip),
        SequenceStep.Gcd(Key("burst-shot")),
        SequenceStep.Ogcd(Key("potion")),
        SequenceStep.Ogcd(Key("raging-strikes"), WeaveTiming.SecondHalf),
        // 多打一拍填充：九天的插槽必须在返场余音之前，且不能占掉爆发三件的插槽。
        SequenceStep.Gcd(Key("burst-shot")),
        SequenceStep.Ogcd(Key("empyreal-arrow"), failure: PlanFailurePolicy.Skip),
        SequenceStep.Gcd(Key("radiant-encore"),   failure: PlanFailurePolicy.Skip));

    // 3G100（缺省）：第 3 个 GCD 开爆发（战斗之声 + 光明神），猛者在 DoT2 那拍。
    private static SequenceStep[] ThreeG100Sequence() => SequenceStep.Number(
        SequenceStep.Gcd(Key("stormbite"),        countdown: 1_500),
        SequenceStep.Ogcd(Key("wanderers-minuet")),
        SequenceStep.Ogcd(Key("heartbreak-shot"), failure: PlanFailurePolicy.Skip),
        SequenceStep.Gcd(Key("caustic-bite")),
        SequenceStep.Ogcd(Key("potion")),
        SequenceStep.Ogcd(Key("raging-strikes"), WeaveTiming.SecondHalf),
        SequenceStep.Gcd(Key("burst-shot")),
        SequenceStep.Ogcd(Key("battle-voice")),
        SequenceStep.Ogcd(Key("radiant-finale"), WeaveTiming.SecondHalf, failure: PlanFailurePolicy.Skip),
        // top-20 的形状：填充一拍拿九天的插槽，再打返场余音。
        SequenceStep.Gcd(Key("burst-shot")),
        SequenceStep.Ogcd(Key("empyreal-arrow"), failure: PlanFailurePolicy.Skip),
        SequenceStep.Gcd(Key("radiant-encore"),   failure: PlanFailurePolicy.Skip));

    // 3G7080：70/80 级没有光明神与返场余音。
    private static SequenceStep[] ThreeG7080Sequence() => SequenceStep.Number(
        SequenceStep.Gcd(Key("stormbite"),        countdown: 1_500),
        SequenceStep.Ogcd(Key("wanderers-minuet")),
        SequenceStep.Ogcd(Key("potion")),
        SequenceStep.Gcd(Key("caustic-bite")),
        SequenceStep.Ogcd(Key("empyreal-arrow"), failure: PlanFailurePolicy.Skip),
        SequenceStep.Ogcd(Key("heartbreak-shot"), failure: PlanFailurePolicy.Skip),
        SequenceStep.Gcd(Key("burst-shot")),
        SequenceStep.Ogcd(Key("battle-voice")),
        SequenceStep.Ogcd(Key("raging-strikes"), WeaveTiming.SecondHalf),
        SequenceStep.Gcd(Key("burst-shot")));

    // 5G70：把爆发压到第 5 个 GCD；只有战斗之声与猛者。
    private static SequenceStep[] FiveG70Sequence() => SequenceStep.Number(
        SequenceStep.Gcd(Key("stormbite"),        countdown: 1_500),
        SequenceStep.Ogcd(Key("wanderers-minuet")),
        SequenceStep.Gcd(Key("caustic-bite")),
        SequenceStep.Ogcd(Key("empyreal-arrow"), failure: PlanFailurePolicy.Skip),
        SequenceStep.Ogcd(Key("heartbreak-shot"), failure: PlanFailurePolicy.Skip),
        SequenceStep.Gcd(Key("burst-shot")),
        SequenceStep.Ogcd(Key("potion")),
        SequenceStep.Gcd(Key("burst-shot")),
        SequenceStep.Gcd(Key("burst-shot")),
        SequenceStep.Ogcd(Key("battle-voice")),
        SequenceStep.Ogcd(Key("raging-strikes"), WeaveTiming.SecondHalf));

    // FR100：开场药 + 九天提前到 buff 之前的"快开"版（药水在倒计时 1 秒时喝）。
    // 九天在这里是**故意**提前的：它换的是诗心相位，而不是 buff 覆盖；跑完这一段之后策略接管。
    private static SequenceStep[] Fr100Sequence() => SequenceStep.Number(
        SequenceStep.Ogcd(Key("potion"), countdown: 1_000),
        SequenceStep.Gcd(Key("stormbite")),
        SequenceStep.Ogcd(Key("empyreal-arrow"), failure: PlanFailurePolicy.Skip),
        SequenceStep.Ogcd(Key("wanderers-minuet")),
        SequenceStep.Gcd(Key("caustic-bite")),
        SequenceStep.Ogcd(Key("heartbreak-shot"), failure: PlanFailurePolicy.Skip),
        SequenceStep.Ogcd(Key("raging-strikes"), WeaveTiming.SecondHalf),
        SequenceStep.Gcd(Key("burst-shot")),
        SequenceStep.Ogcd(Key("battle-voice")),
        SequenceStep.Ogcd(Key("radiant-finale"), WeaveTiming.SecondHalf, failure: PlanFailurePolicy.Skip),
        SequenceStep.Gcd(Key("radiant-encore"),   failure: PlanFailurePolicy.Skip),
        SequenceStep.Ogcd(Key("pitch-perfect"),   failure: PlanFailurePolicy.Skip));
}
