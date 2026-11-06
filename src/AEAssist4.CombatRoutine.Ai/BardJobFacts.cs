namespace AEAssist4.CombatRoutine.Ai;

/// <summary>
/// 诗人**职业事实的唯一源**：时间口径与威力口径各写一次。发布包（`src/AEAssist.ACR.BardAI`）
/// 与模拟世界（`test/AEAssist4.Simulation`）都引用同一个 AI 程序集，由宿主共享。
///
/// <para>
/// 这些数是 FFXIV 侧的事实（GCD 2.5 s、歌 45 s / 120 s、DoT 3 s × 15 跳、各动作威力），不是策略参数：
/// 可调项在 `src/AEAssist.ACR.BardAI/Valuation/BardTuning.cs` 与 `Valuation/BardValuation.cs`，不在这里。改本文件等于改职业事实，
/// 必须同时核对 `docs/ffxiv-brd-pve.md` 的对应条目与世界的 `SimulatedActionSpec`。
/// </para>
/// <para>
/// 发布包里的旧常量（`BardRollout.GcdSlotMs` / `BardDotValuation.DotTickMs` 等）暂时保留为
/// `= BardJobFacts.X` 的别名，调用点不动；值、类型与位数都不变。
/// </para>
/// </summary>
public static class BardJobFacts
{
    /// <summary>GCD 槽长（毫秒）。出处：官方技能表 "2.5s 基础" 复唱（`docs/ffxiv-brd-pve.md:33-41`、`:53`）；世界按技能速度另算，catalog 的 `Gcd(...)` 用同一档。</summary>
    public const long GcdSlotMs = GeneratedFacts.GcdSlotMs;

    /// <summary>一首歌的自然时长（毫秒）。出处：官方 "各持续 45s"（`docs/ffxiv-brd-pve.md:47`、`:72`）；世界 `SimulatedActionSpec` 的 `SetSong(..., 45_000)`。</summary>
    public const long SongDurationMs = GeneratedFacts.SongDurationMs;

    /// <summary>歌周期的长度（毫秒）。出处：三首歌 recast 各 120 s（`docs/ffxiv-brd-pve.md:47`、`:72`）。</summary>
    public const long SongCycleMs = GeneratedFacts.SongCycleMs;

    /// <summary>DoT 一跳的间隔（毫秒）。出处：官方 DoT 每 3 s 结算（`docs/ffxiv-brd-pve.md:74`、`:145`）；世界 `SimulatedCombatWorld` 的 `DotTickIntervalMs`。</summary>
    public const long DotTickMs = GeneratedFacts.DotTickMs;

    /// <summary>一条 DoT 的完整时长（毫秒）。出处：官方 Caustic Bite / Stormbite 45 s（`docs/ffxiv-brd-pve.md:35-36`、`:145`）。</summary>
    public const long DotDurationMs = GeneratedFacts.DotDurationMs;

    /// <summary>满覆盖跳数。出处：45 s ÷ 3 s = 15（`docs/ffxiv-brd-pve.md:145` 的 "45s 约 15 跳"，边界仍受相位与目标状态影响）。</summary>
    public const int DotFullTicks = GeneratedFacts.DotFullTicks;

    /// <summary>烈毒咬箭（Caustic Bite）的单跳威力。出处：官方技能表 "DoT 20/跳"（`docs/ffxiv-brd-pve.md:35`）。</summary>
    public const float CausticTickPotency = GeneratedFacts.CausticTickPotency;

    /// <summary>狂风蚀箭（Stormbite）的单跳威力。出处：官方技能表 "DoT 25/跳"（`docs/ffxiv-brd-pve.md:36`）。</summary>
    public const float StormTickPotency = GeneratedFacts.StormTickPotency;

    /// <summary>伶牙俐齿（Iron Jaws）的本体威力。出处：官方技能表 100（`docs/ffxiv-brd-pve.md:37`）；catalog 的 `BasePotency`。</summary>
    public const float IronJawsBasePotency = GeneratedFacts.IronJawsBasePotency;

    /// <summary>烈毒咬箭的本体威力。出处：官方技能表 "初始 150"（`docs/ffxiv-brd-pve.md:35`）；catalog 的 `BasePotency`。</summary>
    public const float CausticBiteBasePotency = GeneratedFacts.CausticBiteBasePotency;

    /// <summary>狂风蚀箭的本体威力。出处：官方技能表 "初始 100"（`docs/ffxiv-brd-pve.md:36`）；catalog 的 `BasePotency`。</summary>
    public const float StormbiteBasePotency = GeneratedFacts.StormbiteBasePotency;
}
