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
    /// 锁定时那一刻的实体 <c>DataId</c>：**ObjectId 会被游戏回收**，光凭它重扫对象表只能建立
    /// "存在一个 id 相同、可选中、没死的对象"，建立不了"它就是当初那个对象"。带上 DataId 之后，
    /// 提交前的 live 校验（`CombatRoutineService.ValidateLive`）才能发现那个槽位已经换成了别的单位
    /// （DataId 对不上即拒绝，**绝不重新解析**）。
    /// <para>null 表示这个目标形态没有 DataId 可比——地面坐标目标，以及本字段加入之前构造的目标。
    /// 那时退回原来的弱判据（只比 ObjectId）：那个方向只会漏判，不会误拒。</para>
    /// <para>具名 <c>init</c> 属性、不进主构造器：宿主内部值，但形态与 Contracts 第 18 条一致，
    /// 免得以后有人为了"再加一个字段"去动构造函数（`ForObjectId` / `ForLocation` 的签名因此一字未动）。</para>
    /// </summary>
    public uint? FrozenDataId { get; init; }
    /// <summary>以地面坐标表示的已解析目标。</summary>
    public static ResolvedActionTarget ForLocation(Vector3 location) => new(ResolvedActionTargetKind.Location, 0, location);
}
