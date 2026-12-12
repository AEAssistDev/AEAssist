using System;
using System.Diagnostics.CodeAnalysis;

namespace AEAssist4.Loader.Updater;

// 更新器时间源：Loader 在 Core 之前运行，拿不到 Core 的 IClock；
// 时间只用于日志与状态诊断、不参与帧逻辑，因此在这里集中豁免 AEAS0008。
internal static class UpdateClock
{
    [SuppressMessage(
        "AEAssist4",
        "AEAS0008",
        Justification = "Loader runs before Core and has no IClock; wall-clock timestamps are diagnostic only.")]
    public static DateTimeOffset UtcNow => TimeProvider.System.GetUtcNow();

    [SuppressMessage(
        "AEAssist4",
        "AEAS0008",
        Justification = "Loader runs before Core and has no IClock; wall-clock timestamps are diagnostic only.")]
    public static DateTime UtcDateTime => TimeProvider.System.GetUtcNow().UtcDateTime;

    [SuppressMessage(
        "AEAssist4",
        "AEAS0008",
        Justification = "Loader runs before Core and has no IClock; wall-clock timestamps are diagnostic only.")]
    public static long UtcTicks => TimeProvider.System.GetUtcNow().UtcTicks;

    [SuppressMessage(
        "AEAssist4",
        "AEAS0008",
        Justification = "Loader runs before Core and has no IClock; wall-clock timestamps are diagnostic only.")]
    public static DateTime LocalDateTime => TimeProvider.System.GetLocalNow().DateTime;
}
