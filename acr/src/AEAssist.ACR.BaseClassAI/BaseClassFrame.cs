using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;

namespace AEAssist.ACR.BaseClassAI;

/// <summary>把基础职业帧在包内归一为对应特职身份，并补上特职策略所需的默认量谱。</summary>
internal sealed class BaseClassFrame(ICombatFrame inner, JobId job, JobGaugePayload? gauge) : ICombatFrame
{
    private readonly PlayerSnapshot _player = inner.Player with
    {
        JobId = job,
        Level = inner.Player.Level is { } level ? Math.Min(level, (byte)30) : null,
    };

    public CombatFrameHeader Header => inner.Header;
    public PlayerSnapshot Player => _player;
    public CurrentTargetSnapshot CurrentTarget => inner.CurrentTarget;
    public ReadOnlyMemory<PartyMemberSnapshot> Party => inner.Party;
    public ReadOnlyMemory<EntitySnapshot> Entities => inner.Entities;
    public ReadOnlyMemory<StatusSnapshot> Statuses => inner.Statuses;
    public JobGaugePayload? JobGauge => gauge ?? inner.JobGauge;
    public ReadOnlyMemory<ActionStateSnapshot> ActionStates => inner.ActionStates;
    public bool? IsActionTargetReachable(ActionCatalogKey action, ulong targetObjectId)
        => inner.IsActionTargetReachable(action, targetObjectId);
    public EncounterSnapshot Encounter => inner.Encounter;
    public ExecutionWindow ExecutionWindow => inner.ExecutionWindow;
    public CombatEventBatch Events => inner.Events;
    public ExecutionHistory ExecutionHistory => inner.ExecutionHistory;
    public PriorityRequestHistory PriorityRequestHistory => inner.PriorityRequestHistory;
    public TargetMemorySnapshot TargetMemory => inner.TargetMemory;
    public ActionStateIndex ActionIndex => inner.ActionIndex;
    public StatusIndex StatusIndex => inner.StatusIndex;
    public EntityIndex EntityIndex => inner.EntityIndex;
    public EnemyListSnapshot EnemyList => inner.EnemyList;
    public ReadOnlyMemory<BlockedTarget> BlockedTargets => inner.BlockedTargets;
    public AoeTargetingDecision AoeTargeting => inner.AoeTargeting;
    public bool AutoMitigationEnabled => inner.AutoMitigationEnabled;
    public bool AutoPotionEnabled => inner.AutoPotionEnabled;
    public bool AutoTrueNorthEnabled => inner.AutoTrueNorthEnabled;
    public bool BurstDisabled => inner.BurstDisabled;
    public bool AoeDisabled => inner.AoeDisabled;
    public bool DungeonSaveBurstDisabled => inner.DungeonSaveBurstDisabled;
    public float? DamageDashMaxRangeYalms => inner.DamageDashMaxRangeYalms;
    public bool IsProactiveAttack => inner.IsProactiveAttack;
    public WorldHints WorldHints => inner.WorldHints;
    public bool HoldCasts => inner.HoldCasts;
    public bool? HasAnyDispellableStatus => inner.HasAnyDispellableStatus;
}

/// <summary>为特职策略构造基础职业缺省量谱；每个特职只构造一次。</summary>
internal static class BaseClassDefaultGauge
{
    public static JobGaugePayload? For(JobId job)
        => JobCatalog.For(job) is { } definition
            && definition.Client.TryReadGauge(DefaultGaugeSource.Instance, out var read)
                ? read
                : (JobGaugePayload?)null;

    private sealed class DefaultGaugeSource : IJobGaugeSource
    {
        public static readonly DefaultGaugeSource Instance = new();

        public PaladinGauge Paladin => default;
        public WarriorGauge Warrior => default;
        public DarkKnightGauge DarkKnight => default;
        public GunbreakerGauge Gunbreaker => default;
        public MonkGauge Monk => default;
        public DragoonGauge Dragoon => default;
        public NinjaGauge Ninja => default;
        public SamuraiGauge Samurai => default;
        public ReaperGauge Reaper => default;
        public ViperGauge Viper => default;
        public BardGauge Bard => default;
        public MachinistGauge Machinist => default;
        public DancerGauge Dancer => default;
        public BlackMageGauge BlackMage => default;
        public SummonerGauge Summoner => default;
        public RedMageGauge RedMage => default;
        public PictomancerGauge Pictomancer => default;
        public WhiteMageGauge WhiteMage => default;
        public ScholarGauge Scholar => default;
        public AstrologianGauge Astrologian => default;
        public SageGauge Sage => default;
        public BeastmasterGauge Beastmaster => default;
    }
}
