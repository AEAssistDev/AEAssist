using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Ninja.NinjaActions;
using static AEAssist4.Jobs.Ninja.NinjaGaugeModel;
using static AEAssist4.Jobs.Ninja.NinjaJobFacts;

namespace AEAssist4.Jobs.Ninja;

/// <summary>结算忍者忍气、风缠、结印序列、天地人连发、分身之术与隐遁/命水状态。</summary>
internal sealed class NinjaSimulationHooks : IJobSimulationHooks
{
    private const long MudraStepGcdMs = 500;
    private const int BunshinSingleBonus = 160;
    private const int BunshinAoeBonus = 80;
    private const int HollowNozuchiBonus = 70;
    private const int MeisuiPotencyBonus = 150;
    private const int KazematoiBonus = 100;

    public bool? EvaluateCondition(uint actionId, ISimulatedWorldView world) => actionId switch
    {
        // 忍气消费技能需要 50 忍气（是生灭法/虾蟆仙还需秘技预备）。
        7401 or 7402 or 16493 => Read(world, NinkiSlot) >= NinkiCost,
        36959 or 36960 => Read(world, NinkiSlot) >= NinkiCost && world.HasPlayerStatus(HigiStatus),
        // 天地人三步序列按状态层数 3 -> 2 -> 1 逐发解锁。
        18873 => world.HasPlayerStatus(TenChiJinStatus) && world.PlayerStatusStacks(TenChiJinStatus) == 3,
        18876 or 18877 => world.HasPlayerStatus(TenChiJinStatus) && world.PlayerStatusStacks(TenChiJinStatus) == 2,
        18880 or 18881 => world.HasPlayerStatus(TenChiJinStatus) && world.PlayerStatusStacks(TenChiJinStatus) == 1,
        _ => null
    };

    public int? AdjustPotency(uint actionId, int basePotency, ISimulatedWorldView world)
    {
        var potency = basePotency;
        var hasBunshin = world.HasPlayerStatus(BunshinStatus);

        switch (actionId)
        {
            case 2255 when world.LastComboActionId == GustSlash.CanonicalId
                && Read(world, KazematoiSlot) > 0:
                potency += KazematoiBonus;
                break;

            case 2260:
                potency = NinjutsuPotency(world);
                break;

            case 16488 when world.LastComboActionId == DeathBlossom.CanonicalId
                && world.PlayerLevel >= HollowNozuchiLevel
                && world.HasPlayerStatus(DotonStatus):
                potency += HollowNozuchiBonus;
                break;

            case 25774 when world.PlayerLevel >= HollowNozuchiLevel
                && world.HasPlayerStatus(DotonStatus):
                potency += HollowNozuchiBonus;
                break;

            case 7402 or 36960 when world.HasPlayerStatus(MeisuiStatus):
                potency += MeisuiPotencyBonus;
                break;
        }

        if (hasBunshin && IsWeaponskill(actionId))
            potency += IsAoeWeaponskill(actionId) ? BunshinAoeBonus : BunshinSingleBonus;

        return potency == basePotency ? null : potency;
    }

    public void ApplyAfterAction(uint actionId, ISimulatedWorldView world, ISimulatedWorldMutator mutator)
    {
        // 分身追击：任意战技命中消耗 1 层分身并增加 5 点忍气。
        if (IsWeaponskill(actionId) && world.HasPlayerStatus(BunshinStatus))
        {
            mutator.RemovePlayerStatus(BunshinStatus, singleStack: true);
            AddGauge(world, mutator, NinkiSlot, 5);
        }

        switch (actionId)
        {
            // 单体与范围战技连击产生忍气与风缠。
            case 2240 or 2247:
                if (world.PlayerLevel >= NinkiMasteryLevel)
                    AddGauge(world, mutator, NinkiSlot, 5);
                break;

            case 2242 when world.LastComboActionId == GustSlash.CanonicalId:
                if (world.PlayerLevel >= NinkiMasteryLevel)
                    AddGauge(world, mutator, NinkiSlot, 5);
                break;

            case 2255 when world.LastComboActionId == AeolianEdge.CanonicalId:
                if (world.PlayerLevel >= NinkiMasteryLevel)
                    AddGauge(world, mutator, NinkiSlot, 15);
                if (Read(world, KazematoiSlot) > 0)
                    AddGauge(world, mutator, KazematoiSlot, -1);
                break;

            case 3563 when world.LastComboActionId == ArmorCrush.CanonicalId:
                if (world.PlayerLevel >= NinkiMasteryLevel)
                    AddGauge(world, mutator, NinkiSlot, 15);
                AddGauge(world, mutator, KazematoiSlot, 2);
                break;

            case 2254:
                if (world.PlayerLevel >= NinkiMasteryLevel)
                    AddGauge(world, mutator, NinkiSlot, 5);
                break;

            case 16488 when world.LastComboActionId == HakkeMujinsatsu.CanonicalId:
                if (world.PlayerLevel >= NinkiMasteryLevel)
                    AddGauge(world, mutator, NinkiSlot, 10);
                break;

            case 25777 or 25778:
                AddGauge(world, mutator, NinkiSlot, 5);
                break;

            case 25774:
                AddGauge(world, mutator, NinkiSlot, 10);
                break;

            // 结印手势：0.5 秒公共复唱推进，生杀予夺期间不耗层数，并在结印状态编码手势序列。
            case 2259 or 2261 or 2263:
                ApplyMudraStep(actionId, world, mutator);
                break;

            // 忍术施放：按结印序列附加水遁/月影雷兽/土遁效果，清除结印与生杀予夺。
            case 2260:
                ApplyNinjutsuOutcome(world, mutator);
                break;

            // 天地人启用与三连发推进。
            case 7403:
                mutator.ApplyPlayerStatus(TenChiJinStatus, 6_000, 3);
                break;

            case 18873 or 18876 or 18877:
                mutator.RemovePlayerStatus(TenChiJinStatus, singleStack: true);
                break;

            case 18880:
                mutator.RemovePlayerStatus(TenChiJinStatus);
                mutator.ApplyPlayerStatus(DotonStatus, 18_000);
                break;

            case 18881:
                mutator.RemovePlayerStatus(TenChiJinStatus);
                mutator.ApplyPlayerStatus(ShadowWalkerStatus, 20_000);
                break;

            // 介毒之术 +40 忍气，命水 +50 忍气，忍气技 -50 忍气。
            case DokumoriId:
                if (world.PlayerLevel >= NinkiMasteryLevel)
                    AddGauge(world, mutator, NinkiSlot, 40);
                break;

            case 16489:
                AddGauge(world, mutator, NinkiSlot, 50);
                break;

            case 7401 or 7402 or 16493 or 36959 or 36960:
                AddGauge(world, mutator, NinkiSlot, -NinkiCost);
                break;

            case 2245 when !world.InCombat:
                mutator.AdvanceActionRecastMs(Ten.CanonicalId, MudraRecastMs * 2L);
                break;
        }
    }

    private static void ApplyMudraStep(uint actionId, ISimulatedWorldView world, ISimulatedWorldMutator mutator)
    {
        var gcdAdvanceMs = (long)HastedGcdRecastMs - MudraStepGcdMs;
        if (gcdAdvanceMs > 0)
            mutator.AdvanceActionRecastMs(SpinningEdge.CanonicalId, gcdAdvanceMs);

        if (actionId == Ten.CanonicalId && world.HasPlayerStatus(KassatsuStatus))
            mutator.AdvanceActionRecastMs(Ten.CanonicalId, MudraRecastMs);

        var code = MudraCode(actionId);
        var prev = world.HasPlayerStatus(MudraStatus) ? world.PlayerStatusStacks(MudraStatus) : 0;
        int next;
        if (prev == 0)
        {
            next = code;
        }
        else if (prev is >= 1 and <= 3)
        {
            next = prev == code ? 255 : prev * 4 + code;
        }
        else if (prev is >= 5 and <= 15)
        {
            var m1 = prev / 4;
            var m2 = prev % 4;
            next = code == m1 || code == m2 ? 255 : prev * 4 + code;
        }
        else
        {
            next = 255;
        }

        mutator.ApplyPlayerStatus(MudraStatus, 6_000, (byte)next);
    }

    private static void ApplyNinjutsuOutcome(ISimulatedWorldView world, ISimulatedWorldMutator mutator)
    {
        var outcome = ResolveNinjutsuOutcome(world);
        mutator.RemovePlayerStatus(MudraStatus);
        if (world.HasPlayerStatus(KassatsuStatus))
            mutator.RemovePlayerStatus(KassatsuStatus);

        switch (outcome)
        {
            case RaitonId when world.PlayerLevel >= RaijuLevel:
                var currentRaiju = world.HasPlayerStatus(RaijuReadyStatus)
                    ? world.PlayerStatusStacks(RaijuReadyStatus)
                    : 0;
                mutator.ApplyPlayerStatus(RaijuReadyStatus, 30_000, (byte)Math.Min(3, currentRaiju + 1));
                break;

            case SuitonId or HutonId:
                mutator.ApplyPlayerStatus(ShadowWalkerStatus, 20_000);
                break;

            case DotonId:
                mutator.ApplyPlayerStatus(DotonStatus, 18_000);
                break;
        }
    }

    private static int NinjutsuPotency(ISimulatedWorldView world)
    {
        var outcome = ResolveNinjutsuOutcome(world);
        var potency = outcome switch
        {
            FumaShurikenId => 500,
            KatonId => 350,
            RaitonId => 740,
            HyotonId => 350,
            HutonId => 240,
            DotonId => 480,
            SuitonId => 580,
            GokaMekkyakuId => 850,
            HyoshoRanryuId => 1300,
            _ => 0
        };

        if (potency > 0 && world.HasPlayerStatus(KassatsuStatus))
            potency = (int)MathF.Round(potency * 1.3f);

        if (outcome is KatonId or GokaMekkyakuId
            && world.PlayerLevel >= HollowNozuchiLevel
            && world.HasPlayerStatus(DotonStatus))
        {
            potency += HollowNozuchiBonus;
        }

        return potency;
    }

    private static uint ResolveNinjutsuOutcome(ISimulatedWorldView world)
    {
        var stacks = world.HasPlayerStatus(MudraStatus) ? world.PlayerStatusStacks(MudraStatus) : 0;
        var kassatsu = world.HasPlayerStatus(KassatsuStatus);
        if (stacks is >= 1 and <= 3)
            return FumaShurikenId;

        if (stacks is >= 5 and <= 15)
        {
            var m1 = stacks / 4;
            var m2 = stacks % 4;
            if (m1 == m2 || m1 is < 1 or > 3 || m2 is < 1 or > 3)
                return 0;

            return m2 switch
            {
                1 => kassatsu && world.PlayerLevel >= EnhancedKassatsuLevel ? GokaMekkyakuId : KatonId,
                2 => RaitonId,
                _ => kassatsu && world.PlayerLevel >= EnhancedKassatsuLevel ? HyoshoRanryuId : HyotonId
            };
        }

        if (stacks is >= 21 and <= 63)
        {
            var m3 = stacks % 4;
            return m3 switch
            {
                1 => HutonId,
                2 => DotonId,
                3 => SuitonId,
                _ => 0
            };
        }

        return 0;
    }

    private static int MudraCode(uint actionId) => actionId switch
    {
        2259 => 1,
        2261 => 2,
        2263 => 3,
        _ => 0
    };

    private static bool IsWeaponskill(uint actionId) => actionId is
        2240 or 2242 or 2255 or 3563 or 2247 or 2254 or 16488 or 25777 or 25778 or 25774;

    private static bool IsAoeWeaponskill(uint actionId) => actionId is 2254 or 16488 or 25774;

    private static int Read(ISimulatedWorldView world, byte slot) =>
        world.TryReadCustomGaugeField(slot, out var value) ? value : 0;

    private static void AddGauge(ISimulatedWorldView world, ISimulatedWorldMutator mutator, byte slot, int delta) =>
        mutator.TryWriteCustomGaugeField(slot, Math.Clamp(Read(world, slot) + delta, 0, Fields[slot].MaxValue));
}
