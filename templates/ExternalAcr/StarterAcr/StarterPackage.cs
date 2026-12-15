using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

[assembly: CombatRoutinePackage("StarterAcr", ContractVersion = CombatRoutineContractVersion.Current)]

namespace StarterAcr;

/// <summary>外部自研 ACR 最小示例包（吟游诗人 1–100 级）：演示动作目录、Standard UI、标准命令与 GCD 决策。</summary>
public sealed class StarterPackage : IRoutinePackage
{
    private const string RotationIdValue = "starter.bard";
    private const string BurstEnabledKey = "starter.burst.enabled";
    private const string BurstToggleMutationKey = "starter.burst.toggle";
    private const string TroubadourHotkeyKey = "starter.troubadour";
    private const float WeaponRangeYalms = 25f;

    private static readonly ActionCatalogEntry HeavyShot = new(
        new("heavy-shot"),
        ActionKind.Gcd,
        CanonicalId: 97,
        ActionTargetCompatibility.Hostile,
        RequiresReplacementResolution: true);

    private static readonly ActionCatalogEntry BurstShot = new(
        new("burst-shot"),
        ActionKind.Gcd,
        CanonicalId: 16495,
        ActionTargetCompatibility.Hostile,
        RequiresReplacementResolution: false);

    private static readonly ActionCatalogEntry Troubadour = new(
        new("troubadour"),
        ActionKind.Ogcd,
        CanonicalId: 7405,
        ActionTargetCompatibility.Self,
        RequiresReplacementResolution: false);

    private static readonly ActionCatalogEntry Sprint = new(
        new("sprint"),
        ActionKind.Ogcd,
        CanonicalId: 3,
        ActionTargetCompatibility.Self,
        RequiresReplacementResolution: false);

    private static readonly ActionCatalog Catalog = new([HeavyShot, BurstShot, Troubadour, Sprint]);

    private static readonly RotationUi UiSchema = new(
        Controls:
        [
            new UiControl(
                BurstEnabledKey,
                "starter.burst.enabled",
                UiControlKind.Toggle,
                SettingValue.FromBool(true))
            {
                SectionKey = "starter.title",
                DescriptionKey = "starter.burst.enabled_hint",
            },
        ],
        Settings: [],
        Hotkeys:
        [
            new RotationHotkey(
                TroubadourHotkeyKey,
                "starter.troubadour",
                new HotkeyChord(VirtualKeys.VK_T, Control: true),
                new Binding(BindingKind.Command, "mit.party"))
            {
                IconActionId = Troubadour.CanonicalId,
            },
        ],
        Mutations:
        [
            new NamedSettingMutation(
                BurstToggleMutationKey,
                BurstEnabledKey,
                SettingValue.FromBool(false)),
        ]);

    /// <summary>返回包唯一标识（必须与程序集特性 <see cref="CombatRoutinePackageAttribute"/> 一致）。</summary>
    public PackageId PackageId => new("StarterAcr");

    /// <summary>声明本包提供的循环定义列表。</summary>
    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(new(RotationIdValue), "Starter Bard", "External", [JobId.Bard], MinLevel: 1, MaxLevel: 100),
    ];

    /// <summary>按循环标识装配动作目录、作者 UI、标准控制命令与决策队列。</summary>
    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId.Value != RotationIdValue)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        return Rotation.Create()
            .ActionCatalog(Catalog)
            .Ui(UiSchema)
            .Command("mit.party", static (frame, _) => ExecuteSelfOgcd(frame, Troubadour))
            .Command("util.sprint", static (frame, _) => ExecuteSelfOgcd(frame, Sprint))
            .Resolver(ResolverLane.Gcd, "starter-gcd", ResolveGcd);
    }

    private static ResolverResult ResolveGcd(ICombatFrame frame, IResolverContext context)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Bard, 1, 100, out _))
            return ResolverResult.NoDecision;

        // 读取声明的布尔设置（验证不可变设置快照读取路径，避免未声明键导致 SettingFault）。
        _ = context.ReadBool(BurstEnabledKey);

        if (!TargetQuery.TryAttackTarget(frame, out var target, out var nativeTargetObjectId, WeaponRangeYalms))
            return ResolverResult.NoDecision;

        var actionTarget = ActionTarget.ForObjectId(nativeTargetObjectId ?? target.ObjectId);
        if (ActionReadyQuery.IsReady(frame, BurstShot)
            && ActionReadyQuery.AcceptsNativeTarget(FrameQuery.Action(frame, BurstShot.Key), nativeTargetObjectId))
        {
            return IntentBuild.Gcd(BurstShot.Key, actionTarget);
        }

        if (ActionReadyQuery.IsReady(frame, HeavyShot)
            && ActionReadyQuery.AcceptsNativeTarget(FrameQuery.Action(frame, HeavyShot.Key), nativeTargetObjectId))
        {
            return IntentBuild.Gcd(HeavyShot.Key, actionTarget);
        }

        return ResolverResult.NoDecision;
    }

    private static NamedCommandResult ExecuteSelfOgcd(ICombatFrame frame, in ActionCatalogEntry entry)
    {
        if (!ActionReadyQuery.IsOffCooldownForCommand(frame, entry))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(entry.Key, target: ActionTarget.Self).Intent);
    }
}
