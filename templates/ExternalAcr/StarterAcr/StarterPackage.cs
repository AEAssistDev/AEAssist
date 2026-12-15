using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Bard;

[assembly: CombatRoutinePackage("StarterAcr", ContractVersion = CombatRoutineContractVersion.Current)]

namespace StarterAcr;

/// <summary>外部自研 ACR 最小示例包（吟游诗人 1–100 级）：演示职业动作常量、Standard UI 构建器、命令规格、单次动作查询与开怪/主动攻击守卫。</summary>
public sealed class StarterPackage : IRoutinePackage
{
    private const string RotationIdValue = "starter.bard";
    private const string BurstEnabledKey = "starter.burst.enabled";
    private const string BurstToggleMutationKey = "starter.burst.toggle";
    private const string TroubadourHotkeyKey = "starter.troubadour";
    private const float WeaponRangeYalms = 25f;
    private const long PrePullLeadWindowMs = 500;
    private const uint SprintActionId = 3;

    private static readonly ActionCatalogEntry HeavyShot = new(
        new("heavy-shot"),
        ActionKind.Gcd,
        CanonicalId: BardActionIds.HeavyShot,
        ActionTargetCompatibility.Hostile,
        RequiresReplacementResolution: true);

    private static readonly ActionCatalogEntry BurstShot = new(
        new("burst-shot"),
        ActionKind.Gcd,
        CanonicalId: BardActionIds.BurstShot,
        ActionTargetCompatibility.Hostile,
        RequiresReplacementResolution: false);

    private static readonly ActionCatalogEntry Troubadour = new(
        new("troubadour"),
        ActionKind.Ogcd,
        CanonicalId: BardActionIds.Troubadour,
        ActionTargetCompatibility.Self,
        RequiresReplacementResolution: false);

    private static readonly ActionCatalogEntry Sprint = new(
        new("sprint"),
        ActionKind.Ogcd,
        CanonicalId: SprintActionId,
        ActionTargetCompatibility.Self,
        RequiresReplacementResolution: false);

    private static readonly ActionCatalog Catalog = new([HeavyShot, BurstShot, Troubadour, Sprint]);

    private static readonly RotationUi UiSchema = new AcrStandardUiBuilder()
        .AddToggle(
            BurstEnabledKey,
            "starter.burst.enabled",
            shortLabelKey: null,
            defaultValue: true,
            sectionKey: "starter.title",
            descriptionKey: "starter.burst.enabled_hint")
        .AddHotkey(
            TroubadourHotkeyKey,
            "starter.troubadour",
            new HotkeyChord(VirtualKeys.VK_T, Control: true),
            new Binding(BindingKind.Command, "mit.party"),
            iconActionId: Troubadour.CanonicalId)
        .AddMutation(
            BurstToggleMutationKey,
            BurstEnabledKey,
            SettingValue.FromBool(false))
        .Build();

    private static readonly CommandSpec MitPartySpec = new(
        "Request Troubadour party mitigation within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party\");");

    private static readonly CommandSpec UtilSprintSpec = new(
        "Request Sprint within the next oGCD weave window.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.sprint\");");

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
            .Command("mit.party", static (frame, _) => ExecuteSelfOgcd(frame, Troubadour), MitPartySpec)
            .Command("util.sprint", static (frame, _) => ExecuteSelfOgcd(frame, Sprint), UtilSprintSpec)
            .Resolver(ResolverLane.Pull, "starter-pull", ResolvePull)
            .Resolver(ResolverLane.Gcd, "starter-gcd", ResolveGcd);
    }

    private static ResolverResult ResolvePull(ICombatFrame frame, IResolverContext context)
    {
        _ = context;
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Bard, 1, 100, out _)
            || frame.ExecutionWindow.PrePullOpenMs is not (> 0 and { } countdown)
            || countdown > PrePullLeadWindowMs
            || !frame.ExecutionWindow.CanSubmitGcd)
        {
            return ResolverResult.NoDecision;
        }

        if (!TargetQuery.TryAttackTarget(frame, out var target, out var nativeTargetObjectId, WeaponRangeYalms)
            || target is not ({ IsBoss: true } or { IsDummy: true }))
        {
            return ResolverResult.NoDecision;
        }

        var actionTarget = ActionTarget.ForObjectId(nativeTargetObjectId ?? target.ObjectId);
        if (TryReadyOnTarget(frame, BurstShot, nativeTargetObjectId))
            return IntentBuild.Gcd(BurstShot.Key, actionTarget, prePull: true);

        if (TryReadyOnTarget(frame, HeavyShot, nativeTargetObjectId))
            return IntentBuild.Gcd(HeavyShot.Key, actionTarget, prePull: true);

        return ResolverResult.NoDecision;
    }

    private static ResolverResult ResolveGcd(ICombatFrame frame, IResolverContext context)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Bard, 1, 100, out _))
            return ResolverResult.NoDecision;

        // 倒计时预拉阶段由 Pull 队列接管；脱战且无宿主主动攻击授权或敌方未进战时不主动开怪。
        if (frame.ExecutionWindow.PrePullOpenMs is > 0 || !frame.ExecutionWindow.CanSubmitGcd)
            return ResolverResult.NoDecision;

        if (frame.Encounter.InCombat != true && !frame.IsProactiveAttack && !FrameQuery.IsCurrentTargetInCombat(frame))
            return ResolverResult.NoDecision;

        // 安全读取布尔设置：即使设置未声明或类型为非布尔，也零异常回退到默认值。
        _ = SettingQuery.ReadBoolOrDefault(context, BurstEnabledKey, true);

        if (!TargetQuery.TryAttackTarget(frame, out var target, out var nativeTargetObjectId, WeaponRangeYalms))
            return ResolverResult.NoDecision;

        var actionTarget = ActionTarget.ForObjectId(nativeTargetObjectId ?? target.ObjectId);
        if (TryReadyOnTarget(frame, BurstShot, nativeTargetObjectId))
            return IntentBuild.Gcd(BurstShot.Key, actionTarget);

        if (TryReadyOnTarget(frame, HeavyShot, nativeTargetObjectId))
            return IntentBuild.Gcd(HeavyShot.Key, actionTarget);

        return ResolverResult.NoDecision;
    }

    private static bool TryReadyOnTarget(ICombatFrame frame, in ActionCatalogEntry entry, ulong? nativeTargetObjectId)
    {
        var state = FrameQuery.Action(frame, entry.Key);
        return ActionReadyQuery.TryReadyResolved(state, entry, frame.AoeDisabled, out var resolvedId)
            && (entry.RequiresReplacementResolution || resolvedId == entry.CanonicalId)
            && ActionReadyQuery.AcceptsNativeTarget(state, nativeTargetObjectId);
    }

    private static NamedCommandResult ExecuteSelfOgcd(ICombatFrame frame, in ActionCatalogEntry entry)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Bard, 1, 100, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, entry))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(entry.Key, target: ActionTarget.Self).Intent);
    }
}
