using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust.EncounterSdk.Flow;

/// <summary>
/// NPC 副本流程职能大类（决定拉怪策略、治疗距离约束与仇恨移交行为）。
/// </summary>
public enum NpcRoleCategory : byte
{
    /// <summary>防护职业（主导开怪与聚怪）。</summary>
    Tank = 0,
    /// <summary>治疗职业（紧跟 NPC 坦克并保持治疗射程）。</summary>
    Healer = 1,
    /// <summary>近战输出（跟随 NPC 坦克贴近集火，引到仇恨主动拉回给 NPC 坦克）。</summary>
    Melee = 2,
    /// <summary>远程物理输出（中远距安全输出，可灵活开启疾跑/交互）。</summary>
    Ranged = 3,
    /// <summary>远程魔法输出（减少不必要移动以保读条 Uptime）。</summary>
    Caster = 4
}

/// <summary>
/// 小怪推进拉怪策略。
/// </summary>
public enum PullPolicy : byte
{
    /// <summary>单波稳健推进。</summary>
    SinglePack = 0,
    /// <summary>一波流拉到空气墙。</summary>
    WallToWall = 1,
    /// <summary>由 NPC 坦克领跑开怪（玩家为治疗或输出时推荐）。</summary>
    NpcTankLead = 2
}

/// <summary>
/// 按职能自适应的 NPC 副本行为参数矩阵（纯值类型，零堆分配）。
/// </summary>
public readonly struct NpcRoleBehaviorProfile
{
    /// <summary>对应职能大类。</summary>
    public NpcRoleCategory Role { get; init; }

    /// <summary>默认小怪拉怪策略。</summary>
    public PullPolicy PreferredPullPolicy { get; init; }

    /// <summary>与 NPC 治疗保持的最大允许距离（雅尔姆）。</summary>
    public float MaxNpcHealerDistanceYalms { get; init; }

    /// <summary>相对 NPC 坦克的前后跟进偏移（正值表示领跑，负值表示落后跟进）。</summary>
    public float FollowOffsetFromNpcTankYalms { get; init; }

    /// <summary>OT 引到小怪仇恨时是否主动向 NPC 坦克靠拢交接仇恨。</summary>
    public bool DragAggroToNpcTank { get; init; }

    /// <summary>Boss 战中亲信 NPC 软参考势场默认权重（0..1）。</summary>
    public float FollowNpcOracleWeight { get; init; }

    /// <summary>进入接敌或开怪的触发距离（雅尔姆）。</summary>
    public float EngageDistanceYalms { get; init; }

    /// <summary>开怪前等待 NPC 治疗最低 MP 比例（0..1）。</summary>
    public float WaitForHealerMpRatio { get; init; }

    /// <summary>拉怪波次间隙是否自动触发疾跑。</summary>
    public bool UseSprintBetweenPulls { get; init; }

    /// <summary>将契约 <see cref="JobRole"/> 映射到 <see cref="NpcRoleCategory"/>。</summary>
    public static NpcRoleCategory FromJobRole(JobRole jobRole) => jobRole switch
    {
        JobRole.Tank => NpcRoleCategory.Tank,
        JobRole.Healer => NpcRoleCategory.Healer,
        JobRole.MeleeDps => NpcRoleCategory.Melee,
        JobRole.RangedDps => NpcRoleCategory.Ranged,
        JobRole.MagicDps => NpcRoleCategory.Caster,
        _ => NpcRoleCategory.Melee
    };

    /// <summary>获取指定职能的标准默认参数配置。</summary>
    public static NpcRoleBehaviorProfile ForRole(NpcRoleCategory role) => role switch
    {
        NpcRoleCategory.Tank => new NpcRoleBehaviorProfile
        {
            Role = NpcRoleCategory.Tank,
            PreferredPullPolicy = PullPolicy.WallToWall,
            MaxNpcHealerDistanceYalms = 24f,
            FollowOffsetFromNpcTankYalms = 4.0f,
            DragAggroToNpcTank = false,
            FollowNpcOracleWeight = 0.35f,
            EngageDistanceYalms = 18f,
            WaitForHealerMpRatio = 0.25f,
            UseSprintBetweenPulls = true
        },
        NpcRoleCategory.Healer => new NpcRoleBehaviorProfile
        {
            Role = NpcRoleCategory.Healer,
            PreferredPullPolicy = PullPolicy.NpcTankLead,
            MaxNpcHealerDistanceYalms = 30f,
            FollowOffsetFromNpcTankYalms = -6.0f,
            DragAggroToNpcTank = true,
            FollowNpcOracleWeight = 0.65f,
            EngageDistanceYalms = 22f,
            WaitForHealerMpRatio = 0.20f,
            UseSprintBetweenPulls = true
        },
        NpcRoleCategory.Melee => new NpcRoleBehaviorProfile
        {
            Role = NpcRoleCategory.Melee,
            PreferredPullPolicy = PullPolicy.NpcTankLead,
            MaxNpcHealerDistanceYalms = 25f,
            FollowOffsetFromNpcTankYalms = -2.5f,
            DragAggroToNpcTank = true,
            FollowNpcOracleWeight = 0.55f,
            EngageDistanceYalms = 15f,
            WaitForHealerMpRatio = 0.20f,
            UseSprintBetweenPulls = true
        },
        NpcRoleCategory.Ranged => new NpcRoleBehaviorProfile
        {
            Role = NpcRoleCategory.Ranged,
            PreferredPullPolicy = PullPolicy.NpcTankLead,
            MaxNpcHealerDistanceYalms = 26f,
            FollowOffsetFromNpcTankYalms = -7.0f,
            DragAggroToNpcTank = true,
            FollowNpcOracleWeight = 0.65f,
            EngageDistanceYalms = 24f,
            WaitForHealerMpRatio = 0.20f,
            UseSprintBetweenPulls = true
        },
        NpcRoleCategory.Caster => new NpcRoleBehaviorProfile
        {
            Role = NpcRoleCategory.Caster,
            PreferredPullPolicy = PullPolicy.NpcTankLead,
            MaxNpcHealerDistanceYalms = 25f,
            FollowOffsetFromNpcTankYalms = -8.0f,
            DragAggroToNpcTank = true,
            FollowNpcOracleWeight = 0.65f,
            EngageDistanceYalms = 24f,
            WaitForHealerMpRatio = 0.20f,
            UseSprintBetweenPulls = false
        },
        _ => ForRole(NpcRoleCategory.Melee)
    };

    /// <summary>按契约 <see cref="JobRole"/> 获取默认参数配置。</summary>
    public static NpcRoleBehaviorProfile ForJobRole(JobRole jobRole) =>
        ForRole(FromJobRole(jobRole));
}
