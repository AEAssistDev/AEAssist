using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace AEAssist4.JobPack.WhiteMage;

/// <summary>国服 PvE 状态、等级特性与百合机制。</summary>
public static class WhiteMageJobFacts
{
    /// <summary>
    /// 这份白魔法师事实与动作表的稳定哈希：等于 <see cref="ComputeFactsHash"/> 的输出，以编译期常量提交。
    /// Fidelity 的 <c>EveryJobPackExposesAFactsHashMatchingItsOwnFacts</c> 负责离线对账。
    /// </summary>
    public const string FactsHash = "9f7e9f28df62345c5f289afb81fad93faff51b2182e61e71d7278f41f80f59cc";

    public const byte LilyLevel = 52;
    public const byte BloodLilyLevel = 74;
    public const byte SacredSightLevel = 92;
    public const byte LilyCap = 3;
    public const long LilyIntervalMs = 20_000;
    public const uint AeroStatus = 143;
    public const uint AeroIIStatus = 144;
    public const uint DiaStatus = 1871;
    public const uint PresenceStatus = 157;
    public const uint SacredSightStatus = 3879;
    public const uint RegenStatus = 158;
    public const uint MedicaIIStatus = 150;
    public const uint MedicaIIIStatus = 3880;
    public const uint ThinAirStatus = 1217;
    public const uint SwiftcastStatus = 167;
    public const uint RaisePendingStatus = 148;
    public const uint BenisonStatus = 1218;
    public const uint AquaveilStatus = 2708;
    public const uint AsylumStatus = 1911;
    public const uint BellStatus = 2709;
    public const uint ConfessionStatus = 1219;
    public const uint TemperanceStatus = 1872;
    public const uint TemperancePartyStatus = 1873;
    public const uint DivineGraceStatus = 3881;
    public const uint DivineCaressStatus = 3903;
    public const float AttackRange = 25;
    public const float HealRange = 30;
    public const float GroupHealRadius = 20;
    public const float CureIIIRadius = 10;
    public const float AsylumRadius = 15;
    public const float BellRadius = 20;
    public const float AssizeRadius = 20;

    /// <summary>
    /// 离线确定性计算白魔法师公开常量、动作目录、时序与 1..100 级动作表的 SHA-256 指纹（小写十六进制）。
    /// 不在运行期启动路径调用，专供 Fidelity 对账与更新 <see cref="FactsHash"/> 常量。
    /// </summary>
    public static string ComputeFactsHash()
    {
        var text = new StringBuilder(16_384);
        var fields = typeof(WhiteMageJobFacts)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && !string.Equals(field.Name, nameof(FactsHash), StringComparison.Ordinal))
            .OrderBy(field => field.Name, StringComparer.Ordinal);
        foreach (var field in fields)
        {
            var value = Convert.ToString(field.GetRawConstantValue(), CultureInfo.InvariantCulture);
            text.Append("const:").Append(field.Name).Append('=').Append(value).Append('\n');
        }

        foreach (var entry in WhiteMageActions.Catalog.Entries)
        {
            text.Append(CultureInfo.InvariantCulture,
                $"cat:{entry.Key.Value}|{entry.Kind}|{entry.CanonicalId}|{entry.TargetCompatibility}|{entry.RequiresReplacementResolution}|{entry.StartsBurst}|{entry.IsOffensiveAoe}|{entry.AoeReplacementId}\n");
        }

        var timing = WhiteMageJobWorld.SpellTiming;
        text.Append(CultureInfo.InvariantCulture,
            $"timing:{timing.GcdRecastGroup}|{timing.HasteStatusId}|{timing.HasteMultiplier}\n");

        for (byte level = 1; level <= 100; level++)
        {
            text.Append("lvl:").Append(level.ToString(CultureInfo.InvariantCulture)).Append('\n');
            var specs = WhiteMageActionTable.ForLevel(level);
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
