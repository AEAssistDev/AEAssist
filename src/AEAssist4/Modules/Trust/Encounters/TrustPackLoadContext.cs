using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.Trust;

/// <summary>
/// Trust 剧本包专用可回收程序集加载上下文（<c>isCollectible: true</c>）：
/// 共享宿主已加载的 <c>AEAssist4.Trust.EncounterSdk</c>、<c>AEAssist4.CombatRoutine.Contracts</c>、
/// <c>AEAssist4.Jobs</c> 与宿主上下文程序集，保证跨 ALC 类型身份严格一致；切本或释放时可完整卸载回收，永不锁磁盘文件。
/// </summary>
public sealed class TrustPackLoadContext : AssemblyLoadContext
{
    /// <summary>构造可回收的 Trust 剧本包加载上下文。</summary>
    public TrustPackLoadContext(string name)
        : base(name, isCollectible: true)
    {
    }

    /// <inheritdoc />
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var name = assemblyName.Name;
        if (string.Equals(name, "AEAssist4.Trust.EncounterSdk", StringComparison.Ordinal))
            return typeof(EncounterModule).Assembly;

        if (string.Equals(name, "AEAssist4.CombatRoutine.Contracts", StringComparison.Ordinal))
            return typeof(CombatFrame).Assembly;

        if (string.Equals(name, "AEAssist4.Jobs", StringComparison.Ordinal))
            return typeof(IJobDefinition).Assembly;

        if (string.Equals(name, "AEAssist4", StringComparison.Ordinal))
            return typeof(TrustPackLoadContext).Assembly;

        if (GetLoadContext(typeof(TrustPackLoadContext).Assembly) is { } hostContext
            && !ReferenceEquals(hostContext, Default)
            && !ReferenceEquals(hostContext, this))
        {
            try
            {
                return hostContext.LoadFromAssemblyName(assemblyName);
            }
            catch (FileNotFoundException)
            {
            }
            catch (FileLoadException)
            {
            }
        }

        if (!string.IsNullOrEmpty(name))
        {
            var loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (var i = 0; i < loaded.Length; i++)
            {
                var candidate = loaded[i];
                if (candidate.IsDynamic || IsIsolatedContext(GetLoadContext(candidate)))
                    continue;

                if (string.Equals(candidate.GetName().Name, name, StringComparison.Ordinal))
                    return candidate;
            }
        }

        return null;
    }

    private static bool IsIsolatedContext(AssemblyLoadContext? context)
    {
        if (context is null)
            return false;
        if (context is TrustPackLoadContext)
            return true;

        var typeName = context.GetType().Name;
        return string.Equals(typeName, "TimelineScriptLoadContext", StringComparison.Ordinal)
            || string.Equals(typeName, "PackageAssemblyLoadContext", StringComparison.Ordinal)
            || string.Equals(typeName, "PhaseSpecLoadContext", StringComparison.Ordinal);
    }
}
