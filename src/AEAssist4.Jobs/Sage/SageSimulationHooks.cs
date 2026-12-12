using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Sage.SageActions;
using static AEAssist4.Jobs.Sage.SageActionTable;
using static AEAssist4.Jobs.Sage.SageGaugeModel;
using static AEAssist4.Jobs.Sage.SageJobFacts;

namespace AEAssist4.Jobs.Sage;

/// <summary>结算贤者的均衡变招、蛇胆消耗与根素回复、蛇刺消耗、拯救层数及活化消耗。</summary>
internal sealed class SageSimulationHooks : IJobSimulationHooks
{
    public bool? EvaluateCondition(uint id, ISimulatedWorldView world)
    {
        var eukrasia = IsEukrasia(world);
        if (id == Eukrasia.CanonicalId)
            return !eukrasia;

        if (IsBaseEukrasiaTransformable(id))
            return !eukrasia;

        if (IsEukrasianAction(id))
            return eukrasia;

        if (IsAddersgallSpender(id))
            return Read(world, AddersgallSlot) > 0;

        if (id == Toxikon.CanonicalId || id == ToxikonIIId)
            return Read(world, AdderstingSlot) > 0;

        return null;
    }

    public void ApplyAfterAction(uint id, ISimulatedWorldView world, ISimulatedWorldMutator mutator)
    {
        if (id == Eukrasia.CanonicalId)
        {
            mutator.TryWriteCustomGaugeField(EukrasiaSlot, 1);
            return;
        }

        if (IsEukrasianAction(id))
        {
            mutator.TryWriteCustomGaugeField(EukrasiaSlot, 0);
            mutator.RemovePlayerStatus(EukrasiaStatus);
            if (id == EukrasianDosisIIIId)
                mutator.RemoveTargetStatus(EukrasianDyskrasiaStatus);
        }

        if (IsAddersgallSpender(id))
        {
            var current = Read(world, AddersgallSlot);
            var next = Math.Max(0, current - 1);
            mutator.TryWriteCustomGaugeField(AddersgallSlot, next);
            if (current >= AddersgallCap && next < AddersgallCap)
                mutator.TryWriteCustomGaugeField(AddersgallTimerSlot, (int)AddersgallIntervalMs);
        }
        else if (id == Rhizomata.CanonicalId)
        {
            var current = Read(world, AddersgallSlot);
            var next = Math.Min(AddersgallCap, current + 1);
            mutator.TryWriteCustomGaugeField(AddersgallSlot, next);
            if (next >= AddersgallCap)
                mutator.TryWriteCustomGaugeField(AddersgallTimerSlot, 0);
        }
        else if (id == Toxikon.CanonicalId || id == ToxikonIIId)
        {
            var next = Math.Max(0, Read(world, AdderstingSlot) - 1);
            mutator.TryWriteCustomGaugeField(AdderstingSlot, next);
        }

        if (IsKardiaAttackSpell(id) && world.HasPlayerStatus(SoteriaStatus))
            mutator.RemovePlayerStatus(SoteriaStatus, singleStack: true);

        if (IsZoeHealSpell(id) && world.HasPlayerStatus(ZoeStatus))
            mutator.RemovePlayerStatus(ZoeStatus);
    }

    private static bool IsEukrasia(ISimulatedWorldView world) =>
        Read(world, EukrasiaSlot) != 0 || world.HasPlayerStatus(EukrasiaStatus);

    private static bool IsBaseEukrasiaTransformable(uint id) =>
        id == Dosis.CanonicalId || id == DosisIIId || id == DosisIIIId
        || id == Dyskrasia.CanonicalId || id == DyskrasiaIIId
        || id == Diagnosis.CanonicalId
        || id == Prognosis.CanonicalId;

    private static bool IsEukrasianAction(uint id) =>
        id == EukrasianDosis.CanonicalId || id == EukrasianDosisIIId || id == EukrasianDosisIIIId
        || id == EukrasianDyskrasia.CanonicalId
        || id == EukrasianDiagnosis.CanonicalId
        || id == EukrasianPrognosis.CanonicalId || id == EukrasianPrognosisIIId;

    private static bool IsAddersgallSpender(uint id) =>
        id == Druochole.CanonicalId || id == Kerachole.CanonicalId
        || id == Ixochole.CanonicalId || id == Taurochole.CanonicalId;

    private static bool IsKardiaAttackSpell(uint id) =>
        id == Dosis.CanonicalId || id == DosisIIId || id == DosisIIIId
        || id == EukrasianDosis.CanonicalId || id == EukrasianDosisIIId || id == EukrasianDosisIIIId
        || id == Dyskrasia.CanonicalId || id == DyskrasiaIIId || id == EukrasianDyskrasia.CanonicalId
        || id == Phlegma.CanonicalId || id == PhlegmaIIId || id == PhlegmaIIIId
        || id == Toxikon.CanonicalId || id == ToxikonIIId
        || id == Pneuma.CanonicalId;

    private static bool IsZoeHealSpell(uint id) =>
        id == Diagnosis.CanonicalId || id == Prognosis.CanonicalId
        || id == EukrasianDiagnosis.CanonicalId
        || id == EukrasianPrognosis.CanonicalId || id == EukrasianPrognosisIIId
        || id == Pneuma.CanonicalId;

    private static int Read(ISimulatedWorldView world, byte slot) =>
        world.TryReadCustomGaugeField(slot, out var value) ? value : 0;
}
