using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.BlueMage;

/// <summary>国服 7.58 PvE 青魔法师（1–80 级设限职业）状态、射程与复唱常数。</summary>
public static class BlueMageJobFacts
{
    public const byte MinLevel = 1;
    public const byte MaxLevel = 80;
    public const int ActiveSlotLimit = 24;

    public const float AttackRange = 25f;
    public const float MeleeRange = 3f;
    public const float FeatherRainRange = 30f;
    public const float TingleRange = 20f;
    public const float AngelWhisperRange = 25f;
    public const float HealRange = 30f;

    public const float BreathOfMagicRadius = 10f;
    public const float PeculiarLightRadius = 6f;
    public const float RamsVoiceRadius = 6f;
    public const float HydroPullRadius = 15f;
    public const float UltravibrationRadius = 6f;
    public const float ExuviationRadius = 6f;
    public const float WhiteWindRadius = 15f;
    public const float GobskinRadius = 20f;
    public const float AngelsSnackRadius = 20f;
    public const float ShockStrikeRadius = 3f;
    public const float EruptionRadius = 5f;
    public const float GlassDanceRadius = 12f;
    public const float QuasarRadius = 15f;
    public const float JKickRadius = 6f;
    public const float SurpanakhaRadius = 16f;
    public const float PhantomFlurryRadius = 8f;
    public const float NightbloomRadius = 10f;
    public const float BothEndsRadius = 20f;
    public const float SeaShantyRadius = 10f;
    public const float BeingMortalRadius = 10f;
    public const float BlazeRadius = 6f;
    public const float TingleRadius = 6f;
    public const float MagicHammerRadius = 8f;
    public const float CandyCaneRadius = 5f;
    public const float LineHalfWidth = 2f;
    public const float ConeHalfAngleRadians = MathF.PI / 3f;

    public const int NormalRecastMs = 2_500;
    public const int EruptionRecastMs = 30_000;
    public const int RoseRecastMs = 30_000;
    public const int SurpanakhaRecastMs = 30_000;
    public const int OffGuardRecastMs = 60_000;
    public const int ShockStrikeRecastMs = 60_000;
    public const int QuasarRecastMs = 60_000;
    public const int SwiftcastRecastMs = 60_000;
    public const int LucidRecastMs = 60_000;
    public const int GlassDanceRecastMs = 90_000;
    public const int MagicHammerRecastMs = 90_000;
    public const int TripleTridentRecastMs = 90_000;
    public const int ColdFogRecastMs = 90_000;
    public const int WingedReprobationRecastMs = 90_000;
    public const int AddleRecastMs = 90_000;
    public const int SurecastRecastMs = 120_000;
    public const int MatraMagicRecastMs = 120_000;
    public const int PhantomFlurryRecastMs = 120_000;
    public const int NightbloomRecastMs = 120_000;
    public const int SeaShantyRecastMs = 120_000;
    public const int BeingMortalRecastMs = 120_000;
    public const int UltravibrationRecastMs = 120_000;
    public const int AngelWhisperRecastMs = 300_000;

    public const int WaxingNocturneDurationMs = 15_000;
    public const int WaningNocturneDurationMs = 15_000;
    public const int BristleDurationMs = 30_000;
    public const int HarmonizeDurationMs = 30_000;
    public const int TingleDurationMs = 15_000;
    public const int OffGuardDurationMs = 15_000;
    public const int PeculiarLightDurationMs = 15_000;
    public const int BleedingDurationMs = 30_000;
    public const int NightbloomDotDurationMs = 60_000;
    public const int BreathOfMagicDurationMs = 60_000;
    public const int MortalFlameDurationMs = 600_000;
    public const int FeatherRainDotDurationMs = 6_000;
    public const int SurpanakhaBuffDurationMs = 3_000;
    public const int PhantomFlurryDurationMs = 5_000;
    public const int ColdFogDurationMs = 5_000;
    public const int TouchOfFrostDurationMs = 15_000;
    public const int WingedReprobationDurationMs = 600_000;
    public const int WingedRedemptionDurationMs = 10_000;
    public const int GobskinDurationMs = 30_000;
    public const int AngelsSnackDurationMs = 15_000;
    public const int DiamondbackDurationMs = 10_000;
    public const int DeepFreezeDurationMs = 12_000;
    public const int MagicHammerDebuffDurationMs = 10_000;
    public const int MimicryDurationMs = 600_000;
    public const int BrushWithDeathDurationMs = 600_000;
    public const int AddleDurationMs = 10_000;
    public const int SwiftcastDurationMs = 10_000;
    public const int LucidDurationMs = 21_000;
    public const int SurecastDurationMs = 6_000;

    // 7.58 国服状态 ID（源自 statuses.json）。
    public const uint BleedingStatus = 1714;
    public const uint BristleStatus = 1716;
    public const uint OffGuardStatus = 1717;
    public const uint WaxingNocturneStatus = 1718;
    public const uint MightyGuardStatus = 1719;
    public const uint PeculiarLightStatus = 1721;
    public const uint DiamondbackStatus = 1722;
    public const uint FeatherRainDotStatus = 1723;
    public const uint WaningNocturneStatus = 1727;
    public const uint DeepFreezeStatus = 1731;
    public const uint GobskinStatus = 2114;
    public const uint MagicHammerStatus = 2115;
    public const uint HarmonizeStatus = 2118;
    public const uint MimicryTankStatus = 2124;
    public const uint MimicryDpsStatus = 2125;
    public const uint MimicryHealerStatus = 2126;
    public const uint BrushWithDeathStatus = 2127;
    public const uint SurpanakhaFuryStatus = 2130;
    public const uint TingleStatus = 2492;
    public const uint ColdFogStatus = 2493;
    public const uint TouchOfFrostStatus = 2494;
    public const uint AngelsSnackStatus = 2495;
    public const uint DragonForceStatus = 2500;
    public const uint PhantomFlurryStatus = 2502;
    public const uint WingedReprobationStatus = 3640;
    public const uint WingedRedemptionStatus = 3641;
    public const uint CandyCaneStatus = 3642;
    public const uint MortalFlameStatus = 3643;
    public const uint BreathOfMagicStatus = 3712;
    public const uint SwiftcastStatus = 167;
    public const uint SurecastStatus = 160;
    public const uint AddleStatus = 1203;
    public const uint LucidStatus = 1204;
    public const uint RaisePendingStatus = 148;
    public const uint StunStatus = 2;

    // 7.58 职能技能解锁等级。
    public const byte AddleLevel = 8;
    public const byte LucidLevel = 14;
    public const byte SwiftcastLevel = 18;
    public const byte SurecastLevel = 44;

    /// <summary>
    /// 离线确定性计算青魔法师公开常量、动作目录与 1..80 级动作表的 SHA-256 指纹（小写十六进制）。
    /// </summary>
    public static string ComputeFactsHash() =>
        JobFactsHasher.ComputeHash(
            typeof(BlueMageJobFacts),
            catalog: BlueMageActions.Catalog,
            actionsForLevel: BlueMageActionTable.ForLevel);
}
