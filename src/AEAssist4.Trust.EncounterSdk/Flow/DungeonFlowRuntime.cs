using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust.EncounterSdk.Flow;

/// <summary>
/// 副本流程级黑板（跨小怪波次、机关解谜与 Boss 节点持久化，零堆分配）。
/// </summary>
public sealed class DungeonFlowBlackboard
{
    /// <summary>每类键值槽位定长容量。</summary>
    public const int MaxSlots = 32;

    private readonly ulong[] _intKeys = new ulong[MaxSlots];
    private readonly long[] _intValues = new long[MaxSlots];
    private int _intCount;

    private readonly ulong[] _vecKeys = new ulong[MaxSlots];
    private readonly Vector3[] _vecValues = new Vector3[MaxSlots];
    private int _vecCount;

    private readonly ulong[] _flagKeys = new ulong[MaxSlots];
    private readonly bool[] _flagValues = new bool[MaxSlots];
    private int _flagCount;

    /// <summary>清空全部副本流程状态（零堆分配）。</summary>
    public void Reset()
    {
        Array.Clear(_intKeys, 0, _intCount);
        Array.Clear(_intValues, 0, _intCount);
        _intCount = 0;

        Array.Clear(_vecKeys, 0, _vecCount);
        Array.Clear(_vecValues, 0, _vecCount);
        _vecCount = 0;

        Array.Clear(_flagKeys, 0, _flagCount);
        Array.Clear(_flagValues, 0, _flagCount);
        _flagCount = 0;
    }

    /// <summary>按哈希键写入 64 位整数（例如动态交互目标 DataId 或 EntityId）。</summary>
    public bool SetInt64(ulong keyHash, long value) =>
        Upsert(_intKeys, _intValues, ref _intCount, keyHash, value);

    /// <summary>按字符串键写入 64 位整数。</summary>
    public bool SetInt64(string key, long value) => SetInt64(SdkMath.Fnv1a64(key), value);

    /// <summary>按哈希键尝试读取 64 位整数。</summary>
    public bool TryGetInt64(ulong keyHash, out long value) =>
        TryGet(_intKeys, _intValues, _intCount, keyHash, out value);

    /// <summary>按字符串键读取 64 位整数。</summary>
    public long GetInt64(string key, long defaultValue = 0L) =>
        TryGetInt64(SdkMath.Fnv1a64(key), out var v) ? v : defaultValue;

    /// <summary>按哈希键写入三维坐标。</summary>
    public bool SetVector3(ulong keyHash, Vector3 value) =>
        Upsert(_vecKeys, _vecValues, ref _vecCount, keyHash, value);

    /// <summary>按字符串键写入三维坐标。</summary>
    public bool SetVector3(string key, Vector3 value) => SetVector3(SdkMath.Fnv1a64(key), value);

    /// <summary>按哈希键尝试读取三维坐标。</summary>
    public bool TryGetVector3(ulong keyHash, out Vector3 value) =>
        TryGet(_vecKeys, _vecValues, _vecCount, keyHash, out value);

    /// <summary>按字符串键读取三维坐标。</summary>
    public Vector3 GetVector3(string key, Vector3 defaultValue = default) =>
        TryGetVector3(SdkMath.Fnv1a64(key), out var v) ? v : defaultValue;

    /// <summary>按哈希键写入布尔标志。</summary>
    public bool SetFlag(ulong keyHash, bool value) =>
        Upsert(_flagKeys, _flagValues, ref _flagCount, keyHash, value);

    /// <summary>按字符串键写入布尔标志。</summary>
    public bool SetFlag(string key, bool value) => SetFlag(SdkMath.Fnv1a64(key), value);

    /// <summary>按哈希键读取布尔标志。</summary>
    public bool GetFlag(ulong keyHash) =>
        TryGet(_flagKeys, _flagValues, _flagCount, keyHash, out var v) && v;

    /// <summary>按字符串键读取布尔标志。</summary>
    public bool GetFlag(string key) => GetFlag(SdkMath.Fnv1a64(key));

    private static bool Upsert<T>(ulong[] keys, T[] values, ref int count, ulong keyHash, T value)
    {
        if (keyHash == 0UL)
            return false;

        for (var i = 0; i < count; i++)
        {
            if (keys[i] == keyHash)
            {
                values[i] = value;
                return true;
            }
        }

        if (count >= keys.Length)
            return false;

        keys[count] = keyHash;
        values[count] = value;
        count++;
        return true;
    }

    private static bool TryGet<T>(ulong[] keys, T[] values, int count, ulong keyHash, out T value)
    {
        if (keyHash != 0UL)
        {
            for (var i = 0; i < count; i++)
            {
                if (keys[i] == keyHash)
                {
                    value = values[i];
                    return true;
                }
            }
        }
        value = default!;
        return false;
    }
}

/// <summary>
/// 副本流程单帧只读世界视图（<c>readonly ref struct</c>，零堆分配）。
/// </summary>
public readonly ref struct DungeonFlowWorldView
{
    /// <summary>当前时间（秒）。</summary>
    public float NowSec { get; init; }

    /// <summary>当前区域 TerritoryId。</summary>
    public uint TerritoryId { get; init; }

    /// <summary>当前所处流程节点 ID。</summary>
    public string CurrentNodeId { get; init; }

    /// <summary>本地玩家快照。</summary>
    public EncounterActor Player { get; init; }

    /// <summary>本地玩家映射后的 NPC 流程职能类别。</summary>
    public NpcRoleCategory PlayerRole { get; init; }

    /// <summary>当前小队成员切片（含亲信 NPC）。</summary>
    public ReadOnlySpan<EncounterActor> Party { get; init; }

    /// <summary>附近场内实体切片（小怪、可交互机关、捷径等）。</summary>
    public ReadOnlySpan<EncounterActor> NearbyActors { get; init; }

    /// <summary>是否处于战斗状态。</summary>
    public bool InCombat { get; init; }

    /// <summary>副本是否已完成。</summary>
    public bool IsDutyComplete { get; init; }

    /// <summary>是否正在播放过场动画或区域切换。</summary>
    public bool IsCutsceneOrTransition { get; init; }

    /// <summary>按 DataId 查找距离玩家最近的场内实体。</summary>
    public bool TryFindNearestActorByDataId(uint dataId, out EncounterActor found)
    {
        var bestDistSq = float.MaxValue;
        var hasFound = false;
        found = default;

        for (var i = 0; i < NearbyActors.Length; i++)
        {
            var actor = NearbyActors[i];
            if (actor.DataId != dataId)
                continue;

            var dSq = Vector3.DistanceSquared(Player.PositionYalms, actor.PositionYalms);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                found = actor;
                hasFound = true;
            }
        }
        return hasFound;
    }

    /// <summary>查找队内亲信 NPC 坦克。</summary>
    public bool TryGetNpcTank(out EncounterActor tank)
    {
        for (var i = 0; i < Party.Length; i++)
        {
            var m = Party[i];
            if (m.IsNpcBuddy && m.Role == JobRole.Tank && !m.IsDead)
            {
                tank = m;
                return true;
            }
        }
        tank = default;
        return false;
    }

    /// <summary>查找队内亲信 NPC 治疗。</summary>
    public bool TryGetNpcHealer(out EncounterActor healer)
    {
        for (var i = 0; i < Party.Length; i++)
        {
            var m = Party[i];
            if (m.IsNpcBuddy && m.Role == JobRole.Healer && !m.IsDead)
            {
                healer = m;
                return true;
            }
        }
        healer = default;
        return false;
    }
}

/// <summary>
/// 副本流程脚本向宿主导航与交互引擎发出的指令类型。
/// </summary>
public enum DungeonFlowCommandKind : byte
{
    /// <summary>经 Navex 导航移动至指定三维坐标。</summary>
    MoveTo = 0,
    /// <summary>按 EntityId 交互指定场内对象。</summary>
    InteractEntity = 1,
    /// <summary>按 DataId 查找并交互最近对象。</summary>
    InteractDataId = 2,
    /// <summary>激活指定 Boss 机制模块。</summary>
    ActivateBossModule = 3,
    /// <summary>原地等待亲信小队集结。</summary>
    WaitForParty = 4,
    /// <summary>施放返回技能（Return）。</summary>
    UseReturn = 5,
    /// <summary>确认 Yes/No 对话弹窗。</summary>
    SelectYesNo = 6,
    /// <summary>请求开启非阻塞疾跑。</summary>
    RequestSprint = 7,
    /// <summary>跳转到指定流程节点 ID。</summary>
    JumpToNode = 8
}

/// <summary>
/// 副本流程指令值类型载荷（零堆分配）。
/// </summary>
public readonly struct DungeonFlowCommand
{
    /// <summary>指令类型。</summary>
    public DungeonFlowCommandKind Kind { get; init; }

    /// <summary>目标三维坐标。</summary>
    public Vector3 TargetPos { get; init; }

    /// <summary>到达容差或持续秒数参数。</summary>
    public float ParamFloat { get; init; }

    /// <summary>目标实体 EntityId。</summary>
    public ulong TargetEntityId { get; init; }

    /// <summary>目标物件 DataId。</summary>
    public uint TargetDataId { get; init; }

    /// <summary>布尔标志（如 RequiresYesNo 或 AcceptYes）。</summary>
    public bool Flag { get; init; }

    /// <summary>目标节点 ID 或 Boss 模块键（ASCII）。</summary>
    public string TargetKey { get; init; }
}

/// <summary>
/// 副本流程指令接收槽接口（由宿主 Flow 引擎实现，严禁暴露 SetPos/瞬移原语）。
/// </summary>
public interface IDungeonFlowCommandSink
{
    /// <summary>提交通用副本流程指令。</summary>
    void SubmitCommand(in DungeonFlowCommand command);

    /// <summary>请求经 Navex 导航移动至目标坐标。</summary>
    void MoveTo(Vector3 targetPos, float toleranceYalms = 1.5f);

    /// <summary>按 DataId 交互附近场景物件。</summary>
    void InteractByDataId(uint dataId, bool requiresYesNo = false);

    /// <summary>按 EntityId 交互指定场景物件。</summary>
    void InteractByEntityId(ulong entityId, bool requiresYesNo = false);

    /// <summary>请求跳转至指定节点。</summary>
    void JumpToNode(string nodeId);

    /// <summary>请求非阻塞疾跑。</summary>
    void RequestSprint(float durationSec = 5f);

    /// <summary>自动确认或取消 Yes/No 弹窗。</summary>
    void SelectYesNo(bool accept = true);
}

/// <summary>
/// 强类型流式 C# NPC 副本流程模块抽象基类（编译进 TrustPacks 与同副本 Boss 机制模块共享强类型引用）。
/// </summary>
public abstract class DungeonFlowModule
{
    private DungeonFlowGraph? _cachedGraph;

    /// <summary>配置本副本的流式推进节点图与职能行为矩阵。</summary>
    public abstract void Configure(IDungeonFlowBuilder flow);

    /// <summary>每帧流程钩子（用于读取线索、动态改写黑板或发出条件指令，须保持 0 B 堆分配）。</summary>
    public virtual void OnFrame(
        in DungeonFlowWorldView world,
        DungeonFlowBlackboard blackboard,
        IDungeonFlowCommandSink commands)
    {
    }

    /// <summary>副本重置或退本时清理自定义状态。</summary>
    public virtual void OnReset() { }

    /// <summary>构建并缓存本副本不可变流程图。</summary>
    public DungeonFlowGraph GetGraph()
    {
        if (_cachedGraph is not null)
            return _cachedGraph;

        var builder = new DungeonFlowBuilder();
        Configure(builder);
        _cachedGraph = builder.Build();
        return _cachedGraph;
    }
}
