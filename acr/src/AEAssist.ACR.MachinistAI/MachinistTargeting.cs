using System.Numerics;
using AEAssist4.CombatRoutine.JobFacts;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.MachinistAI;

// 用同一份 GCD 策略只读预估各候选目标的群攻收益；评估期间不推进执行记忆。
internal sealed class MachinistTargeting(MachinistPolicy policy)
{
    private readonly PreviewFrame _preview = new();

    public AoeTargetingDecision Select(ICombatFrame frame, ICallbackContext context, AoeTargetingContext targets)
    {
        if (!context.ReadBool(MachinistSettings.Aoe) || frame.Player.JobId != JobId.Machinist)
            return default;
        var best = default(AoeTargetingDecision);
        var bestPriority = double.NegativeInfinity;
        try
        {
            _preview.Prepare(frame, targets.Enemies);
            foreach (ref readonly var candidate in targets.Candidates.Span)
            {
                _preview.SetTarget(candidate.Entity);
                var intent = policy.Gcd(_preview, context);
                if (intent.Outcome != ResolverOutcome.Execute
                    || FrameQuery.Action(frame, intent.Intent.ActionKey)?.ResolvedId is not { } action)
                    continue;
                var decision = Score(frame, targets, candidate, action, intent.Intent.ActionKey);
                if (!AoeTargetingQuery.IsBetter(decision, candidate, best, bestPriority, targets.CurrentTargetObjectId))
                    continue;
                best = decision;
                bestPriority = candidate.PriorityScore;
            }
            return best;
        }
        finally
        {
            _preview.Clear();
        }
    }

    private static AoeTargetingDecision Score(ICombatFrame frame, in AoeTargetingContext targets,
        in AoeTargetCandidate candidate, uint action, ActionCatalogKey key)
    {
        if (frame.Player.PositionYalms is not { } origin || candidate.Entity.PositionYalms is not { } position)
            return default;
        var direction = position - origin;
        var facing = direction.X != 0 || direction.Z != 0 ? MathF.Atan2(direction.X, direction.Z) : frame.Player.FacingRadians ?? float.NaN;
        var cone = new AoeCone(origin, facing, MachinistJobFacts.AoeRangeYalms, MachinistJobFacts.AoeHalfAngleRadians);
        switch (action)
        {
            case MachinistJobFacts.SpreadShot:
                return AoeTargetingQuery.Score(frame, targets, candidate, key, cone, new(MachinistJobFacts.SpreadPotency, MachinistJobFacts.SpreadPotency));
            case MachinistJobFacts.Scattergun:
                return AoeTargetingQuery.Score(frame, targets, candidate, key, cone, new(MachinistJobFacts.ScattergunPotency, MachinistJobFacts.ScattergunPotency));
            case MachinistJobFacts.AutoCrossbow:
                var level = frame.Encounter.IsLevelSynced == true ? frame.Encounter.SyncedLevel : frame.Player.Level;
                var potency = level >= MachinistJobFacts.EnhancedDrillLevel
                    ? MachinistJobFacts.AutoCrossbowPotency : MachinistJobFacts.BasicAutoCrossbowPotency;
                return AoeTargetingQuery.Score(frame, targets, candidate, key, cone, new(potency, potency));
            case MachinistJobFacts.Bioblaster:
                return AoeTargetingQuery.Score(frame, targets, candidate, key, cone,
                    new(MachinistJobFacts.BioblasterPotency, MachinistJobFacts.BioblasterPotency,
                        MachinistJobFacts.BioblasterStatus, MachinistJobFacts.BioblasterDurationMs, 3_000, MachinistJobFacts.BioblasterDotPotency));
            case MachinistJobFacts.ChainSaw:
                return AoeTargetingQuery.Score(frame, targets, candidate, key,
                    new AoeRect(origin, facing, MachinistJobFacts.WeaponRangeYalms, MachinistJobFacts.ChainSawHalfWidthYalms),
                    new(MachinistJobFacts.ToolPotency, MachinistJobFacts.ToolPotency * MachinistJobFacts.ToolSplashMultiplier));
            case MachinistJobFacts.Excavator:
            case MachinistJobFacts.FullMetalField:
                var primary = action == MachinistJobFacts.FullMetalField ? MachinistJobFacts.FullMetalPotency : MachinistJobFacts.ToolPotency;
                return AoeTargetingQuery.Score(frame, targets, candidate, key,
                    new AoeCircle(position, MachinistJobFacts.AbilityAoeRadiusYalms),
                    new(primary, primary * MachinistJobFacts.ToolSplashMultiplier));
            default:
                return default;
        }
    }

    // 每个候选只替换当前目标与可攻击敌人视图；回调结束时清空借用引用。
    private sealed class PreviewFrame : ICombatFrame
    {
        private ICombatFrame? _source;
        private EntitySnapshot _target;
        private readonly ActionStateSnapshot[] _actions = new ActionStateSnapshot[256];
        public ReadOnlyMemory<EntitySnapshot> Entities { get; private set; }
        public ReadOnlyMemory<ActionStateSnapshot> ActionStates { get; private set; }
        public void Prepare(ICombatFrame source, ReadOnlyMemory<EntitySnapshot> enemies)
        {
            _source = source;
            Entities = enemies;
            var states = source.ActionStates.Span;
            if (states.Length > _actions.Length)
                throw new InvalidOperationException("Action preview capacity exceeded.");
            var untilGcd = Math.Max(0, source.ExecutionWindow.GcdRemainingMs ?? 0);
            for (var i = 0; i < states.Length; i++)
            {
                var state = states[i];
                // 只推算下一格 GCD 时的复唱；实际提交仍由宿主按实时动作状态复核。
                if (state is { IsUnlocked: true, IsResourceSufficient: not false, CooldownRemainingMs: >= 0 and { } cooldown }
                    && cooldown <= untilGcd)
                    for (var entryIndex = 0; entryIndex < MachinistActions.Catalog.Entries.Count; entryIndex++)
                    {
                        var entry = MachinistActions.Catalog.Entries[entryIndex];
                        if (entry.Kind == ActionKind.Gcd && entry.Key == state.ActionKey)
                        {
                            state = state with { IsUsable = true, IsOffCooldown = true, CooldownRemainingMs = 0 };
                            break;
                        }
                    }
                _actions[i] = state;
            }
            ActionStates = _actions.AsMemory(0, states.Length);
        }
        public void SetTarget(EntitySnapshot target) => _target = target;
        public void Clear() { _source = null; _target = default; Entities = default; ActionStates = default; }
        public PlayerSnapshot Player => _source!.Player with { CurrentTargetObjectId = _target.ObjectId };
        public CurrentTargetSnapshot CurrentTarget => new(_target.ObjectId);
        public ExecutionWindow ExecutionWindow => _source!.ExecutionWindow with { CanSubmitGcd = true, PrePullOpenMs = null, GcdRemainingMs = 0 };
        public CombatFrameHeader Header => _source!.Header;
        public ReadOnlyMemory<PartyMemberSnapshot> Party => _source!.Party;
        public ReadOnlyMemory<StatusSnapshot> Statuses => _source!.Statuses;
        public JobGaugePayload? JobGauge => _source!.JobGauge;
        public EncounterSnapshot Encounter => _source!.Encounter;
        public CombatEventBatch Events => _source!.Events;
        public ExecutionHistory ExecutionHistory => _source!.ExecutionHistory;
        public PriorityRequestHistory PriorityRequestHistory => _source!.PriorityRequestHistory;
        public TargetMemorySnapshot TargetMemory => _source!.TargetMemory;
        public ActionStateIndex ActionIndex => _source!.ActionIndex;
        public StatusIndex StatusIndex => _source!.StatusIndex;
        public EnemyListSnapshot EnemyList => _source!.EnemyList;
        public ReadOnlyMemory<BlockedTarget> BlockedTargets => _source!.BlockedTargets;
    }
}
