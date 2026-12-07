using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Pictomancer;

[assembly: CombatRoutinePackage("AEAssist.ACR.PictomancerAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.PictomancerAI;

/// <summary>绘灵法师 PvE 轮转与倒计时起手入口。</summary>
public sealed class PictomancerPackageEntry : IRoutinePackage
{
    public PackageId PackageId => new("AEAssist.ACR.PictomancerAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(new("ai.pct"), "Pictomancer", "AEAssist4", [JobId.Pictomancer],
            MinLevel: PictomancerJobFacts.MinLevel, MaxLevel: PictomancerJobFacts.MaxLevel)
    ];

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId.Value != "ai.pct")
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        return Rotation.Create()
            .ActionCatalog(PictomancerActions.Catalog)
            .Ui(new RotationUi(
                Controls: [new(PictomancerOpener.AutoPull, "ai.pct.countdown_pull", UiControlKind.Toggle,
                    SettingValue.FromBool(true))], // 倒计时预读彩虹点滴
                Settings: [], Hotkeys: []))
            .Plans([PictomancerOpener.Build()])
            .AoeTargeting(PictomancerTargeting.Select)
            .Mitigation(PictomancerMitigation.Select)
            .Resolver(ResolverLane.Pull, "pictomancer-pull", (frame, _) => PictomancerPolicy.PickGcd(frame))
            .Resolver(ResolverLane.Gcd, "pictomancer-gcd", (frame, _) => PictomancerPolicy.Gcd(frame))
            .Resolver(ResolverLane.Ogcd, "pictomancer-ogcd", (frame, _) => PictomancerPolicy.Ogcd(frame));
    }
}
