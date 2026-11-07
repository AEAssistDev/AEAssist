namespace AEAssist4.CombatRoutine;

using AEAssist4.CombatRoutine.Contracts;

// 被游戏明确拒绝过的目标（视线阻挡）的短暂记忆：每帧上帧，让目标选择跳过它们，而不是每帧重选同一个打不出去的目标。
public sealed class TargetRejectionMemory
{
    // 条目容量（同时决定帧上 BlockedTargets 的容量）。
    public const int Capacity = 16;

    // 拦截时长：一个 GCD 量级。位置一变动答案就变，长 TTL 会把可打的目标误锁。
    public const long TtlMs = 400;

    private readonly ulong[] _objectIds = new ulong[Capacity];
    private readonly long[] _expiresAtMs = new long[Capacity];
    private long _writes;

    /// <summary>记一次视线拒绝。同一目标重复拒绝只刷新过期时刻；表满时按写入次序覆盖最旧的一条。</summary>
    public void Observe(ulong objectId, long nowMs)
    {
        if (objectId == 0)
            return;

        var expiresAtMs = nowMs + TtlMs;
        for (var index = 0; index < Capacity; index++)
        {
            if (_objectIds[index] != objectId) continue;
            _expiresAtMs[index] = expiresAtMs;
            return;
        }

        var slot = (int)(_writes++ % Capacity);
        _objectIds[slot] = objectId;
        _expiresAtMs[slot] = expiresAtMs;
    }

    /// <summary>把未过期的条目写进目标缓冲并返回条数；过期条目就地清掉，容量不缩。</summary>
    public int Snapshot(Span<BlockedTarget> destination, long nowMs)
    {
        var count = 0;
        for (var index = 0; index < Capacity; index++)
        {
            if (_objectIds[index] == 0)
                continue;
            if (_expiresAtMs[index] <= nowMs)
            {
                _objectIds[index] = 0;
                continue;
            }

            if (count < destination.Length)
                destination[count++] = new BlockedTarget(_objectIds[index], _expiresAtMs[index]);
        }

        return count;
    }

    /// <summary>清空全部记忆（换 rotation / 新会话时调用）。</summary>
    public void Reset()
    {
        Array.Clear(_objectIds);
        Array.Clear(_expiresAtMs);
        _writes = 0;
    }
}
