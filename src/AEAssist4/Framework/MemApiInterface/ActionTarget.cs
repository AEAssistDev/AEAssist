using System.Numerics;

namespace AEAssist4.Framework.MemApi;

// 动作目标解析后的种类。
public enum ResolvedActionTargetKind : byte
{
    /// <summary>以对象 id 表示的目标。</summary>
    ObjectId,
    /// <summary>以地面坐标表示的目标。</summary>
    Location
}

/// <summary>动作目标解析后的结果（ObjectId 或地面坐标；宿主内部，非 ABI）。声明侧目标使用 Contracts.ActionTarget。</summary>
public readonly record struct ResolvedActionTarget
{
    private ResolvedActionTarget(ResolvedActionTargetKind kind, ulong objectId, Vector3 location) { Kind = kind; ObjectId = objectId; Location = location; }
    public ResolvedActionTargetKind Kind { get; }
    public ulong ObjectId { get; }
    public Vector3 Location { get; }
    /// <summary>以对象 id 表示的已解析目标。</summary>
    public static ResolvedActionTarget ForObjectId(ulong objectId) => new(ResolvedActionTargetKind.ObjectId, objectId, default);
    /// <summary>
    /// 锁定时记录的实体 <c>DataId</c>：游戏会回收 <c>ObjectId</c>，提交前校验 DataId 可识别槽位已易主并拒绝（绝不重新解析）。
    /// 地面坐标或未提供时为 null。
    /// </summary>
    public uint? FrozenDataId { get; init; }
    /// <summary>以地面坐标表示的已解析目标。</summary>
    public static ResolvedActionTarget ForLocation(Vector3 location) => new(ResolvedActionTargetKind.Location, 0, location);
}
