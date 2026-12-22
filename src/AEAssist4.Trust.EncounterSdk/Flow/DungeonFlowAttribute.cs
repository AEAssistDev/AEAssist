namespace AEAssist4.Trust.EncounterSdk.Flow;

/// <summary>
/// 标注强类型流式 C# NPC 副本流程模块元数据（用于剧本包扫描与按 TerritoryId / DutyKey 检索）。
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class DungeonFlowAttribute : Attribute
{
    /// <summary>构造副本流程特性。</summary>
    public DungeonFlowAttribute(uint territoryId, string dutyKey)
    {
        TerritoryId = territoryId;
        DutyKey = dutyKey ?? string.Empty;
    }

    /// <summary>副本区域 TerritoryId。</summary>
    public uint TerritoryId { get; }

    /// <summary>任务搜索器 ContentFinderCondition RowId。</summary>
    public uint ContentFinderConditionId { get; init; }

    /// <summary>副本稳定 ASCII 标识键（如 "sastasha" / "d011_sastasha"）。</summary>
    public string DutyKey { get; }

    /// <summary>最低进入等级。</summary>
    public byte MinLevel { get; init; }

    /// <summary>最高等级（或同步上限）。</summary>
    public byte MaxLevel { get; init; } = 100;

    /// <summary>是否支持亲信战友（Trust）模式。</summary>
    public bool SupportsTrust { get; init; } = true;

    /// <summary>是否支持剧情辅助器（Duty Support）模式。</summary>
    public bool SupportsDutySupport { get; init; } = true;

    /// <summary>是否支持常规随机/匹配（Duty Finder）模式。</summary>
    public bool SupportsDutyFinder { get; init; }
}
