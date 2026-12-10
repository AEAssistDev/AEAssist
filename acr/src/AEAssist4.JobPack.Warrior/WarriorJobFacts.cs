using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace AEAssist4.JobPack.Warrior;

/// <summary>战士 PvE 状态、等级特性与技能几何。</summary>
public static class WarriorJobFacts
{
    /// <summary>
    /// 这份战士事实与动作表的稳定哈希：等于 <see cref="ComputeFactsHash"/> 的输出，以编译期常量提交。
    /// Fidelity 的 <c>EveryJobPackExposesAFactsHashMatchingItsOwnFacts</c> 负责离线对账。
    /// </summary>
    public const string FactsHash = "9bc58c4c79d583554da0efbce1ca9755cab8956d7dff7586fb1154d016bde1f1";

    public const byte BeastCap = 100;
    public const byte BeastCost = 50;
    public const byte OverpowerLevel = 10;
    public const byte TomahawkLevel = 15;
    public const byte BeastLevel = 35;
    public const byte TempestAoeLevel = 40;
    public const byte TempestSingleLevel = 50;
    public const byte InfuriateMasteryLevel = 66;
    public const byte ReleaseLevel = 70;
    public const byte ChaosLevel = 72;
    public const byte NascentFlashLevel = 76;
    public const byte InnerChaosLevel = 80;
    public const byte BloodwhettingLevel = 82;
    public const byte RendLevel = 90;
    public const byte WrathLevel = 96;
    public const byte RuinationLevel = 100;
    public const byte ReleaseStacks = 3;
    public const long ReleaseDurationMs = 15_000;
    public const long InfuriateReductionMs = 5000;
    public const uint DefianceStatus = 91;
    public const uint BerserkStatus = 86;
    public const uint ReleaseStatus = 1177;
    public const uint TempestStatus = 2677;
    public const uint NascentChaosStatus = 1897;
    public const uint RendReadyStatus = 2624;
    public const uint RuinationReadyStatus = 3834;
    public const uint WrathReadyStatus = 3901;
    public const uint RawIntuitionStatus = 735;
    public const uint BloodwhettingStatus = 2678;
    public const uint NascentFlashStatus = 1857;
    public const uint NascentGlintStatus = 1858;
    public const uint StemTheFlowStatus = 2679;
    public const uint StemTheTideStatus = 2680;
    public const uint ThrillStatus = 87;
    public const uint RampartStatus = 1191;
    public const uint VengeanceStatus = 89;
    public const uint DamnationStatus = 3832;
    public const uint ReprisalStatus = 1193;
    public const uint ShakeStatus = 1457;
    public const uint HolmgangStatus = 409;
    public const float MeleeRange = 3;
    public const float CircleRadius = 5;
    public const float RangedReach = 20;
    public const float ProvokeRange = 25;
    public const float ShirkRange = 25;
    public const float NascentFlashRange = 30;

    /// <summary>
    /// 离线确定性计算战士公开常量、动作目录、增伤修正与 1..100 级动作表的 SHA-256 指纹（小写十六进制）。
    /// 不在运行期启动路径调用，专供 Fidelity 对账与更新 <see cref="FactsHash"/> 常量。
    /// </summary>
    public static string ComputeFactsHash()
    {
        var text = new StringBuilder(16_384);
        var fields = typeof(WarriorJobFacts)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && !string.Equals(field.Name, nameof(FactsHash), StringComparison.Ordinal))
            .OrderBy(field => field.Name, StringComparer.Ordinal);
        foreach (var field in fields)
        {
            var value = Convert.ToString(field.GetRawConstantValue(), CultureInfo.InvariantCulture);
            text.Append("const:").Append(field.Name).Append('=').Append(value).Append('\n');
        }

        foreach (var entry in WarriorActions.Catalog.Entries)
        {
            text.Append(CultureInfo.InvariantCulture,
                $"cat:{entry.Key.Value}|{entry.Kind}|{entry.CanonicalId}|{entry.TargetCompatibility}|{entry.RequiresReplacementResolution}|{entry.StartsBurst}|{entry.IsOffensiveAoe}|{entry.AoeReplacementId}\n");
        }

        foreach (var mod in WarriorJobWorld.Damage)
        {
            text.Append(CultureInfo.InvariantCulture,
                $"dmg:{mod.StatusId}|{mod.Side}|{mod.Multiplier}|{mod.PerStackBonus}|{mod.PartyWide}|{mod.Condition?.Kind}|{mod.Condition?.StatusId}|{mod.Condition?.Field.Id}|{mod.Condition?.Value}\n");
        }

        for (byte level = 1; level <= 100; level++)
        {
            text.Append("lvl:").Append(level.ToString(CultureInfo.InvariantCulture)).Append('\n');
            var specs = WarriorActionTable.ForLevel(level);
            for (var index = 0; index < specs.Count; index++)
                AppendSpec(text, specs[index]);
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static void AppendSpec(StringBuilder text, in SimulatedActionSpec spec)
    {
        text.Append(CultureInfo.InvariantCulture,
            $"  act:{spec.ActionId}|{spec.CanonicalId}|{spec.Kind}|{spec.Level}|{spec.Potency}|{spec.RecastMs}|{spec.Charges}|{spec.RangeYalms}|{spec.ResourceCost}|{spec.ReplacementInto}|{spec.ReplacementMinLevel}|{spec.CastMs}|{spec.AnimationLockMs}|{spec.RecastGroup}|{spec.UsesAdditionalGlobalCooldown}|{spec.AoeRadiusYalms}|{spec.AoeSecondaryPotencyMultiplier}|{spec.AoeFromSelf}|{spec.AoeConeHalfAngleRadians}|{spec.AoeAppliesTargetStatuses}|{spec.ComboDurationMs}|{spec.BreaksCombo}|{spec.ComboFromActionId}|{spec.ComboPotency}|{spec.RequiresDeadPartyMember}|{spec.RequiresDeadPlayer}|{spec.DispelsTargetStatus}|{spec.RestoreMpPercent}|{spec.InstantCastStatus}|{spec.FreeResourceStatus}|{spec.ConsumedStatusStack}|{spec.ReducedRecastActionId}|{spec.RecastReductionMs}|{spec.GuaranteedCriticalDirectHit}|{spec.GuaranteedCriticalDirectHitStatus}|{spec.ConsumeOnlyFirstAvailableStatus}\n");

        if (spec.Preconditions is { Count: > 0 } preconditions)
        {
            for (var i = 0; i < preconditions.Count; i++)
            {
                var c = preconditions[i];
                text.Append(CultureInfo.InvariantCulture, $"    pre:{c.Kind}|{c.StatusId}|{c.Field.Id}|{c.Value}\n");
            }
        }

        if (spec.AppliedStatuses is { Count: > 0 } statuses)
        {
            for (var i = 0; i < statuses.Count; i++)
            {
                var s = statuses[i];
                text.Append(CultureInfo.InvariantCulture,
                    $"    st:{s.StatusId}|{s.DurationMs}|{s.Stacks}|{s.Potency}|{s.TickIntervalMs}|{s.Side}|{s.RefreshOnly}|{s.Proc}|{s.ProcPermille}|{s.MaximumExtendedDurationMs}|{s.MpPerTick}|{s.CanDispel}|{s.StacksFromGauge.Id}|{s.Condition?.Kind}|{s.Condition?.StatusId}|{s.Condition?.Field.Id}|{s.Condition?.Value}\n");
            }
        }

        if (spec.GaugeEffects is { Count: > 0 } effects)
        {
            for (var i = 0; i < effects.Count; i++)
            {
                var g = effects[i];
                text.Append(CultureInfo.InvariantCulture,
                    $"    ge:{g.Kind}|{g.Field.Id}|{g.Value}|{g.Delta}|{g.DurationMs}|{g.SuppressRecastAdvance}|{g.Condition?.Kind}|{g.Condition?.StatusId}|{g.Condition?.Field.Id}|{g.Condition?.Value}\n");
            }
        }

        if (spec.ConsumedStatuses is { Count: > 0 } consumed)
        {
            text.Append("    cs:");
            for (var i = 0; i < consumed.Count; i++)
            {
                if (i > 0) text.Append(',');
                text.Append(consumed[i].ToString(CultureInfo.InvariantCulture));
            }
            text.Append('\n');
        }
    }
}
