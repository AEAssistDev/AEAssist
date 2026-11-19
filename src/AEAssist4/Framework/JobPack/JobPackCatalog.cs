using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.JobPack;

namespace AEAssist4.Framework;

// 宿主的职业包目录装载器。
//
// **宿主不知道有哪些职业**：职业包由 ACR 目录里的契约决定——每个 `<包目录>/<包目录>.jobpack.dll`
// 自己声明 `IJobPack`，宿主只按形状认出它、注册进 `JobPackRegistry`。
// 所以这里不认职业 id、不读包内配置，只做"目录 → 程序集 → IJobPack → 注册"。
//
// **加载失败只降级**：某个包坏了不该挡住插件启动，也不该带走同目录其余包。任何异常都转成一条
// 告警后继续；没有包时对应职业的量谱与世界内容为空，宿主照常发布帧。
//
// 入口程序集（`<包目录>/<包目录>.dll`）由 `RotationManager` 自己的装载链负责；这里只碰
// `*.jobpack.dll` 这个独立文件名，两者同目录不同名，互不干扰。
public static class JobPackCatalog
{
    // 职业包的固定文件名后缀：`<目录名>` + 它。入口程序集叫 `<目录名>.dll`，不会撞上。
    private const string Suffix = ".jobpack.dll";

    /// <summary>
    /// 扫描 <paramref name="acrRoot"/> 的直接子目录，把每个 `<目录名>.jobpack.dll` 里的 `IJobPack` 注册进
    /// `JobPackRegistry`。<paramref name="warn"/> 收到的是给用户看的告警（目录缺失、单个包加载失败），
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
        foreach (var directory in Directory.EnumerateDirectories(acrRoot))
        {
            var folderName = Path.GetFileName(directory);
            // 文件名大小写不敏感：包目录名按作者习惯大小写不一，不能因为一个字母就静默漏装。
            var candidate = Directory
                .EnumerateFiles(directory)
                .FirstOrDefault(file => string.Equals(Path.GetFileName(file), folderName + Suffix, StringComparison.OrdinalIgnoreCase));
            if (candidate is null)
                continue;

            try
            {
                var assembly = LoadPack(candidate);
                var found = 0;
                foreach (var type in assembly.GetTypes())
                {
                    if (type.IsAbstract || !typeof(IJobPack).IsAssignableFrom(type))
                        continue;
                    if (Activator.CreateInstance(type) is not IJobPack pack)
                        continue;
                    JobPackRegistry.Register(pack);
                    registered++;
                    found++;
                }

                // 装载成功却一个包都没认出来，最常见的成因是契约程序集跨 ALC 出现了两份；
                // 这时必须留一条告警，否则表现为"目录里有包但职业永远缺席"。
                if (found == 0)
                    warn?.Invoke($"[JobPack] {candidate} loaded but declares no IJobPack implementation (contract identity mismatch?)");
            }
            catch (Exception exception)
            {
                // 坏包（缺依赖、版本不匹配、构造函数抛）只让这个包缺席，不影响其余目录。
                warn?.Invoke($"[JobPack] Failed to load job pack {candidate}: {exception.GetType().Name}: {exception.Message}");
            }
        }

        return registered;
    }

    // 装载必须发生在 `IJobPack` 所在的 ALC 里，不能写死 `AssemblyLoadContext.Default`：
    // 生产里 Core 被 Loader 装进可回收的 `AEAssist4Core` ALC，装进 Default 会让包看到另一份
    // `AEAssist4.JobPack.Contracts`，`typeof(IJobPack).IsAssignableFrom` 永远为假，注册静默落空；
    // 模拟器与测试里两者本来就是同一个 Default，行为不变。
    private static Assembly LoadPack(string path)
    {
        var context = AssemblyLoadContext.GetLoadContext(typeof(IJobPack).Assembly) ?? AssemblyLoadContext.Default;
        // 按字节流入 ALC（与 `RotationManager` 装载入口程序集同一理由）：`LoadFromAssemblyPath`
        // 会在整个会话期间映射住 dll，ACR 半边下次构建时就写不进去。
        var bytes = File.ReadAllBytes(path);
        using var stream = new MemoryStream(bytes);
        return context.LoadFromStream(stream);
    }
}
