using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// Resolver 注册目录：装载期按 ResolverLane 预分桶，同桶内严格保持声明顺序（声明序即优先级）。
// 同一 rotation 只构建一次；publication 换 generation 时 Reset，避免调度器持有旧包回调。
internal sealed class ResolverDirectory
{
    private const int LaneCount = 4;

    private IRotationCallbackHost? _owner;
    private ResolverRegistration[][] _buckets = CreateEmptyBuckets();

    // 当前目录归属的 rotation（publication 会话校验用）。
    public IRotationCallbackHost? Owner => _owner;

    public void Ensure(IRotationCallbackHost rotation)
    {
        if (ReferenceEquals(_owner, rotation))
            return;

        var registrations = rotation.ResolverRegistrations;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        Span<int> counts = stackalloc int[LaneCount];
        for (var index = 0; index < registrations.Count; index++)
        {
            var registration = registrations[index];
            if (!keys.Add(registration.Key))
                throw new InvalidOperationException("Duplicate resolver key.");

            var laneIndex = (int)registration.Lane;
            if ((uint)laneIndex < LaneCount)
                counts[laneIndex]++;
        }

        var buckets = new ResolverRegistration[LaneCount][];
        for (var laneIndex = 0; laneIndex < LaneCount; laneIndex++)
            buckets[laneIndex] = counts[laneIndex] == 0 ? [] : new ResolverRegistration[counts[laneIndex]];

        Span<int> offsets = stackalloc int[LaneCount];
        for (var index = 0; index < registrations.Count; index++)
        {
            var registration = registrations[index];
            var laneIndex = (int)registration.Lane;
            if ((uint)laneIndex < LaneCount)
                buckets[laneIndex][offsets[laneIndex]++] = registration;
        }

        _owner = rotation;
        _buckets = buckets;
    }

    public ResolverRegistration[] ForLane(ResolverLane lane)
    {
        var laneIndex = (int)lane;
        return (uint)laneIndex < LaneCount ? _buckets[laneIndex] : [];
    }

    public void Reset()
    {
        _owner = null;
        _buckets = CreateEmptyBuckets();
    }

    private static ResolverRegistration[][] CreateEmptyBuckets() => [[], [], [], []];
}
