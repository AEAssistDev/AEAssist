namespace AEAssist4.Config;

// 延迟补偿相关的共享边界与默认值；设置模型、UI、调度器与帧间隔采样器共用同一份口径。
internal static class CombatLatencyConstants
{
    public const int DefaultLatencyCompensationMs = 80;
    public const int MaximumLatencyCompensationMs = 500;
    // 原生 CanQueueGcd 的 GCD 预入队前瞻（见 MemApiAction.GcdQueueLeadMs），用户设置不超过该有效上限。
    public const int NativeGcdQueueLeadMs = 450;
    public const int DefaultGcdQueueWindowMs = NativeGcdQueueLeadMs;
    public const int MinimumGcdQueueWindowMs = 50;
    public const int MaximumGcdQueueWindowMs = NativeGcdQueueLeadMs;
    // 调度器/模拟世界的原始排队窗口上限（历史公共常量 ActionQueueWindowMs 仍为 500）。
    public const int MaximumSchedulerQueueWindowMs = 500;
    public const int DefaultGcdOffsetMs = 10;
    public const int MinimumGcdOffsetMs = 0;
    public const int MaximumGcdOffsetMs = 50;
    public const int FrameIntervalSampleCapacity = 5;
    public const int OutlierFrameIntervalMs = 100;
    public const int MaximumFrameIntervalMs = 200;
    public const float MinimumWeaveSafetyMarginMs = 0f;
    public const float DefaultWeaveSafetyMarginMs = 100f;
    public const float MaximumWeaveSafetyMarginMs = 500f;
}
