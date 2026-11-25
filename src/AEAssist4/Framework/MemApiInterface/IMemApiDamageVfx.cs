namespace AEAssist4.Framework.MemApi;

/// <summary>在框架线程上采样附着于战斗角色的 VFX。</summary>
public interface IMemApiDamageVfx
{
    /// <summary>按需创建监听。关闭采样时会丢弃未读取的标记。</summary>
    void SetCaptureActive(bool active);

    /// <summary>读取下一笔标记；没有可用采样时返回 false。</summary>
    bool TryRead(out DamageVfxObservation observation);
}

/// <summary>特效附着的角色、资源路径和宿主单调时刻。附着角色不一定是施法者。</summary>
public readonly record struct DamageVfxObservation(ulong TargetObjectId, string Path, long ObservedAtMs);
