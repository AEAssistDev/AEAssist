using System.Numerics;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;

namespace AEAssist4.Trust;

/// <summary>进本前战备执行结果摘要。</summary>
public readonly record struct PreDutyPrepSummary(
    bool EquippedRecommendedGear,
    bool RepairedGear,
    bool UsedNpcRepair,
    bool ExtractedMateria,
    int LowestDurabilityPercent);

/// <summary>消耗品状态快照（供战前/Boss 前自动补给判定）。</summary>
public readonly record struct ConsumableBuffSnapshot(
    bool HasFoodBuff,
    float FoodRemainingSec,
    bool HasSpiritbondBuff,
    bool HasCompanyExpBuff);

/// <summary>团灭/死亡地面恢复状态快照。</summary>
public readonly record struct DeathRecoveryStep(
    bool IsRecovering,
    bool ConfirmedRevive,
    Vector3? GroundReturnDestination);

/// <summary>
/// 战备维护、消耗品自动补给与团灭地面恢复服务：
/// 1) 进本前最强装备、装备耐久检查与暗物质自修/NPC 修理、魔晶石精炼；
/// 2) 战前/Boss 前自动使用食物（NQ/HQ）、精炼药与军票经验卷轴（内置 150~350ms 拟人防抖节流）；
/// 3) 团灭/死亡后自动确认返回起始点并规划地面回跑目标（严禁任何瞬移）。
/// </summary>
public sealed class PrepAndRecoveryService
{
    /// <summary>FFXIV HQ 物品 ID 偏移量（HQ = 原始 ItemId + 1_000_000）。</summary>
    public const uint HighQualityItemOffset = 1_000_000u;

    /// <summary>拟人防抖最小间隔（毫秒）。</summary>
    public const int MinHumanJitterMs = 150;

    /// <summary>拟人防抖最大间隔（毫秒）。</summary>
    public const int MaxHumanJitterMs = 350;

    /// <summary>同类型消耗品补吃重检节流（毫秒）。</summary>
    public const long ConsumableRetryCooldownMs = 10_000L;

    private readonly IMemApiDutyControl _dutyControl;
    private readonly IMemApiWorldInteraction _worldInteraction;
    private readonly IMemApiAction _action;
    private readonly IClock _clock;
    private readonly Func<bool>? _extractMateriaCallback;
    private readonly WorldInteractableSnapshot[] _interactableScratch = new WorldInteractableSnapshot[32];

    private long _nextHumanActionAllowedMs;
    private long _lastFoodAttemptMs = long.MinValue;
    private long _lastSpiritbondAttemptMs = long.MinValue;
    private long _lastExpScrollAttemptMs = long.MinValue;
    private uint _jitterSeed = 0x9E37_79B9u;

    private bool _recoveringFromDeath;
    private Vector3? _deathReturnDestination;

    /// <summary>构造战备与恢复服务。</summary>
    public PrepAndRecoveryService(
        IMemApiDutyControl dutyControl,
        IMemApiWorldInteraction worldInteraction,
        IMemApiAction action,
        IClock clock,
        Func<bool>? extractMateriaCallback = null)
    {
        _dutyControl = dutyControl ?? throw new ArgumentNullException(nameof(dutyControl));
        _worldInteraction = worldInteraction ?? throw new ArgumentNullException(nameof(worldInteraction));
        _action = action ?? throw new ArgumentNullException(nameof(action));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _extractMateriaCallback = extractMateriaCallback;
    }

    /// <summary>当前是否正处于死亡复活后的地面回跑恢复阶段。</summary>
    public bool IsRecoveringFromDeath => _recoveringFromDeath;

    /// <summary>下一次允许触发拟人交互/吃药的插件单调时刻（毫秒）。</summary>
    public long NextHumanActionAllowedMs => _nextHumanActionAllowedMs;

    /// <summary>执行一次进本前战备流程（最强装备 → 耐久检查与修理 → 精炼魔晶石）。</summary>
    public PreDutyPrepSummary ExecutePreDutyPrep(DutyRunPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var equipped = false;
        if (plan.AutoEquipRecommendedGear)
            equipped = _dutyControl.TryEquipRecommendedGear();

        var durability = _dutyControl.ReadEquippedDurability(plan.RepairThresholdPercent);
        var repaired = false;
        var usedNpcRepair = false;

        if (plan.RepairMode != TrustRepairMode.Disabled
            && durability.EquippedItemCount > 0
            && (durability.ItemsBelowThresholdCount > 0
                || durability.HasBrokenItem
                || durability.LowestConditionPercent <= plan.RepairThresholdPercent))
        {
            if (plan.RepairMode is TrustRepairMode.SelfDarkMatter or TrustRepairMode.SelfThenNpc)
            {
                repaired = _dutyControl.TrySelfRepairEquipped();
            }

            if (!repaired && plan.RepairMode is TrustRepairMode.NpcRepair or TrustRepairMode.SelfThenNpc)
            {
                usedNpcRepair = TryInteractNearbyRepairNpc(plan.NpcRepairSearchRangeYalms);
                repaired = usedNpcRepair;
            }
        }

        var extracted = false;
        if (plan.AutoExtractMateria && _extractMateriaCallback is not null)
            extracted = _extractMateriaCallback();

        return new PreDutyPrepSummary(
            EquippedRecommendedGear: equipped,
            RepairedGear: repaired,
            UsedNpcRepair: usedNpcRepair,
            ExtractedMateria: extracted,
            LowestDurabilityPercent: durability.LowestConditionPercent);
    }

    /// <summary>
    /// 在战前或 Boss 前检查并按需使用食物（NQ/HQ）、精炼药与军票经验卷轴。
    /// 每次使用严格遵守 150~350ms 拟人防抖与 10s 同类冷却，返回本次使用的物品 ID（未使用返回 0）。
    /// </summary>
    public uint TryMaintainConsumables(DutyRunPlan plan, in ConsumableBuffSnapshot buffs, bool canUseItemsNow)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!canUseItemsNow)
            return 0u;

        var nowMs = _clock.ElapsedMs;
        if (nowMs < _nextHumanActionAllowedMs)
            return 0u;

        // 1. 食物（NQ/HQ）
        if (plan.FoodItemId != 0
            && (!buffs.HasFoodBuff || buffs.FoodRemainingSec < plan.FoodRefreshRemainingSec)
            && IsCooldownReady(nowMs, _lastFoodAttemptMs))
        {
            var effectiveFoodId = ResolveFoodItemId(plan.FoodItemId, plan.FoodHighQuality);
            if (TryUseInventoryItem(effectiveFoodId, nowMs))
            {
                _lastFoodAttemptMs = nowMs;
                return effectiveFoodId;
            }
        }

        // 2. 精炼药
        if (plan.SpiritbondPotionItemId != 0
            && !buffs.HasSpiritbondBuff
            && IsCooldownReady(nowMs, _lastSpiritbondAttemptMs))
        {
            if (TryUseInventoryItem(plan.SpiritbondPotionItemId, nowMs))
            {
                _lastSpiritbondAttemptMs = nowMs;
                return plan.SpiritbondPotionItemId;
            }
        }

        // 3. 军票经验卷轴
        if (plan.CompanyExpScrollItemId != 0
            && !buffs.HasCompanyExpBuff
            && IsCooldownReady(nowMs, _lastExpScrollAttemptMs))
        {
            if (TryUseInventoryItem(plan.CompanyExpScrollItemId, nowMs))
            {
                _lastExpScrollAttemptMs = nowMs;
                return plan.CompanyExpScrollItemId;
            }
        }

        return 0u;
    }

    /// <summary>
    /// 评估死亡确认与复活后地面回跑恢复状态（纯地面回跑，严禁瞬移）。
    /// </summary>
    public DeathRecoveryStep UpdateDeathRecovery(
        bool isPlayerDead,
        Vector3 currentPlayerPos,
        Vector3? resumeCheckpointPos,
        float arrivalRadiusYalms = 2.5f)
    {
        var nowMs = _clock.ElapsedMs;

        if (isPlayerDead)
        {
            _recoveringFromDeath = true;
            if (resumeCheckpointPos.HasValue)
                _deathReturnDestination = resumeCheckpointPos;

            var confirmed = false;
            if (_dutyControl.IsRevivePromptOpen() && nowMs >= _nextHumanActionAllowedMs)
            {
                confirmed = _dutyControl.TryConfirmRevive();
                ScheduleNextHumanJitter(nowMs);
            }

            return new DeathRecoveryStep(
                IsRecovering: true,
                ConfirmedRevive: confirmed,
                GroundReturnDestination: null);
        }

        if (!_recoveringFromDeath)
            return new DeathRecoveryStep(false, false, null);

        if (_deathReturnDestination is not { } returnPos)
        {
            _recoveringFromDeath = false;
            return new DeathRecoveryStep(false, false, null);
        }

        var dx = currentPlayerPos.X - returnPos.X;
        var dz = currentPlayerPos.Z - returnPos.Z;
        if ((dx * dx) + (dz * dz) <= arrivalRadiusYalms * arrivalRadiusYalms)
        {
            _recoveringFromDeath = false;
            _deathReturnDestination = null;
            return new DeathRecoveryStep(false, false, null);
        }

        return new DeathRecoveryStep(
            IsRecovering: true,
            ConfirmedRevive: false,
            GroundReturnDestination: returnPos);
    }

    /// <summary>重置死亡恢复与消耗品节流计时状态（切换副本或新一轮开始时调用）。</summary>
    public void ResetSession()
    {
        _recoveringFromDeath = false;
        _deathReturnDestination = null;
        _lastFoodAttemptMs = long.MinValue;
        _lastSpiritbondAttemptMs = long.MinValue;
        _lastExpScrollAttemptMs = long.MinValue;
        _nextHumanActionAllowedMs = 0L;
    }

    /// <summary>在内部 150~350ms 拟人防抖窗口内检查当前是否允许执行交互类动作，并在触发后自动推进窗口。</summary>
    public bool TryConsumeHumanJitterSlot()
    {
        var nowMs = _clock.ElapsedMs;
        if (nowMs < _nextHumanActionAllowedMs)
            return false;

        ScheduleNextHumanJitter(nowMs);
        return true;
    }

    private uint ResolveFoodItemId(uint baseItemId, bool preferHighQuality)
    {
        if (!preferHighQuality || baseItemId >= HighQualityItemOffset)
            return baseItemId;

        var hqId = baseItemId + HighQualityItemOffset;
        var hqState = _action.ReadItemState(hqId);
        return hqState.Owned ? hqId : baseItemId;
    }

    private bool TryUseInventoryItem(uint itemId, long nowMs)
    {
        var state = _action.ReadItemState(itemId);
        if (!state.Owned || state.RecastActive)
            return false;

        var result = _action.TryUseAction(itemId, NativeActionKind.Item, ResolvedActionTarget.ForObjectId(0xE000_0000UL));
        ScheduleNextHumanJitter(nowMs);
        return result.Succeeded;
    }

    private bool TryInteractNearbyRepairNpc(float maxRangeYalms)
    {
        var count = _worldInteraction.CopyInteractables(_interactableScratch, maxRangeYalms);
        for (var i = 0; i < count; i++)
        {
            ref readonly var item = ref _interactableScratch[i];
            if (item.Kind == WorldInteractableKind.EventNpc && item.IsInteractable)
            {
                if (_worldInteraction.TryInteract(item.EntityId))
                    return true;
            }
        }

        return false;
    }

    private void ScheduleNextHumanJitter(long nowMs)
    {
        // Xorshift32 确定性轻量拟人抖动（150~350ms，单线程零分配）。
        var x = _jitterSeed ^ (uint)(nowMs & 0xFFFF_FFFFL);
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        if (x == 0)
            x = 0x6D2B_79F5u;
        _jitterSeed = x;

        var span = (uint)(MaxHumanJitterMs - MinHumanJitterMs + 1);
        var jitterMs = MinHumanJitterMs + (int)(x % span);
        _nextHumanActionAllowedMs = nowMs + jitterMs;
    }

    private static bool IsCooldownReady(long nowMs, long lastAttemptMs) =>
        lastAttemptMs == long.MinValue || (nowMs - lastAttemptMs) >= ConsumableRetryCooldownMs;
}
