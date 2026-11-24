namespace AEAssist4.JobPack.Bard;

/// <summary>
/// 诗人职业事实的入口：数值全部来自 <c>Generated/Facts.g.cs</c>（编译期生成物的别名）。
/// 这些是 FFXIV 侧事实而非策略参数，改数必须同时核对 <c>docs/ffxiv-brd-pve.md</c> 与世界侧 <c>SimulatedActionSpec</c>。
/// </summary>
public static class BardJobFacts
{
    /// <summary>GCD 槽长。出处：官方 "2.5s 基础" 复唱（`docs/ffxiv-brd-pve.md:33-41`、`:53`）；技能速度另算。</summary>
    public const long GcdSlotMs = GeneratedFacts.GcdSlotMs;

    /// <summary>一首歌的自然时长。出处：官方 "各持续 45s"（`docs/ffxiv-brd-pve.md:47`、`:72`）。</summary>
    public const long SongDurationMs = GeneratedFacts.SongDurationMs;

    /// <summary>歌周期的长度。出处：三首歌 recast 各 120 s（`docs/ffxiv-brd-pve.md:47`、`:72`）。</summary>
    public const long SongCycleMs = GeneratedFacts.SongCycleMs;

    /// <summary>DoT 一跳的间隔。出处：官方 DoT 每 3 s 结算（`docs/ffxiv-brd-pve.md:74`、`:145`）。</summary>
    public const long DotTickMs = GeneratedFacts.DotTickMs;

    /// <summary>一条 DoT 的完整时长。出处：官方 Caustic Bite / Stormbite 45 s（`docs/ffxiv-brd-pve.md:35-36`、`:145`）。</summary>
    public const long DotDurationMs = GeneratedFacts.DotDurationMs;

    /// <summary>满覆盖跳数。出处：45 s ÷ 3 s = 15（`docs/ffxiv-brd-pve.md:145`）；边界仍受相位与目标状态影响。</summary>
    public const int DotFullTicks = GeneratedFacts.DotFullTicks;

    /// <summary>烈毒咬箭（Caustic Bite）单跳威力。出处：官方 "DoT 20/跳"（`docs/ffxiv-brd-pve.md:35`）。</summary>
    public const float CausticTickPotency = GeneratedFacts.CausticTickPotency;

    /// <summary>狂风蚀箭（Stormbite）单跳威力。出处：官方 "DoT 25/跳"（`docs/ffxiv-brd-pve.md:36`）。</summary>
    public const float StormTickPotency = GeneratedFacts.StormTickPotency;

    /// <summary>伶牙俐齿（Iron Jaws）本体威力。出处：官方 100（`docs/ffxiv-brd-pve.md:37`）。</summary>
    public const float IronJawsBasePotency = GeneratedFacts.IronJawsBasePotency;

    /// <summary>烈毒咬箭本体威力。出处：官方 "初始 150"（`docs/ffxiv-brd-pve.md:35`）。</summary>
    public const float CausticBiteBasePotency = GeneratedFacts.CausticBiteBasePotency;

    /// <summary>狂风蚀箭本体威力。出处：官方 "初始 100"（`docs/ffxiv-brd-pve.md:36`）。</summary>
    public const float StormbiteBasePotency = GeneratedFacts.StormbiteBasePotency;
}
