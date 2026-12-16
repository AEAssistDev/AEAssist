using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Dragoon;
using AEAssist4.Jobs.Monk;
using AEAssist4.Jobs.Ninja;
using AEAssist4.Jobs.Reaper;
using AEAssist4.Jobs.Samurai;
using AEAssist4.Jobs.Viper;

namespace AEAssist4.Simulation.Melee;

/// <summary>
/// 面向全六近战职业的离线身位前瞻器（零堆分配）：
/// 依据模拟世界当前目标、玩家状态、连击与量谱推算下一跳期望身位（0=无, 1=背, 2=侧），
/// 持有真北（1250）或面对全向目标时返回 <see cref="JobActionPositional.None"/>，便于配合 <see cref="MeleeEncounterDriver"/> 做职业无关测试。
/// </summary>
public static class MeleePositionalForecast
{
    /// <summary>推算当前模拟世界近战玩家下一跳期望站立的身位扇区。</summary>
    public static byte Predict(SimulatedCombatWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);

        var player = world.Player;
        if (!world.IsInCombat || player.IsDead)
            return JobActionPositional.None;

        if (world.CurrentTargetObjectId is not { } targetId
            || !world.TryReadLiveEntity(targetId, out var target)
            || target.IsTargetable != true
            || target.IsHostile != true
            || target.IsDead == true
            || target.IsOmnidirectional == true)
        {
            return JobActionPositional.None;
        }

        Span<StatusSnapshot> statuses = stackalloc StatusSnapshot[64];
        var statusCount = world.TryCopyStatuses(statuses, out var copied) ? copied : 0;
        var playerId = player.ObjectId;

        var hasTrueNorth = false;
        var hasCoeurlForm = false;
        var hasPerfectBalance = false;
        var hasMudraOrTcj = false;
        var hasMeikyo = false;
        var hasSoulReaverOrExecutioner = false;
        var hasEnshrouded = false;
        var hasEnhancedGibbet = false;
        var hasEnhancedGallows = false;
        var hasReawakened = false;
        var huntersInstinctMs = 0L;
        var swiftscaledMs = 0L;

        for (var i = 0; i < statusCount; i++)
        {
            ref readonly var st = ref statuses[i];
            if (st.TargetObjectId != playerId)
                continue;

            var id = st.StatusId;
            if (id == JobActionPositional.TrueNorthStatusId)
                hasTrueNorth = true;
            else if (id == MonkJobFacts.CoeurlFormStatus)
                hasCoeurlForm = true;
            else if (id == MonkJobFacts.PerfectBalanceStatus)
                hasPerfectBalance = true;
            else if (id == NinjaJobFacts.MudraStatus || id == NinjaJobFacts.TenChiJinStatus)
                hasMudraOrTcj = true;
            else if (id == SamuraiJobFacts.MeikyoShisuiStatus)
                hasMeikyo = true;
            else if (id == ReaperJobFacts.SoulReaverStatus || id == ReaperJobFacts.ExecutionerStatus)
                hasSoulReaverOrExecutioner = true;
            else if (id == ReaperJobFacts.EnshroudedStatus)
                hasEnshrouded = true;
            else if (id == ReaperJobFacts.EnhancedGibbetStatus)
                hasEnhancedGibbet = true;
            else if (id == ReaperJobFacts.EnhancedGallowsStatus)
                hasEnhancedGallows = true;
            else if (id == ViperJobFacts.ReawakenedStatus)
                hasReawakened = true;
            else if (id == ViperJobFacts.HuntersInstinctStatus)
                huntersInstinctMs = Math.Max(huntersInstinctMs, st.RemainingMs ?? 0L);
            else if (id == ViperJobFacts.SwiftscaledStatus)
                swiftscaledMs = Math.Max(swiftscaledMs, st.RemainingMs ?? 0L);
        }

        if (hasTrueNorth)
            return JobActionPositional.None;

        var level = world.EffectivePlayerLevel;
        var comboId = world.ReadPlayer() is { Combo: { RemainingMs: > 0 } combo } ? combo.LastActionId : 0u;
        var hasGauge = world.TryReadGauge(out var gauge);

        return player.Job switch
        {
            JobId.Monk => PredictMonk(hasCoeurlForm, hasPerfectBalance, hasGauge ? gauge.Monk : null, level),
            JobId.Dragoon => PredictDragoon(comboId, level),
            JobId.Ninja => PredictNinja(hasMudraOrTcj, comboId, hasGauge ? gauge.Ninja : null, level),
            JobId.Samurai => PredictSamurai(hasMeikyo, comboId, hasGauge ? gauge.Samurai : null, level),
            JobId.Reaper => PredictReaper(hasSoulReaverOrExecutioner, hasEnshrouded, hasEnhancedGibbet, hasEnhancedGallows, hasGauge ? gauge.Reaper : null),
            JobId.Viper => PredictViper(hasReawakened, comboId, hasGauge ? gauge.Viper : null, huntersInstinctMs, swiftscaledMs, level),
            _ => JobActionPositional.None
        };
    }

    private static byte PredictMonk(bool hasCoeurlForm, bool hasPerfectBalance, MonkGauge? gauge, byte level)
    {
        if (!hasCoeurlForm || hasPerfectBalance)
            return JobActionPositional.None;
        if (gauge is { CoeurlFury: 0 } && level >= 30)
            return JobActionPositional.Rear;
        return JobActionPositional.Flank;
    }

    private static byte PredictDragoon(uint comboId, byte level)
    {
        if ((comboId == DragoonJobFacts.DisembowelId || comboId == DragoonJobFacts.SpiralBlowId) && level >= DragoonJobFacts.ChaosThrustLevel)
            return JobActionPositional.Rear;
        if ((comboId == DragoonJobFacts.ChaosThrustId || comboId == DragoonJobFacts.ChaoticSpringId) && level >= DragoonJobFacts.WheelingThrustLevel)
            return JobActionPositional.Rear;
        if ((comboId == DragoonJobFacts.FullThrustId || comboId == DragoonJobFacts.HeavensThrustId) && level >= DragoonJobFacts.FangAndClawLevel)
            return JobActionPositional.Flank;
        return JobActionPositional.None;
    }

    private static byte PredictNinja(bool hasMudraOrTcj, uint comboId, NinjaGauge? gauge, byte level)
    {
        if (hasMudraOrTcj || comboId != NinjaActions.GustSlash.CanonicalId)
            return JobActionPositional.None;
        if (level >= NinjaJobFacts.ArmorCrushLevel && gauge is { Kazematoi: 0 })
            return JobActionPositional.Flank;
        return level >= NinjaJobFacts.AeolianEdgeLevel ? JobActionPositional.Rear : JobActionPositional.None;
    }

    private static byte PredictSamurai(bool hasMeikyo, uint comboId, SamuraiGauge? gauge, byte level)
    {
        if (hasMeikyo && gauge is { } sam)
        {
            if ((sam.Sen & SamuraiSen.Getsu) == 0 && level >= SamuraiJobFacts.GekkoLevel)
                return JobActionPositional.Rear;
            if ((sam.Sen & SamuraiSen.Ka) == 0 && level >= SamuraiJobFacts.KashaLevel)
                return JobActionPositional.Flank;
            return JobActionPositional.None;
        }

        if (comboId == SamuraiActions.Jinpu.CanonicalId && level >= SamuraiJobFacts.GekkoLevel)
            return JobActionPositional.Rear;
        if (comboId == SamuraiActions.Shifu.CanonicalId && level >= SamuraiJobFacts.KashaLevel)
            return JobActionPositional.Flank;
        return JobActionPositional.None;
    }

    private static byte PredictReaper(
        bool hasSoulReaverOrExecutioner,
        bool hasEnshrouded,
        bool hasEnhancedGibbet,
        bool hasEnhancedGallows,
        ReaperGauge? gauge)
    {
        if (hasEnshrouded)
            return JobActionPositional.None;

        // 实战中持有妖异之镰/处刑人或红魂 >= 50 准备打隐匿挥割/暴食时，玩家会提前向强化增益对应身位靠拢。
        var soul = gauge?.Soul ?? 0;
        if (!hasSoulReaverOrExecutioner && soul < ReaperJobFacts.SoulCost)
            return JobActionPositional.None;

        if (hasEnhancedGibbet)
            return JobActionPositional.Flank;
        if (hasEnhancedGallows)
            return JobActionPositional.Rear;
        return JobActionPositional.None;
    }

    private static byte PredictViper(
        bool hasReawakened,
        uint comboId,
        ViperGauge? gauge,
        long huntersInstinctMs,
        long swiftscaledMs,
        byte level)
    {
        if (hasReawakened)
            return JobActionPositional.None;

        if (gauge is { } viper)
        {
            switch (viper.DreadCombo)
            {
                case ViperDreadCombo.HuntersCoil:
                    return JobActionPositional.Rear;
                case ViperDreadCombo.SwiftskinsCoil:
                    return JobActionPositional.Flank;
                case ViperDreadCombo.Dreadwinder:
                    return swiftscaledMs < huntersInstinctMs ? JobActionPositional.Rear : JobActionPositional.Flank;
            }
        }

        if (level >= ViperJobFacts.FinisherLevel)
        {
            if (comboId == ViperActions.HuntersSting.CanonicalId)
                return JobActionPositional.Flank;
            if (comboId == ViperActions.SwiftskinsSting.CanonicalId)
                return JobActionPositional.Rear;
        }

        return JobActionPositional.None;
    }
}
