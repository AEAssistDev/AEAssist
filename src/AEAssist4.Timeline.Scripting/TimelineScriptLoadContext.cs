using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;

namespace AEAssist4.Timeline.Scripting;

/// <summary>
/// 可回收的时间轴脚本隔离加载上下文：
/// 仅共享宿主当前已加载的 <c>AEAssist4.CombatRoutine.Contracts</c> 与 <c>AEAssist4.JobPack.Contracts</c>，
/// 保证跨 ALC 的 <see cref="ITimelineScript"/> 接口类型身份一致；其余运行时程序集交回默认上下文，卸载时可被 GC 完整回收。
/// </summary>
public sealed class TimelineScriptLoadContext : AssemblyLoadContext
{
    /// <summary>构造可回收的时间轴脚本隔离上下文。</summary>
    public TimelineScriptLoadContext(string name)
        : base(name, isCollectible: true)
    {
    }

    /// <inheritdoc />
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (string.Equals(assemblyName.Name, "AEAssist4.CombatRoutine.Contracts", StringComparison.Ordinal))
            return typeof(ITimelineScript).Assembly;

        if (string.Equals(assemblyName.Name, "AEAssist4.JobPack.Contracts", StringComparison.Ordinal))
            return typeof(IJobPack).Assembly;

        return null;
    }
}
