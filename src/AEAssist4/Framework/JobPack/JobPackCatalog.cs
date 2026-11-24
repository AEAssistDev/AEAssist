using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.CombatRoutine;
using AEAssist4.Framework.Log;
using AEAssist4.JobPack;

using System.Diagnostics.CodeAnalysis;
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
[SuppressMessage("AEAssist4", "AEAS0011",
    Justification = "Pack replacement is serialized against a concurrent rotation switch; readers stay on the framework thread.")]
public static class JobPackCatalog
{
    // 职业包的固定文件名后缀：`<目录名>` + 它。入口程序集叫 `<目录名>.dll`，不会撞上。
    private const string Suffix = ".jobpack.dll";

    // 上一次装载留下的"文件戳 + 程序集实例"。只用来回答一个问题：文件换了、但运行期给回来的还是
    // 同一个程序集实例吗？是的话说明新字节没进来（同一个 ALC 里同一身份只装一次），必须让用户知道。
    private static readonly Dictionary<string, (DateTime Stamp, long Length, Assembly Assembly)> Loaded = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();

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
                // 入口包（`<目录名>.dll`）编译期引用了同一个 `*.jobpack.dll`。把宿主这一份登记进入口
                // ALC 的共享表，它才会复用这一份；否则入口 ALC 会按路径在包目录里再装一份并锁住文件，
                // 同进程出现两份事实表/量谱模型静态，ACR 下次构建也写不进去。
                PackageAssemblyLoadContext.AddHostAssembly(assembly);
                WarnIfLoadServedStaleBytes(candidate, assembly, warn);
                var found = 0;
                foreach (var type in assembly.GetTypes())
                {
                    if (type.IsAbstract || !typeof(IJobPack).IsAssignableFrom(type))
                        continue;
                    if (Activator.CreateInstance(type) is not IJobPack pack)
                        continue;
                    found++;
                    if (TryRegister(pack, Path.GetFileName(candidate), warn))
                        registered++;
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

    /// <summary>
    /// 重新扫一遍 <paramref name="acrRoot"/> 并注册（热重载用）。扫描规则与
    /// <see cref="RegisterFromDirectory"/> 完全同一份，这里只把"这是第二遍"的意图写进名字。
    ///
    /// 为什么需要单独一个入口：包 dll（`*.jobpack.dll`）与入口 dll（`&lt;目录名&gt;.dll`）是两条装载链，
    /// `RotationManager.ReloadAll` 只换入口那一条。入口换了新版本、包还是旧的那份时，两边的事实哈希与
    /// 量谱字段名会对不上，症状是"重载成功了但量谱/诊断行按旧契约解析"。
    ///
    /// 不需要先清表：`JobPackRegistry.Register` 是 last-wins，同 `JobId` 的旧包会被新包原地覆盖；
    /// 先清表反而会留出一段"这个职业没有包"的空窗，那期间发布的帧会按无量谱处理。
    ///
    /// **它换不掉已经装过的字节**：同一个 `AssemblyLoadContext` 里同一程序集身份只装一次，第二次
    /// `LoadFromStream` 返回的是已加载的那个实例（不抛，也不重装）。所以重扫能处理的是
    /// "包目录**新增**、程序集身份变了（版本号改了）"，换不掉"同名同版本原地重编"。后一种情况会走
    /// `WarnIfLoadServedStaleBytes` 留一条告警，不静默。
    ///
    /// **包目录被移除或换名也不会注销**：`JobPackRegistry` 只有 `Clear`（整表清空，只给测试用），
    /// 没有按 `JobId` 摘除——运行期把某个职业的包抽走会让那个职业的量谱/规则在帧侧突然消失，
    /// 那不是热重载该做的事。删包等于改部署，要重启。
    /// </summary>
    public static int Refresh(string acrRoot, Action<string>? warn = null) => RegisterFromDirectory(acrRoot, warn);

    // 认出一个包之后唯一的门：量谱种类自洽，然后注册。
    //
    // 为什么要在装载期拦：`JobPackRegistry.Register` 按 `Job` 与 `GaugeKind` 各写一把键。包自称诗人、
    // 造出来的却是僧模型时，"诗人"这把键指向僧量谱，另一个职业的 `ForGauge` 被静默换人回答——症状是
    // 某个职业突然读不到自己的量谱，排查时完全看不出是哪个包干的。宁可让它缺席并留下一条告警。
    //
    // `origin` 只用于告警文案（文件名）。返回是否注册成功。internal 供门禁直接喂合成包。
    internal static bool TryRegister(IJobPack pack, string origin, Action<string>? warn = null)
    {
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

    // 文件戳变了、但 ALC 给回来的还是上一次那个程序集实例：说明新字节没进来。
    // 不在这里抛、也不拦注册（旧包仍然比没有包好），只把"重启才生效"说清楚——静默换成旧字节
    // 正是这一层最难查的故障：重载看起来成功了，量谱字段却按旧契约解析。
    private static void WarnIfLoadServedStaleBytes(string path, Assembly assembly, Action<string>? warn)
    {
        var info = new FileInfo(path);
        var current = (info.LastWriteTimeUtc, info.Length);
        lock (Gate)
        {
            if (Loaded.TryGetValue(path, out var previous))
            {
                var changed = previous.Stamp != current.LastWriteTimeUtc || previous.Length != current.Length;
                if (changed && ReferenceEquals(previous.Assembly, assembly))
                {
                    warn?.Invoke($"[JobPack] {path} changed on disk but {assembly.GetName().Name} is already loaded in this session; restart to pick up the new bytes");
                }
            }

            Loaded[path] = (current.LastWriteTimeUtc, current.Length, assembly);
        }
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
