namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>DoT 黑名单条目：该 DataId 的单位无法被施加 DoT。</summary>
public sealed class TimelineDotBlacklistEntry
{
    /// <summary>构造一个黑名单条目。</summary>
    /// <param name="dataId">游戏 DataId；必须非零。</param>
    /// <param name="name">可选的人读名字，不参与判断。</param>
    public TimelineDotBlacklistEntry(uint dataId, string? name = null)
    {
        if (dataId == 0)
            throw new ArgumentOutOfRangeException(nameof(dataId), dataId, "DataId must be non-zero.");
        DataId = dataId;
        Name = name;
    }

    /// <summary>游戏 DataId；必须非零。</summary>
    public uint DataId { get; }

    /// <summary>可选的人读名字，不参与判断。</summary>
    public string? Name { get; }
}
