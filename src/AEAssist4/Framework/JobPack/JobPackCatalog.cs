using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
using AEAssist4.Framework.Log;
using AEAssist4.JobPack;

namespace AEAssist4.Framework;

// 宿主职业包目录装载器：按目录为每个 <目录名>.jobpack.dll 创建可回收 ALC 并流式加载注册进 JobPackRegistry。
// 热重载或卸载时按目录注销并卸载旧 ALC；单个包加载失败仅降级告警，不阻塞启动或影响其余包。
[SuppressMessage("AEAssist4", "AEAS0011",
    Justification = "Pack replacement is serialized against a concurrent rotation switch; readers stay on the framework thread.")]
public static class JobPackCatalog
{
    // 职业包的固定文件名后缀：`<目录名>` + 它。入口程序集叫 `<目录名>.dll`，不会撞上。
    private const string Suffix = ".jobpack.dll";

    // 按规范化包目录索引的可卸载职业包句柄表：供热重载卸载旧代次，也供对应目录的入口 ALC 复用同一份程序集。
    private static readonly Dictionary<string, LoadedJobPackHandle> Handles = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();
    private static long _generation;

    // 职业包卸载通知：供持有包实例的长期单例（如 WorldProbe）及时释放引用，避免阻止 ALC 回收。
    internal static event Action<IReadOnlyList<string>>? PacksUnloaded;

    /// <summary>
    /// 扫描 <paramref name="acrRoot"/> 的直接子目录，把每个 <c>&lt;目录名&gt;.jobpack.dll</c> 里的 <c>IJobPack</c> 注册进
    /// <c>JobPackRegistry</c>。<paramref name="warn"/> 收到的是给用户看的告警（目录缺失、单个包加载失败），
    /// 不影响其余包。返回成功注册的包数；目录不存在时返回 0。
    /// </summary>
    public static int RegisterFromDirectory(string acrRoot, Action<string>? warn = null)
    {
        if (!Directory.Exists(acrRoot))
        {
            warn?.Invoke($"[JobPack] ACR directory not found, no job pack registered: {acrRoot}");
            return 0;
        }

        var registered = 0;
        var seenFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in Directory.EnumerateDirectories(acrRoot))
        {
            seenFolders.Add(NormalizeDirectory(directory));
            registered += RegisterFolder(directory, warn);
        }

        // 卸载该根目录下已被删除的旧目录句柄，避免已删目录残留在注册表与内存中。
        UnloadRemovedSubfolders(acrRoot, seenFolders);
        return registered;
    }

    /// <summary>
    /// 为单个包目录加载并注册 <c>&lt;目录名&gt;.jobpack.dll</c>；若该目录已有旧代次职业包，先卸载旧 ALC 再流式加载新版。
    /// 目录不存在或没有 <c>&lt;目录名&gt;.jobpack.dll</c> 时卸载旧句柄并返回 0（不产生告警）。
    /// </summary>
    public static int RegisterFolder(string folderPath, Action<string>? warn = null)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            return 0;

        var normalizedDir = NormalizeDirectory(folderPath);
        if (!Directory.Exists(normalizedDir))
        {
            UnloadFolder(normalizedDir);
            return 0;
        }

        var folderName = Path.GetFileName(normalizedDir);
        // 文件名大小写不敏感：包目录名按作者习惯大小写不一，不能因为一个字母就静默漏装。
        var candidate = Directory
            .EnumerateFiles(normalizedDir)
            .FirstOrDefault(file => string.Equals(Path.GetFileName(file), folderName + Suffix, StringComparison.OrdinalIgnoreCase));
        if (candidate is null)
        {
            UnloadFolder(normalizedDir);
            return 0;
        }

        // 先卸载同一目录的旧代次，确保同目录只有一个活跃 JobPackAssemblyLoadContext。
        UnloadFolder(normalizedDir);

        var generation = Interlocked.Increment(ref _generation);
        JobPackAssemblyLoadContext? context = null;
        var registeredPackIds = new List<string>();
        try
        {
            context = new JobPackAssemblyLoadContext(candidate, generation);
            var assembly = context.LoadManagedFile(candidate);
            var assemblyName = assembly.GetName().Name ?? Path.GetFileNameWithoutExtension(candidate);
            var found = 0;
            foreach (var type in assembly.GetTypes())
            {
                if (type.IsAbstract || !typeof(IJobPack).IsAssignableFrom(type))
                    continue;
                if (Activator.CreateInstance(type) is not IJobPack pack)
                    continue;
                found++;
                if (TryRegister(pack, Path.GetFileName(candidate), warn))
                    registeredPackIds.Add(pack.Id);
            }

            // 装载成功却一个包都没认出来，最常见的成因是契约程序集跨 ALC 出现了两份；
            // 这时必须留一条告警并立刻卸载该 ALC，不留泄漏句柄。
            if (found == 0)
            {
                warn?.Invoke($"[JobPack] {candidate} loaded but declares no IJobPack implementation (contract identity mismatch?)");
                context.Unload();
                return 0;
            }

            if (registeredPackIds.Count == 0)
            {
                context.Unload();
                return 0;
            }

            var handle = new LoadedJobPackHandle(
                normalizedDir,
                candidate,
                assemblyName,
                assembly,
                context,
                registeredPackIds.ToArray());

            lock (Gate)
                Handles[normalizedDir] = handle;

            return registeredPackIds.Count;
        }
        catch (Exception exception)
        {
            // 坏包（缺依赖、版本不匹配、构造函数抛）只让这个包缺席，不留半成品句柄，不影响其余目录。
            foreach (var packId in registeredPackIds)
                JobPackRegistry.Unregister(packId);
            context?.Unload();
            warn?.Invoke($"[JobPack] Failed to load job pack {candidate}: {exception.GetType().Name}: {exception.Message}");
            return 0;
        }
    }

    /// <summary>
    /// 重新扫一遍 <paramref name="acrRoot"/> 并用新代次可回收 ALC 重新加载注册（热重载用）。
    /// </summary>
    public static int Refresh(string acrRoot, Action<string>? warn = null) => RegisterFromDirectory(acrRoot, warn);

    /// <summary>卸载指定包目录当前持有的职业包：注销 <see cref="JobPackRegistry"/> 映射并卸载其可回收 ALC。</summary>
    public static bool UnloadFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            return false;

        var normalizedDir = NormalizeDirectory(folderPath);
        LoadedJobPackHandle? removed;
        lock (Gate)
            Handles.Remove(normalizedDir, out removed);

        if (removed is null)
            return false;

        UnloadHandle(removed);
        return true;
    }

    /// <summary>卸载指定 ACR 根目录下所有已加载的职业包（可按目录名跳过仍在关闭中的目录）。</summary>
    public static int UnloadDirectory(string acrRoot, Func<string, bool>? shouldSkipFolder = null)
    {
        if (string.IsNullOrWhiteSpace(acrRoot))
            return 0;

        var normalizedRoot = NormalizeDirectory(acrRoot);
        var prefix = normalizedRoot + Path.DirectorySeparatorChar;
        List<LoadedJobPackHandle>? toUnload = null;

        lock (Gate)
        {
            List<string>? keysToRemove = null;
            foreach (var pair in Handles)
            {
                if (!pair.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(pair.Key, normalizedRoot, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var folderName = Path.GetFileName(pair.Key);
                if (shouldSkipFolder?.Invoke(folderName) == true)
                    continue;

                (keysToRemove ??= []).Add(pair.Key);
                (toUnload ??= []).Add(pair.Value);
            }

            if (keysToRemove is not null)
            {
                foreach (var key in keysToRemove)
                    Handles.Remove(key);
            }
        }

        if (toUnload is null)
            return 0;

        foreach (var handle in toUnload)
            UnloadHandle(handle);
        return toUnload.Count;
    }

    /// <summary>
    /// 供 <see cref="PackageAssemblyLoadContext"/> 按包目录解析同一目录对应的 <c>*.jobpack.dll</c>，
    /// 保证入口包与宿主使用同一份职业包程序集身份，且热重载后旧代次不会滞留在全局共享表中。
    /// </summary>
    internal static bool TryResolvePackAssembly(string packageDirectory, string assemblyName, [NotNullWhen(true)] out Assembly? assembly)
    {
        var normalizedDir = NormalizeDirectory(packageDirectory);
        lock (Gate)
        {
            if (Handles.TryGetValue(normalizedDir, out var handle)
                && string.Equals(handle.AssemblyName, assemblyName, StringComparison.OrdinalIgnoreCase))
            {
                assembly = handle.Assembly;
                return true;
            }
        }

        assembly = null;
        return false;
    }

    // 仅供测试验证可回收 ALC 是否已被 GC 回收，不暴露强引用。
    internal static WeakReference? CaptureLoadedContextWeakReference(string folderPath)
    {
        var normalizedDir = NormalizeDirectory(folderPath);
        lock (Gate)
        {
            return Handles.TryGetValue(normalizedDir, out var handle)
                ? new WeakReference(handle.LoadContext)
                : null;
        }
    }

    // 认出一个包之后唯一的门：校验契约 ABI 版本与量谱种类自洽，然后注册。
    // `origin` 只用于告警文案（文件名）。返回是否注册成功。internal 供门禁直接喂合成包。
    internal static bool TryRegister(IJobPack pack, string origin, Action<string>? warn = null)
    {
        var contractVersion = pack.ContractVersion;
        if (contractVersion < JobPackContractVersion.MinSupported
            || contractVersion > JobPackContractVersion.Current)
        {
            warn?.Invoke($"[JobPack] {origin} declares incompatible ContractVersion {contractVersion}: supported range is [{JobPackContractVersion.MinSupported}, {JobPackContractVersion.Current}]; skipped");
            return false;
        }

        var modelKind = pack.World.CreateGaugeModel().Kind;
        if (modelKind != pack.GaugeKind)
        {
            warn?.Invoke($"[JobPack] {origin} declares gauge={pack.GaugeKind} but its world builds {modelKind} models; skipped");
            return false;
        }

        JobPackRegistry.Register(pack);
        CoreLogger.Info($"[JobPack] loaded {pack.Id} ({origin}) job={pack.Job} gauge={pack.GaugeKind}");
        return true;
    }

    private static void UnloadRemovedSubfolders(string acrRoot, HashSet<string> activeSubfolders)
    {
        var normalizedRoot = NormalizeDirectory(acrRoot);
        var prefix = normalizedRoot + Path.DirectorySeparatorChar;
        List<LoadedJobPackHandle>? removed = null;

        lock (Gate)
        {
            List<string>? keysToRemove = null;
            foreach (var pair in Handles)
            {
                if (!pair.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (activeSubfolders.Contains(pair.Key))
                    continue;
                (keysToRemove ??= []).Add(pair.Key);
                (removed ??= []).Add(pair.Value);
            }

            if (keysToRemove is not null)
            {
                foreach (var key in keysToRemove)
                    Handles.Remove(key);
            }
        }

        if (removed is null)
            return;

        foreach (var handle in removed)
            UnloadHandle(handle);
    }

    private static void UnloadHandle(LoadedJobPackHandle handle)
    {
        foreach (var packId in handle.PackIds)
        {
            JobPackRegistry.Unregister(packId);
            CoreLogger.Info($"[JobPack] unloaded {packId} ({Path.GetFileName(handle.PackFilePath)})");
        }

        PacksUnloaded?.Invoke(handle.PackIds);
        handle.LoadContext.Unload();
    }

    private static string NormalizeDirectory(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    // 单个职业包目录的可卸载句柄。
    private sealed class LoadedJobPackHandle(
        string directoryPath,
        string packFilePath,
        string assemblyName,
        Assembly assembly,
        JobPackAssemblyLoadContext loadContext,
        string[] packIds)
    {
        public string DirectoryPath { get; } = directoryPath;
        public string PackFilePath { get; } = packFilePath;
        public string AssemblyName { get; } = assemblyName;
        public Assembly Assembly { get; } = assembly;
        public JobPackAssemblyLoadContext LoadContext { get; } = loadContext;
        public string[] PackIds { get; } = packIds;
    }
}
