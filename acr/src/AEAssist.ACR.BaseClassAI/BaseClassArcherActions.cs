using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Bard;
using static AEAssist4.CombatRoutine.Contracts.ActionTargetCompatibility;

namespace AEAssist.ACR.BaseClassAI;

/// <summary>弓箭手 1–30 级轻量动作目录，动作 ID 取自职业事实。</summary>
internal static class BaseClassArcherActions
{
    public static readonly ActionCatalogEntry HeavyShot = Gcd("heavy-shot", BardActionIds.HeavyShot);
    public static readonly ActionCatalogEntry StraightShot = Gcd("straight-shot", BardActionIds.StraightShot);
    public static readonly ActionCatalogEntry VenomousBite = Gcd("venomous-bite", BardActionIds.VenomousBite);
    public static readonly ActionCatalogEntry Windbite = Gcd("windbite", BardActionIds.Windbite);
    public static readonly ActionCatalogEntry QuickNock = Gcd("quick-nock", BardActionIds.QuickNock) with { IsOffensiveAoe = true };
    public static readonly ActionCatalogEntry Bloodletter = Ogcd("bloodletter", BardActionIds.Bloodletter);
    public static readonly ActionCatalogEntry HeadGraze = Ogcd("head-graze", BardActionIds.HeadGraze);
    public static readonly ActionCatalogEntry Potion = new(new("potion"), ActionKind.Potion, 0, Self, false);

    public static readonly ActionCatalog Catalog = new([
        HeavyShot, StraightShot, VenomousBite, Windbite, QuickNock, Bloodletter, HeadGraze, Potion
    ]);

    private static ActionCatalogEntry Gcd(string key, uint id) =>
        new(new(key), ActionKind.Gcd, id, Hostile, false);

    private static ActionCatalogEntry Ogcd(string key, uint id) =>
        new(new(key), ActionKind.Ogcd, id, Hostile, false);
}
