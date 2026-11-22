using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist.ACR.BardAI.Bard;
using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI;

/// <summary>
/// 手动控制面的 typed schema：控制面板开关、禁用技能清单、临时禁用时长、热键与 mutation。
/// 为什么一个训练出来的 ACR 还需要这些：木桩上"最大威力"是唯一目标，实战里不是。
/// 转场/无敌/必须攒资源的阶段，玩家要让爆发停手；某些机制下 DoT 会打醒目标或触发反弹；
/// 个别技能可能被队友要求扣着。这些是**外部意图**，训练数据里没有，只能由玩家给。
/// 声明本体在这里，读取全在 <see cref="BardPolicy"/>（每帧从 resolver 的 context 同步）。
/// </summary>
public static class BardAiSettings
{
    // —— 控件键（也是设置存储键；键名一换，玩家已保存的选择就失效）——
    public const string BurstEnabled = "burst";

    public const string DotEnabled = "dot";

    /// <summary>禁用技能清单（动作 catalog key，有序去重）。</summary>
    public const string BannedActions = "ban";

    /// <summary>热键"临时关掉"的时长（秒）。</summary>
    public const string LockSeconds = "lock_seconds";

    /// <summary>伶牙俐齿安全冗余（秒）：爆发窗最后这段时间、或军神里双 DoT 只剩这段时间时必须补。</summary>
    public const string IronJawsSafety = "iron_jaws_safety";

    /// <summary>
    /// 防御类硬性规则的血量阈值（百分比）：自身血量不高于它时交内丹。0 = 关掉这条规则。
    /// 这五件防御动作威力为零，L1 的收益算术永远选不中它们，必须由阈值规则接管（见
    /// <see cref="BardDefensiveRules"/>）。
    /// </summary>
    public const string DefensiveHp = "defensive_hp";

    /// <summary>起手序列（短名取值见 `BardOpeners.KeyForSetting`：`2g100`/`3g100`/`4g100`）。</summary>
    public const string Opener = "opener";

    /// <summary>
    /// 起手打几发 GCD 之后队伍开团辅（2/3/4，默认 3）。队伍支援窗的起点就是 `N × 2500` 毫秒，
    /// 长度仍是 20 秒；它同时决定爆发窗头四件落在第 N-1、N 拍（见 <see cref="BardPartyWindow"/>）。
    /// </summary>
    public const string BurstStartGcd = "burst_start_gcd";

    // —— mutation 键（热键与按钮引用；固定值写入）——
    public const string MutBurstOn = "burst.on";

    public const string MutBurstOff = "burst.off";

    public const string MutDotOn = "dots.on";

    public const string MutDotOff = "dots.off";

    public const string MutClearBan = "ban.clear";

    public const string PresetRestore = "preset.restore";

    // —— 热键键（页内唯一；布局不按它存，但键名一换会让玩家改过的键位失效）——
    public const string HotkeyBurstOn = "ai.burst.on";

    public const string HotkeyBurstOff = "ai.burst.off";

    public const string HotkeyDotOn = "ai.dot.on";

    public const string HotkeyDotOff = "ai.dot.off";

    /// <summary>热键：临时关爆发（时长取 <see cref="LockSeconds"/>）。</summary>
    public const string HotkeySuppressBurst = "ai.burst.suppress";

    /// <summary>热键：临时关 DoT（时长取 <see cref="LockSeconds"/>）。</summary>
    public const string HotkeySuppressDot = "ai.dot.suppress";

    // —— 浮层窗格键（布局存档按它存；沿用宿主合成窗格的键，既有布局存档因此仍然有效）——
    public const string OverlayPaneControls = "controls";

    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>禁用技能清单的候选项：每个动作一个，文案 key 与 actions 表一致。</summary>
    private static readonly IReadOnlyList<UiOption> ActionOptions = Array.ConvertAll(
        BardActions.Defs,
        static def => new UiOption(def.Key.Value, "ai.bard.action." + def.Key.Value));

    // 起手候选项：七套内置起手（与手写包同一份数据 `BardOpeners`），取值是短名，标签单独一条文案。
    // **没有 `prepull` 那一项**：倒计时期间出手什么、提前多久，由规划器按落地延迟自己算。
    private static readonly IReadOnlyList<UiOption> OpenerOptions =
    [
        new UiOption("2g100", "ai.bard.opener.2g100"),
        new UiOption("3g100", "ai.bard.opener.3g100"),
        new UiOption("4g100", "ai.bard.opener.4g100"),
    ];

    /// <summary>设置项 <see cref="Opener"/> 的短名 → plan key；未知值回退到内置默认（3G100）。</summary>
    /// <remarks>
    /// 这里只做"把短名映射到 `BardOpeners` 的 plan key"这一件事；预拉由规划器按落地延迟
    /// 自己算，不算起手的一环。传 `"prepull"` 会回退到内置默认——
    /// 与传任何未知短名同一待遇，不会静默变成另一套逻辑。
    /// </remarks>
    public static string KeyForOpener(string? opener)
        => BardOpeners.KeyForSetting(opener) ?? BardOpeners.Default;

    /// <summary>控制面板：三个"实战里要能立刻改"的开关/清单 + 一个恢复按钮。</summary>
    private static readonly IReadOnlyList<UiControl> Controls =
    [
        new UiControl(
            Opener,
            "ai.bard.opener", // 起手序列
            UiControlKind.Select,
            SettingValue.FromOptionKey("3g100"),
            Options: OpenerOptions)
        {
            DescriptionKey = "ai.bard.opener_hint", // 起手只声明团辅落点与药水期望，每一步仍交给策略
            SectionKey = "ai.bard.section.opener", // 起手序列
        },
        new UiControl(
            BurstEnabled,
            "ai.bard.burst", // 启用爆发
            UiControlKind.Toggle,
            SettingValue.FromBool(true))
        {
            DescriptionKey = "ai.bard.burst_hint", // 关掉后猛者/战斗之声/光明神/纷乱箭一律不出手
            SectionKey = "ai.bard.section.burst", // 爆发
        },
        new UiControl(
            DotEnabled,
            "ai.bard.dot", // 维持双 DoT
            UiControlKind.Toggle,
            SettingValue.FromBool(true))
        {
            DescriptionKey = "ai.bard.dot_hint", // 关掉后不再挂/刷烈毒咬箭与狂风蚀箭
            SectionKey = "ai.bard.section.dot", // DoT
        },
        new UiControl(
            BannedActions,
            "ai.bard.ban", // 禁用技能
            UiControlKind.OrderedUniqueList,
            SettingValue.FromOrderedUniqueList([]),
            Options: ActionOptions,
            Capacity: 8)
        {
            DescriptionKey = "ai.bard.ban_hint", // 名单里的技能一次都不会用；爆发射击是保底填充，禁不掉
            SectionKey = "ai.bard.section.ban", // 技能禁用
        },
        new UiControl(
            "restore",
            "ai.bard.restore", // 恢复全部开关
            UiControlKind.Button,
            SettingValue.FromBool(false),
            Binding: new Binding(BindingKind.Preset, PresetRestore))
        {
            SectionKey = "ai.bard.section.ban", // 技能禁用
        },
    ];

    /// <summary>私有 typed 设置：临时禁用的时长。</summary>
    private static readonly IReadOnlyList<UiControl> SettingsList =
    [
        new UiControl(
            LockSeconds,
            "ai.bard.lock_seconds", // 临时禁用时长（秒）
            UiControlKind.Slider,
            SettingValue.FromFiniteDouble(60),
            Minimum: 15,
            Maximum: 180,
            Step: 5)
        {
            DescriptionKey = "ai.bard.lock_seconds_hint", // 热键"临时关爆发/DoT"持续这么久，到点自动恢复
        },
        new UiControl(
            IronJawsSafety,
            "ai.bard.iron_jaws_safety", // 伶牙俐齿安全冗余（秒）
            UiControlKind.Slider,
            SettingValue.FromFiniteDouble(BardSafetyPolicy.DefaultIronJawsSafetyMs / 1000d),
            Minimum: 0,
            Maximum: 5,
            Step: 0.5)
        {
            DescriptionKey = "ai.bard.iron_jaws_safety_hint", // 爆发窗最后这么久、或军神里双 DoT 只剩这么久时立刻补
        },
        new UiControl(
            DefensiveHp,
            "ai.bard.defensive_hp", // 内丹血量阈值（%）
            UiControlKind.Slider,
            SettingValue.FromFiniteDouble(BardDefensiveRules.DefaultPlayerHpPercent),
            Minimum: BardDefensiveRules.MinimumPlayerHpPercent,
            Maximum: BardDefensiveRules.MaximumPlayerHpPercent,
            Step: 5)
        {
            DescriptionKey = "ai.bard.defensive_hp_hint", // 自身血量降到这个比例以下时交内丹；防御类其余动作由副本时间轴拉动
        },
        new UiControl(
            BurstStartGcd,
            "ai.bard.burst_start_gcd", // 起手第几发 GCD 之后开团辅
            UiControlKind.Slider,
            SettingValue.FromFiniteDouble(BardPartyWindow.DefaultBurstStartGcd),
            Minimum: BardPartyWindow.MinBurstStartGcd,
            Maximum: BardPartyWindow.MaxBurstStartGcd,
            Step: 1)
        {
            DescriptionKey = "ai.bard.burst_start_gcd_hint", // 队伍第 N 发 GCD 之后开增伤窗；本地的四件团辅跟着压到第 N-1、N 拍
        },
    ];

    /// <summary>
    /// 热键：两对开关 + 两个"临时关"。
    ///
    /// <para>
    /// 每条都声明 <see cref="RotationHotkey.IconActionId"/>：这六条绑的是 mutation / command，没有
    /// `PriorityRequest` 可以反查动作，不声明就永远画不出图标（界面上只剩文字）。
    /// </para>
    /// <para>
    /// 图标按**子系统**取，不按"这一条具体做什么"：同一族的开始 / 关闭 / 临时关三枚用同一张技能图
    /// （爆发族 = 猛者强击，DoT 族 = 烈毒咬箭），区分靠底下的**键位角标**与悬停说明。
    /// 硬给"关闭爆发"另找一张图只会编出一个并不存在的语义——那张图会让人以为按它是在打那个技能。
    /// </para>
    /// </summary>
    private static readonly IReadOnlyList<RotationHotkey> Hotkeys =
    [
        new RotationHotkey(
            HotkeyBurstOn,
            "ai.bard.hotkey.burst_on", // 开启爆发
            new HotkeyChord(VirtualKeys.VK_B, Control: true),
            new Binding(BindingKind.Mutation, MutBurstOn))
        {
            IconActionId = BardActions.Of(BardAction.RagingStrikes).CanonicalId,
        },
        new RotationHotkey(
            HotkeyBurstOff,
            "ai.bard.hotkey.burst_off", // 关闭爆发
            new HotkeyChord(VirtualKeys.VK_B, Control: true, Shift: true),
            new Binding(BindingKind.Mutation, MutBurstOff))
        {
            IconActionId = BardActions.Of(BardAction.RagingStrikes).CanonicalId,
        },
        new RotationHotkey(
            HotkeyDotOn,
            "ai.bard.hotkey.dot_on", // 开启 DoT 维持
            new HotkeyChord(VirtualKeys.VK_G, Control: true),
            new Binding(BindingKind.Mutation, MutDotOn))
        {
            IconActionId = BardActions.Of(BardAction.CausticBite).CanonicalId,
        },
        new RotationHotkey(
            HotkeyDotOff,
            "ai.bard.hotkey.dot_off", // 关闭 DoT 维持
            new HotkeyChord(VirtualKeys.VK_G, Control: true, Shift: true),
            new Binding(BindingKind.Mutation, MutDotOff))
        {
            IconActionId = BardActions.Of(BardAction.CausticBite).CanonicalId,
        },
        new RotationHotkey(
            HotkeySuppressBurst,
            "ai.bard.hotkey.suppress_burst", // 临时关爆发（按设置里的秒数）
            new HotkeyChord(VirtualKeys.VK_B, Control: true, Alt: true),
            new Binding(BindingKind.Command, nameof(BardAiCommands.SuppressBurst)))
        {
            IconActionId = BardActions.Of(BardAction.RagingStrikes).CanonicalId,
        },
        new RotationHotkey(
            HotkeySuppressDot,
            "ai.bard.hotkey.suppress_dot", // 临时关 DoT 维持（按设置里的秒数）
            new HotkeyChord(VirtualKeys.VK_G, Control: true, Alt: true),
            new Binding(BindingKind.Command, nameof(BardAiCommands.SuppressDot)))
        {
            IconActionId = BardActions.Of(BardAction.CausticBite).CanonicalId,
        },
    ];

    /// <summary>named mutation：每个键原子替换一个设置值。</summary>
    private static readonly IReadOnlyList<NamedSettingMutation> Mutations =
    [
        new NamedSettingMutation(MutBurstOn, BurstEnabled, SettingValue.FromBool(true)),
        new NamedSettingMutation(MutBurstOff, BurstEnabled, SettingValue.FromBool(false)),
        new NamedSettingMutation(MutDotOn, DotEnabled, SettingValue.FromBool(true)),
        new NamedSettingMutation(MutDotOff, DotEnabled, SettingValue.FromBool(false)),
        new NamedSettingMutation(MutClearBan, BannedActions, SettingValue.FromOrderedUniqueList([])),
    ];

    /// <summary>具名预设：一次把三个开关恢复成"全部允许"。</summary>
    private static readonly IReadOnlyList<NamedSettingPreset> Presets =
    [
        new NamedSettingPreset(PresetRestore, [MutBurstOn, MutDotOn, MutClearBan]),
    ];

    /// <summary>浮层窗格：一格装两个开关，一格装六条热键（开关类热键按"设置"画文本，不画技能图标）。</summary>
    private static readonly IReadOnlyList<OverlayPane> Panes =
    [
        new(Key: OverlayPaneControls,
            TitleKey: "ai.bard.overlay.controls_title",          // 浮层标题：AI 控制
            Kind: OverlayPaneKind.Controls,
            ItemKeys: [BurstEnabled, DotEnabled],
            DefaultPerRow: 2),
        new(Key: OverlayPaneHotkeys,
            TitleKey: "ai.bard.overlay.hotkeys_title",           // 浮层标题：AI 热键
            Kind: OverlayPaneKind.Hotkeys,
            ItemKeys: [HotkeyBurstOn, HotkeyBurstOff, HotkeyDotOn, HotkeyDotOff, HotkeySuppressBurst, HotkeySuppressDot],
            DefaultPerRow: 3),
    ];

    /// <summary>标准 UI 声明。三个列表都非空，`Freeze` 的跨引用校验要求 hotkey 指向已声明的 mutation/command。</summary>
    public static readonly RotationUi Ui = new(Controls, SettingsList, Hotkeys, Mutations)
    {
        Presets = Presets,
        Panes = Panes,
    };
}

