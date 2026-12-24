using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;

namespace AEAssist.ACR.BaseClassAI;

/// <summary>可复用的基础职业帧适配器：把帧身份归一为对应特职并截断等级上限至 30，优先透传匹配的真实量谱。</summary>
internal sealed class BaseClassFrame(JobId job, JobGaugeKind? expectedGaugeKind, JobGaugePayload? fallbackGauge) : ICombatFrame
{
    private ICombatFrame? _inner;
    private PlayerSnapshot _player;

    /// <summary>切换为新的底层帧并返回旧帧快照，供调用方在 <c>finally</c> 中安全恢复以支持重入且零堆分配。</summary>
    public (ICombatFrame? Frame, PlayerSnapshot Player) Swap(ICombatFrame inner)
    {
        var previous = (_inner, _player);
        _inner = inner;
        _player = inner.Player with
        {
            JobId = job,
            Level = inner.Player.Level is { } level ? Math.Min(level, (byte)30) : null,
        };
        return previous;
    }

    /// <summary>恢复先前的底层帧快照；最外层退出时清空引用以避免持有已过期帧。</summary>
    public void Restore((ICombatFrame? Frame, PlayerSnapshot Player) previous)
    {
        _inner = previous.Frame;
        _player = previous.Player;
    }

    private ICombatFrame Inner => _inner!;

    public CombatFrameHeader Header => Inner.Header;
    public PlayerSnapshot Player => _player;
    public CurrentTargetSnapshot CurrentTarget => Inner.CurrentTarget;
    public ReadOnlyMemory<PartyMemberSnapshot> Party => Inner.Party;
    public ReadOnlyMemory<EntitySnapshot> Entities => Inner.Entities;
    public ReadOnlyMemory<StatusSnapshot> Statuses => Inner.Statuses;
    public JobGaugePayload? JobGauge =>
        expectedGaugeKind is { } kind && Inner.JobGauge is { } actual && actual.Kind == kind
            ? actual
            : fallbackGauge;
    public ReadOnlyMemory<ActionStateSnapshot> ActionStates => Inner.ActionStates;
    public bool? IsActionTargetReachable(ActionCatalogKey action, ulong targetObjectId)
        => Inner.IsActionTargetReachable(action, targetObjectId);
    public EncounterSnapshot Encounter => Inner.Encounter;
    public ExecutionWindow ExecutionWindow => Inner.ExecutionWindow;
    public CombatEventBatch Events => Inner.Events;
    public ExecutionHistory ExecutionHistory => Inner.ExecutionHistory;
    public PriorityRequestHistory PriorityRequestHistory => Inner.PriorityRequestHistory;
    public TargetMemorySnapshot TargetMemory => Inner.TargetMemory;
    public ActionStateIndex ActionIndex => Inner.ActionIndex;
    public StatusIndex StatusIndex => Inner.StatusIndex;
    public EntityIndex EntityIndex => Inner.EntityIndex;
    public EnemyListSnapshot EnemyList => Inner.EnemyList;
    public ReadOnlyMemory<BlockedTarget> BlockedTargets => Inner.BlockedTargets;
    public AoeTargetingDecision AoeTargeting => Inner.AoeTargeting;
    public bool AutoMitigationEnabled => Inner.AutoMitigationEnabled;
    public bool AutoPotionEnabled => Inner.AutoPotionEnabled;
    public bool AutoTrueNorthEnabled => Inner.AutoTrueNorthEnabled;
    public bool BurstDisabled => Inner.BurstDisabled;
    public bool AoeDisabled => Inner.AoeDisabled;
    public bool DungeonSaveBurstDisabled => Inner.DungeonSaveBurstDisabled;
    public float? DamageDashMaxRangeYalms => Inner.DamageDashMaxRangeYalms;
    public bool IsProactiveAttack => Inner.IsProactiveAttack;
    public WorldHints WorldHints => Inner.WorldHints;
    public bool HoldCasts => Inner.HoldCasts;
    public bool? HasAnyDispellableStatus => Inner.HasAnyDispellableStatus;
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
        // 无真实量谱兜底时默认视为宝石兽已在场，避免秘术师在无量谱环境下反复召唤宝石兽。
        public SummonerGauge Summoner => new() { HasPet = true };
        public RedMageGauge RedMage => default;
        public PictomancerGauge Pictomancer => default;
        public WhiteMageGauge WhiteMage => default;
        public ScholarGauge Scholar => default;
        public AstrologianGauge Astrologian => default;
        public SageGauge Sage => default;
        public BeastmasterGauge Beastmaster => default;
    }
}
