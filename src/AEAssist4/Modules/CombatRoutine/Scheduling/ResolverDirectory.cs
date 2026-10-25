using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// Resolver 注册目录：lane 升序（Always→Gcd→Ogcd）、同 lane 内严格保持声明顺序（声明序即优先级）。
// 同一 rotation 只构建一次；publication 换 generation 时 Reset，避免调度器持有旧包回调。
internal sealed class ResolverDirectory
{
    private IRotationCallbackHost? _owner;
    private ResolverRegistration[] _resolvers = [];

    // 当前目录归属的 rotation（publication 会话校验用）。
    public IRotationCallbackHost? Owner => _owner;

    public ResolverRegistration[] Ensure(IRotationCallbackHost rotation)
    {
        if (ReferenceEquals(_owner, rotation))
            return _resolvers;

        var registrations = rotation.ResolverRegistrations;
        var candidate = new ResolverRegistration[registrations.Count];
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < registrations.Count; index++)
        {
            var registration = registrations[index];
            if (!keys.Add(registration.Key))
                throw new InvalidOperationException("Duplicate resolver key.");

            candidate[index] = registration;
        }

        // 插入排序：稳定，同 lane 内保持声明序。
        for (var current = 1; current < candidate.Length; current++)
        {
            var registration = candidate[current];
            var insertAt = current;
            while (insertAt > 0 && candidate[insertAt - 1].Lane > registration.Lane)
            {
                candidate[insertAt] = candidate[insertAt - 1];
                insertAt--;
            }

            candidate[insertAt] = registration;
        }
        _owner = rotation;
        return _resolvers = candidate;
    }

    public void Reset()
    {
        _owner = null;
        _resolvers = [];
    }
}
