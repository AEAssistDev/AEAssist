using AEAssist4.Jobs.Machinist;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.MachinistAI;

/// <summary>把机工动作事实接到宿主目录；键独立于客户端的热键栏替换。</summary>
internal static class MachinistActions
{
    public static readonly ActionCatalogEntry Split = Gcd("heated-split-shot", MachinistJobFacts.SplitShot, resolve: true);
    public static readonly ActionCatalogEntry Slug = Gcd("heated-slug-shot", MachinistJobFacts.SlugShot, resolve: true);
    public static readonly ActionCatalogEntry Clean = Gcd("heated-clean-shot", MachinistJobFacts.CleanShot, resolve: true);
    public static readonly ActionCatalogEntry Drill = Gcd("drill", MachinistJobFacts.Drill);
    public static readonly ActionCatalogEntry Anchor = Gcd("air-anchor", MachinistJobFacts.HotShot, resolve: true);
    public static readonly ActionCatalogEntry ChainSaw = Gcd("chain-saw", MachinistJobFacts.ChainSaw, resolve: true) with { IsOffensiveAoe = true };
    public static readonly ActionCatalogEntry Excavator = Gcd("excavator", MachinistJobFacts.Excavator) with { IsOffensiveAoe = true };
    public static readonly ActionCatalogEntry FullMetal = Gcd("full-metal-field", MachinistJobFacts.FullMetalField) with { IsOffensiveAoe = true };
    public static readonly ActionCatalogEntry HeatShot = Gcd("blazing-shot", MachinistJobFacts.HeatBlast, resolve: true);
    public static readonly ActionCatalogEntry Spread = Gcd("scattergun", MachinistJobFacts.SpreadShot, resolve: true) with { IsOffensiveAoe = true };
    public static readonly ActionCatalogEntry Crossbow = Gcd("auto-crossbow", MachinistJobFacts.AutoCrossbow) with { IsOffensiveAoe = true };
    public static readonly ActionCatalogEntry Bioblaster = Gcd("bioblaster", MachinistJobFacts.Bioblaster) with { IsOffensiveAoe = true };
    public static readonly ActionCatalogEntry Reassemble = Ogcd("reassemble", MachinistJobFacts.Reassemble, self: true) with { StartsBurst = true };
    public static readonly ActionCatalogEntry Wildfire = Ogcd("wildfire", MachinistJobFacts.Wildfire, resolve: true) with { StartsBurst = true };
    public static readonly ActionCatalogEntry Barrel = Ogcd("barrel-stabilizer", MachinistJobFacts.BarrelStabilizer, self: true) with { StartsBurst = true };
    public static readonly ActionCatalogEntry Hypercharge = Ogcd("hypercharge", MachinistJobFacts.Hypercharge, self: true);
    public static readonly ActionCatalogEntry Robot = Ogcd("automaton-queen", MachinistJobFacts.RookAutoturret, self: true, resolve: true);
    public static readonly ActionCatalogEntry Gauss = Ogcd("double-check", MachinistJobFacts.GaussRound, resolve: true)
        with { AoeReplacementId = MachinistJobFacts.DoubleCheck };
    public static readonly ActionCatalogEntry Ricochet = Ogcd("checkmate", MachinistJobFacts.Ricochet, resolve: true) with { IsOffensiveAoe = true };
    public static readonly ActionCatalogEntry Tactician = Ogcd("tactician", MachinistJobFacts.Tactician, self: true);
    public static readonly ActionCatalogEntry Dismantle = Ogcd("dismantle", MachinistJobFacts.Dismantle);
    public static readonly ActionCatalogEntry ArmsLength = Ogcd("arms-length", MachinistJobFacts.ArmsLength, self: true);
    public static readonly ActionCatalogEntry HeadGraze = Ogcd("head-graze", 7551);

    public static readonly ActionCatalog Catalog = new([
        Split, Slug, Clean, Drill, Anchor, ChainSaw, Excavator, FullMetal, HeatShot, Spread, Crossbow, Bioblaster,
        Reassemble, Wildfire, Barrel, Hypercharge, Robot, Gauss, Ricochet, Tactician, Dismantle, ArmsLength, HeadGraze]);

    // 接受同一动作的等级升级，排除姿态替换里的引爆、超档等其他动作。
    public static bool Accepts(ActionCatalogEntry entry, uint id)
        => id == entry.CanonicalId || id == MachinistJobFacts.UpgradeOf(entry.CanonicalId);

    private static ActionCatalogEntry Gcd(string key, uint id, bool resolve = false)
        => new(new(key), ActionKind.Gcd, id, ActionTargetCompatibility.Hostile, resolve);

    private static ActionCatalogEntry Ogcd(string key, uint id, bool self = false, bool resolve = false)
        => new(new(key), ActionKind.Ogcd, id, self ? ActionTargetCompatibility.Self : ActionTargetCompatibility.Hostile, resolve);
}
