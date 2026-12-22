namespace AEAssist4.Trust.EncounterSdk.Packs;

/// <summary>
/// 副本机制模块的难度与内容分类。
/// </summary>
public enum TrustEncounterCategory : byte
{
    /// <summary>四人迷宫 Boss。</summary>
    DungeonBoss = 0,
    /// <summary>歼殛战（普通/极神）。</summary>
    Trial = 1,
    /// <summary>大型任务普通难度。</summary>
    Raid = 2,
    /// <summary>零式高难副本。</summary>
    Savage = 3,
    /// <summary>绝境战。</summary>
    Ultimate = 4,
    /// <summary>深层迷宫。</summary>
    DeepDungeon = 5,
    /// <summary>特殊探索区域。</summary>
    FieldOperation = 6
}

/// <summary>
/// 标注 Boss 机制模块元数据，供剧本包加载器与离线索引器发现并注册。
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class EncounterModuleAttribute : Attribute
{
    /// <summary>构造 Boss 机制模块特性。</summary>
    public EncounterModuleAttribute(string moduleKey, uint territoryId, uint primaryDataId)
    {
        ModuleKey = moduleKey ?? string.Empty;
        TerritoryId = territoryId;
        PrimaryDataId = primaryDataId;
    }

    /// <summary>模块唯一 ASCII 键名（如 "d011_chopper" / "ucob"）。</summary>
    public string ModuleKey { get; }

    /// <summary>副本区域 TerritoryId。</summary>
    public uint TerritoryId { get; }

    /// <summary>主 Boss DataId。</summary>
    public uint PrimaryDataId { get; }

    /// <summary>可选副本 EncounterId。</summary>
    public uint EncounterId { get; init; }

    /// <summary>副本分类。</summary>
    public TrustEncounterCategory Category { get; init; } = TrustEncounterCategory.DungeonBoss;

    /// <summary>SDK 协议版本号。</summary>
    public int SchemaVersion { get; init; } = 1;
}
