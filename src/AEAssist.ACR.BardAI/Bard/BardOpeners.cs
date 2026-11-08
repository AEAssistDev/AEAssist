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
/// 只保留三套（用户 2026-11-08）：`2g100` / `3g100` / `4g100`，命名沿用"第几个 GCD 起爆发"的口径：
///   * `2g100` —— 第 2 个 GCD 开双团辅：第 1 个 GCD 带猛者（+放浪神），第 2 个 GCD 带战斗之声 + 光明神；
///   * `3g100` ——（缺省）第 3 个 GCD 开双团辅：第 2 个 GCD 带猛者，第 3 个 GCD 带战斗之声 + 光明神；
///   * `4g100` —— 第 4 个 GCD 开双团辅：第 3 个 GCD 带猛者，第 4 个 GCD 带战斗之声 + 光明神。
/// 原来的 `1g100` / `3g7080` / `5g70` / `fr100` 已删除（用户要求"其他都去掉"）。
/// </para>
///
/// <para>
/// **猛者永远在双团辅的前一个 GCD 窗口，并且落在该 GCD 的第二个插槽（`SecondHalf`）**
/// （用户 2026-11-08）：猛者是 20 秒的自身增伤，先落地才能把战斗之声/光明神那 15 秒整个包住；
/// 三件开关 = 三个插槽，一个 GCD 只有两个，所以必须跨两个窗口。
/// FFLogs top-20（`artifacts/fflogs/reference-101`，20 份）里起手那一发猛者相对前一个 GCD 的偏移是
/// `711 / 846 / 1071 / 1122 / 1293 / 1339 / 1381（中位）×4 / 1427 / 1430 / 1470 / 1513 / 1600 / 1739` 毫秒，
/// 即 **3/4 落在 GCD 后半段**（第一个插槽 ≈ 0.6–0.8 秒、第二个 ≈ 1.3–1.6 秒）；20/20 份的猛者窗口
/// 都覆盖 8 个 GCD。想覆盖到 9 个 GCD 需要 GCD ≈ 2.2 秒（军神 4 层急速段），起始相位本身改不了它。
/// </para>
///
/// <para>
/// **爆发药**：`2g100` / `3g100` / `4g100` 的固定序列里都带一拍药，落在双团辅之后（`2g100` 是第 3 个
/// GCD，另两套是双团辅那一格之后的填充拍）；稳态里由 `BardPotionRule` 在"双团辅都已落地"后补喝——
/// 这样没轴的战斗、起手中断、第二瓶药都能覆盖。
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
    public const string TwoG100 = "opener.2g100";
    public const string ThreeG100 = "opener.3g100";
    public const string FourG100 = "opener.4g100";

    /// <summary>缺省起手：3G100（第 3 个 GCD 开双团辅，猛者在第 2 个窗口）。</summary>
    public const string Default = ThreeG100;

    /// <summary>全部内置起手，声明序即设置页里的显示序。</summary>
    public static readonly IReadOnlyList<string> All =
    [
        TwoG100,
        ThreeG100,
        FourG100
    ];

    // 用 key 构造动作（字符串相等即同一个动作；plan 的目录由调用方给）。
    private static ActionCatalogKey Key(string key) => new(key);

    /// <summary>设置项取值（`2g100` / `3g100` / `4g100`）→ plan key；未知值报 null。</summary>
    /// <remarks>
    /// 设置里存的是**短名**而不是 plan key：短名是玩家在面板上看到的那几个字（"2G100"），
    /// plan key 是 `opener.2g100`。两边的映射只写这一处。
    /// 2026-11-08 用户要求只保留 2G / 3G / 4G 三套；原来的 `1g100` / `3g7080` / `5g70` / `fr100` 已删除。
    /// </remarks>
    public static string? KeyForSetting(string? value) => value switch
    {
        "2g100" => TwoG100,
        "3g100" => ThreeG100,
        "4g100" => FourG100,
        _ => null
    };

    /// <summary>取一段起手序列；未知 key 报 null（调用方决定回退到 <see cref="Default"/>）。</summary>
    public static SequenceStep[]? Sequence(string openerKey) => openerKey switch
    {
        TwoG100 => TwoG100Sequence(),
        ThreeG100 => ThreeG100Sequence(),
        FourG100 => FourG100Sequence(),
        _ => null
    };

    // 2G100：第 2 个 GCD 开双团辅——第 1 个 GCD 先落猛者（+放浪神），第 2 个 GCD 才是战斗之声 + 光明神。
    // 猛者必须在前一个窗口：20 秒自身增伤要包住 15 秒的双团辅，反过来（先双团辅、下一拍猛者）会丢掉
    // 双团辅最早那两个 GCD 的覆盖。药水挪到双团辅之后（那一格两个插槽都归 BV + RF）。
    private static SequenceStep[] TwoG100Sequence() => SequenceStep.Number(
        SequenceStep.Gcd(Key("stormbite"),        countdown: 1_500),
        SequenceStep.Ogcd(Key("wanderers-minuet")),
        SequenceStep.Ogcd(Key("raging-strikes"), WeaveTiming.SecondHalf),
        SequenceStep.Gcd(Key("caustic-bite")),
        SequenceStep.Ogcd(Key("battle-voice")),
        SequenceStep.Ogcd(Key("radiant-finale"), WeaveTiming.SecondHalf, failure: PlanFailurePolicy.Skip),
        // 多打一拍填充：九天的插槽必须在返场余音之前，且不能占掉爆发三件的插槽。
        SequenceStep.Gcd(Key("burst-shot")),
        SequenceStep.Ogcd(Key("potion")),
        SequenceStep.Ogcd(Key("empyreal-arrow"), failure: PlanFailurePolicy.Skip),
        SequenceStep.Gcd(Key("radiant-encore"),   failure: PlanFailurePolicy.Skip));

    // 3G100（缺省）：第 3 个 GCD 开双团辅（战斗之声 + 光明神），猛者在第 2 个 GCD 窗口。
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

    // 4G100：双团辅挪到第 4 个 GCD——第 3 个 GCD 落猛者，第 4 个 GCD 战斗之声 + 光明神。
    // 多出来的一拍是填充（起手 DoT 之后先把诗心/灵魂之声垫起来），适合开场前两拍被机制打断、
    // 或者需要把爆发压到最后一次团辅对齐的场合。
    private static SequenceStep[] FourG100Sequence() => SequenceStep.Number(
        SequenceStep.Gcd(Key("stormbite"),        countdown: 1_500),
        SequenceStep.Ogcd(Key("wanderers-minuet")),
        SequenceStep.Ogcd(Key("heartbreak-shot"), failure: PlanFailurePolicy.Skip),
        SequenceStep.Gcd(Key("caustic-bite")),
        SequenceStep.Gcd(Key("burst-shot")),
        SequenceStep.Ogcd(Key("potion")),
        SequenceStep.Ogcd(Key("raging-strikes"), WeaveTiming.SecondHalf),
        SequenceStep.Gcd(Key("burst-shot")),
        SequenceStep.Ogcd(Key("battle-voice")),
        SequenceStep.Ogcd(Key("radiant-finale"), WeaveTiming.SecondHalf, failure: PlanFailurePolicy.Skip),
        SequenceStep.Gcd(Key("burst-shot")),
        SequenceStep.Ogcd(Key("empyreal-arrow"), failure: PlanFailurePolicy.Skip),
        SequenceStep.Gcd(Key("radiant-encore"),   failure: PlanFailurePolicy.Skip));
}
