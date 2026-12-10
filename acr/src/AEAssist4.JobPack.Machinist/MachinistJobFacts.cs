using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace AEAssist4.JobPack.Machinist;

/// <summary>PvE 机工士的解锁、动作、状态及量谱事实；包与模拟跑道共用。</summary>
public static class MachinistJobFacts
{
    /// <summary>
    /// 这份手写事实的稳定哈希：等于 <see cref="ComputeFactsHash"/> 的输出，以常量提交。
    ///
    /// <para>
    /// 诗人有 `facts.json` → `Generated/Facts.g.cs`，hash 由 codegen 盖在生成物里；机工没有生成物，
    /// 事实就是本文件的字面量，所以 hash 只能对字面量自己算——改任何一个数，这里必须跟着改，
    /// Fidelity 的 <c>EveryJobPackExposesAFactsHashMatchingItsOwnFacts</c> 会把分叉钉红。
    /// </para>
    /// </summary>
    public const string FactsHash = "288e674f8d10801f95f731d07aee44ec63f4af17a39255f955b4b7d3d2a5a61d";

    public const byte MinLevel = 1;
    public const byte MaxLevel = 100;
    public const uint SplitShot = 2866;
    public const uint SlugShot = 2868;
    public const uint CleanShot = 2873;
    public const uint HotShot = 2872;
    public const uint SpreadShot = 2870;
    public const uint Scattergun = 25786;
    public const uint AutoCrossbow = 16497;
    public const uint Bioblaster = 16499;
    public const uint HeatedSplitShot = 7411;
    public const uint HeatedSlugShot = 7412;
    public const uint HeatedCleanShot = 7413;
    public const uint Drill = 16498;
    public const uint AirAnchor = 16500;
    public const uint ChainSaw = 25788;
    public const uint Excavator = 36981;
    public const uint FullMetalField = 36982;
    public const uint HeatBlast = 7410;
    public const uint BlazingShot = 36978;
    public const uint Reassemble = 2876;
    public const uint Wildfire = 2878;
    public const uint BarrelStabilizer = 7414;
    public const uint Hypercharge = 17209;
    public const uint RookAutoturret = 2864;
    public const uint AutomatonQueen = 16501;
    public const uint GaussRound = 2874;
    public const uint Ricochet = 2890;
    public const uint DoubleCheck = 36979;
    public const uint Checkmate = 36980;
    public const uint SecondWind = 7541;
    public const uint ArmsLength = 7548;
    public const uint Tactician = 16889;
    public const uint Dismantle = 2887;

    public const byte SlugShotLevel = 2;
    public const byte HotShotLevel = 4;
    public const byte SecondWindLevel = 8;
    public const byte ReassembleLevel = 10;
    public const byte GaussRoundLevel = 15;
    public const byte SpreadShotLevel = 18;
    public const byte CleanShotLevel = 26;
    public const byte HyperchargeLevel = 30;
    public const byte ArmsLengthLevel = 32;
    public const byte HeatBlastLevel = 35;
    public const byte RookAutoturretLevel = 40;
    public const byte WildfireLevel = 45;
    public const byte RicochetLevel = 50;
    public const byte AutoCrossbowLevel = 52;
    public const byte HeatedSplitShotLevel = 54;
    public const byte TacticianLevel = 56;
    public const byte DrillLevel = 58;
    public const byte HeatedSlugShotLevel = 60;
    public const byte DismantleLevel = 62;
    public const byte HeatedCleanShotLevel = 64;
    public const byte BarrelStabilizerLevel = 66;
    public const byte BlazingShotLevel = 68;
    public const byte BioblasterLevel = 72;
    public const byte EnhancedChargeShotLevel = 74;
    public const byte AirAnchorLevel = 76;
    public const byte AutomatonQueenLevel = 80;
    public const byte ScattergunLevel = 82;
    public const byte EnhancedReassembleLevel = 84;
    public const byte EnhancedTacticianLevel = 88;
    public const byte ChainSawLevel = 90;
    public const byte ChargeShotMasteryLevel = 92;
    public const byte EnhancedDrillLevel = 94;
    public const byte ExcavatorLevel = 96;
    public const byte FullMetalFieldLevel = 100;

    public static uint UpgradeOf(uint baseId) => baseId switch
    {
        SplitShot => HeatedSplitShot,
        SlugShot => HeatedSlugShot,
        CleanShot => HeatedCleanShot,
        HotShot => AirAnchor,
        SpreadShot => Scattergun,
        HeatBlast => BlazingShot,
        RookAutoturret => AutomatonQueen,
        GaussRound => DoubleCheck,
        Ricochet => Checkmate,
        _ => baseId
    };

    public const uint Reassembled = 851;
    public const uint WildfireStatus = 861;
    public const uint Hypercharged = 3864;
    public const uint ExcavatorReady = 3865;
    public const uint FullMetalMachinist = 3866;
    public const uint BioblasterStatus = 1866;
    public const uint TacticianStatus = 1951;
    public const uint DismantledStatus = 860;
    public const uint TroubadourStatus = 1934;
    public const uint ShieldSambaStatus = 1826;
    public const long TacticianDurationMs = 15_000;
    public const long DismantleDurationMs = 10_000;

    public const int GaugeMax = 100;
    public const int ComboHeat = 5;
    public const int ScattergunHeat = 10;
    public const int ComboBattery = 10;
    public const int ToolBattery = 20;
    public const int HeatCost = 50;
    public const int RobotMinimumBattery = 50;
    public const int OverheatStacks = 5;
    public const long ComboDurationMs = 30_000;
    public const long BaseGcdMs = 2_500;
    public const long BlazingGcdMs = 1_500;
    public const long BlazingRecastAdvanceMs = 15_000;
    public const long WildfireDurationMs = 10_000;
    public const long OverheatDurationMs = 10_000;
    public const long RookDurationMs = 9_000;
    public const long QueenDurationMs = 12_000;
    public const long ReassembleDurationMs = 5_000;
    public const long ReadyDurationMs = 30_000;
    public const long BioblasterDurationMs = 15_000;
    public const long BioblasterRefreshMs = 3_000;
    public const float WeaponRangeYalms = 25f;
    public const float AoeRangeYalms = 12f;
    public const float AbilityAoeRadiusYalms = 5f;
    public const float ChainSawHalfWidthYalms = 2f;
    public const float ToolSplashMultiplier = 0.75f;
    public const float ChargeShotSplashMultiplier = 0.7f;
    public const float AoeHalfAngleRadians = MathF.PI / 4;
    public const int AoeMinimumTargets = 3;

    public const int SplitPotency = 220;
    public const int BasicSplitPotency = 160;
    public const int SlugComboPotency = 320;
    public const int BasicSlugComboPotency = 210;
    public const int CleanComboPotency = 420;
    public const int BasicCleanComboPotency = 270;
    public const int HotShotPotency = 240;
    public const int ToolPotency = 660;
    public const int FullMetalPotency = 900;
    public const int BlazingPotency = 240;
    public const int BasicBlazingPotency = 220;
    public const int HeatBlastPotency = 200;
    public const int OverheatedPotencyBonus = 20;
    public const int ChargeShotPotency = 180;
    public const int BasicChargeShotPotency = 130;
    public const int SpreadPotency = 110;
    public const int ScattergunPotency = 130;
    public const int AutoCrossbowPotency = 180;
    public const int BasicAutoCrossbowPotency = 140;
    public const int BioblasterPotency = 50;
    public const int BioblasterDotPotency = 50;

    public const long DrillRecastMs = 20_000;
    public const long AirAnchorRecastMs = 40_000;
    public const long ChainSawRecastMs = 60_000;
    public const long ReassembleRecastMs = 55_000;
    public const long BurstRecastMs = 120_000;
    public const long HyperchargeRecastMs = 10_000;
    public const long QueenRecastMs = 6_000;
    public const long ChargeShotRecastMs = 30_000;
    public const long SecondWindRecastMs = 120_000;
    public const long ArmsLengthRecastMs = 120_000;
    public const ushort DoubleCheckGroup = 14;
    public const ushort CheckmateGroup = 15;

    /// <summary>
    /// 对全部公开常量按"字段名=值"逐行（字段名序、LF 分隔）算 SHA-256，返回小写十六进制。
    ///
    /// <para>
    /// 反射是为了"加一个常量就自动进 hash"，不用再维护一张字段清单；<see cref="FactsHash"/>
    /// 自身不参与计算，否则改它就会改自己的期望值。浮点用 invariant 短格式（`0.75`、`25`），
    /// 与源文件里写的字面量一致，跨机器稳定。
    /// </para>
    /// </summary>
    public static string ComputeFactsHash()
    {
        var fields = typeof(MachinistJobFacts)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && !string.Equals(field.Name, nameof(FactsHash), StringComparison.Ordinal))
            .OrderBy(field => field.Name, StringComparer.Ordinal);
        var text = new StringBuilder();
        foreach (var field in fields)
        {
            var value = Convert.ToString(field.GetRawConstantValue(), CultureInfo.InvariantCulture);
            text.Append(field.Name).Append('=').Append(value).Append('\n');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}
