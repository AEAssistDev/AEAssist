using AEAssist4.Framework;
using AEAssist4.Simulation;

namespace AEAssist4.Simulator;
static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // 职业数据由包提供：模拟器从 ACR 目录按 `<目录名>.jobpack.dll` 装载，与宿主启动同一口径。
        // 装载失败只降级成一条告警；真要用到诗人包而它缺席时，场景会明确拒绝运行，不静默换一套内容。
        JobPackCatalog.RegisterFromDirectory(AcrRootDirectory, message => Console.Error.WriteLine(message));
        var mode = ParseMode(args);
        // `--ai-run` 在构造窗口之前接走：它不开窗口、不碰 OpenGL，没有显示环境的机器也能跑。
        if (mode == SimulatorMode.AiRun)
        {
            AiRunCheck.Run();
            return;
        }

        var level = ParseLevel(args);
        var skillSpeed = ParseSkillSpeed(args);
        var spellSpeed = ParseSpellSpeed(args);
        // 面板副属性：真机读数从 `stats` RPC section 抄（`PlayerState.Attributes[27/22/44]`）。
        // 不给 = 裸装基准（420/420/440：暴击 5%、直击 0%、信念 1.0）。
        var criticalHit = ParseStat(args, "crit");
        var directHit = ParseStat(args, "dh");
        var determination = ParseStat(args, "det");
        var smoke = args.Contains("--smoke", StringComparer.OrdinalIgnoreCase)
            || mode is not SimulatorMode.None
            || string.Equals(Environment.GetEnvironmentVariable("AEASSIST_SIMULATOR_SMOKE"), "1", StringComparison.Ordinal);
        var schedule = ParseSchedule(args);
        using var window = new SimulatorWindow(smoke, mode, level, skillSpeed, spellSpeed, criticalHit, directHit, determination, schedule);
        window.Run();
        if (smoke && !window.SmokeSucceeded)
            throw new InvalidOperationException("Simulator smoke mode exited before rendering its first frame.");
    }

    // 模式（`--bard-smoke` / `--combat-smoke` / `--combat-run` / `--ai-run`）任意两个都不许并存。
    //
    // 这里按"收集到了几个模式开关"判，而不是逐对写 `if`：三种模式是三个各自的每帧步骤，同时开着就会
    // 在同一帧里互相改 rotation 状态。逐对写法在加第四个模式时必然漏一对，而漏掉的那对不会报错，
    // 只会跑出一条看着像产品 bug 的红——所以判据写成"计数 > 1 就抛"。
    //
    // 消息里点名是哪两个开关打架了：只说"模式冲突"，在 CI 的日志里等于要人再读一遍源码。
    internal static SimulatorMode ParseMode(string[] args)
    {
        var modes = new List<(SimulatorMode Mode, string Switch)>(4);
        if (args.Contains("--bard-smoke", StringComparer.OrdinalIgnoreCase))
            modes.Add((SimulatorMode.BardSmoke, "--bard-smoke"));
        if (args.Contains("--combat-smoke", StringComparer.OrdinalIgnoreCase))
            modes.Add((SimulatorMode.CombatSmoke, "--combat-smoke"));
        if (args.Contains("--combat-run", StringComparer.OrdinalIgnoreCase))
            modes.Add((SimulatorMode.CombatRun, "--combat-run"));
        if (args.Contains("--ai-run", StringComparer.OrdinalIgnoreCase))
            modes.Add((SimulatorMode.AiRun, "--ai-run"));

        // 同一个开关写两遍不是冲突（`Contains` 只会命中一次，所以这里天然不会重复计数）。
        if (modes.Count > 1)
        {
            var switches = string.Join(" / ", modes.Select(entry => entry.Switch));
            throw new ArgumentException(
                $"{switches} 驱动的是同一个 rotation，同帧交错会互相改状态，不能并存。一次只给一个。");
        }

        return modes.Count == 1 ? modes[0].Mode : SimulatorMode.None;
    }

    // `--schedule=free|demo|immune`：只有 `--combat-run` 用得上（`--ai-run` 的五个阶段固定 120 秒跑道）。
    // 不给 = null（木桩 120 秒）；给了就按 `FightSchedules` 里的那份窗口表跑长。写坏当场抛，
    // 静默退回木桩会让"我明明给了时间轴"变成一次读着正常、其实没装时间轴的运行。
    internal static FightSchedule? ParseSchedule(string[] args)
    {
        const string prefix = "--schedule=";
        var raw = args.FirstOrDefault(x => x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        if (raw is null)
        {
            if (args.Contains("--schedule", StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException("--schedule 要写成 --schedule=<free|demo|immune|boss轴id>。");
            return null;
        }

        // boss 轴是数据文件（`test/AEAssist4.Simulation/Schedules/*.json`，一个 boss 一份）：
        // 解析名字之前先注册。加载幂等，多次 `ParseSchedule` 也安全。
        FightSchedules.LoadDirectory(SchedulesDirectory);
        return FightSchedules.Resolve(raw[prefix.Length..]);
    }

    /// <summary>
    /// 职业包所在的 ACR 根目录。开发布局（`Output/&lt;Cfg&gt;/Simulator/`）里 ACR 与模拟器目录同级
    /// （`Output/&lt;Cfg&gt;/ACR`，按配置分）；真机布局（`...\plugin\AEAssist4`）里退两级到 Dalamud 根。
    /// 与宿主 `RotationManager.ResolveAcrRootDirectory` 同一口径。
    /// </summary>
    private static string AcrRootDirectory
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            var parent = directory.Parent;
            var root = parent is not null && parent.Name is "Debug" or "Release" or "Experimental"
                ? parent
                : parent?.Parent;
            return Path.Combine(root?.FullName ?? directory.FullName, "ACR");
        }
    }

    /// <summary>boss 时间轴目录的源路径（与机制 profile 同法：从仓库源码树读，不依赖输出目录）。</summary>
    private static string SchedulesDirectory
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AEAssist4.sln")))
                directory = directory.Parent;
            if (directory is null)
                throw new DirectoryNotFoundException($"AEAssist4.sln not found above {AppContext.BaseDirectory}.");
            return Path.Combine(directory.FullName, "test", "AEAssist4.Simulation", "Schedules");
        }
    }

    // `--level=N`：把玩家等级打进世界。等级是世界的真实输入——`IsUnlocked`/`IsLevelEnough`/`IsReady`
    // 都按它判"学会了没有"。缺省 null = 沿用世界默认的 90 级。
    //
    // 写坏的参数（`--level`、`--level=`、`--level=abc`）一律当场抛，不做静默忽略：静默回落到 90 级会让人
    // 以为真的按那个等级跑过一遍，而"静默走另一条分支"正是这个模拟器一直在修的那类毛病。
    internal static byte? ParseLevel(string[] args)
    {
        var raw = args.FirstOrDefault(x => x.StartsWith("--level=", StringComparison.OrdinalIgnoreCase));
        if (raw is null)
        {
            if (args.Contains("--level", StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException("--level 要写成 --level=<等级>。");
            return null;
        }

        var text = raw["--level=".Length..];
        if (!byte.TryParse(text, out var level))
            throw new ArgumentException($"--level=<等级> 里的等级不是 0..255 的数：'{text}'。");
        // 但 `byte` 收得下不等于它是等级：真实等级只有 1..100。0 与 >100 都是笔误（`--level=50` 少打一个
        // 5 就是 0，跑出一个"什么都没解锁"的世界；`--level=255` 同理），而那种运行看着像模像样、只是走了
        // 另一条分支——与上面几条同一个待遇，当场抛。
        if (level is < 1 or > 100)
            throw new ArgumentException($"--level=<等级> 里的等级要在 1..100（玩家的真实等级范围）：'{text}'。");
        return level;
    }

    // `--skill-speed=N`：满级面板技能速度总值（不是加成）。给了就按满级等级修正算 GCD，
    // 例如 1162 → 2415ms；不给 = 2500ms 基准。只对满级有意义，所以 `--level` 非 100 时别混用。
    internal static uint? ParseSkillSpeed(string[] args)
    {
        var raw = args.FirstOrDefault(x => x.StartsWith("--skill-speed=", StringComparison.OrdinalIgnoreCase));
        if (raw is null)
        {
            if (args.Contains("--skill-speed", StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException("--skill-speed 要写成 --skill-speed=<总值>。");
            return null;
        }

        var text = raw["--skill-speed=".Length..];
        if (!uint.TryParse(text, out var value) || value is < 1 or > 5000)
            throw new ArgumentException($"--skill-speed=<总值> 里的值要在 1..5000：'{text}'。");
        return value;
    }

    // `--spell-speed=N`：满级面板咏唱速度总值；只缩放读条时间（cast），不改 GCD。
    internal static uint? ParseSpellSpeed(string[] args)
    {
        var raw = args.FirstOrDefault(x => x.StartsWith("--spell-speed=", StringComparison.OrdinalIgnoreCase));
        if (raw is null)
        {
            if (args.Contains("--spell-speed", StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException("--spell-speed 要写成 --spell-speed=<总值>。");
            return null;
        }

        var text = raw["--spell-speed=".Length..];
        if (!uint.TryParse(text, out var value) || value is < 1 or > 5000)
            throw new ArgumentException($"--spell-speed=<总值> 里的值要在 1..5000：'{text}'。");
        return value;
    }

    // `--crit=N` / `--dh=N` / `--det=N`：满级面板副属性总值。真机读数从调试 RPC 的 `stats` section 抄
    // （`PlayerState.Attributes` 的 27 / 22 / 44 号：暴击 / 直击 / 信念）。不给 = 裸装基准。
    // 上限 10000 只防笔误（满级副属性总值远小于它），写坏当场抛，不静默回落到基准。
    internal static uint? ParseStat(string[] args, string name)
    {
        var switchName = $"--{name}";
        var prefix = $"{switchName}=";
        var raw = args.FirstOrDefault(x => x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        if (raw is null)
        {
            if (args.Contains(switchName, StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException($"{switchName} 要写成 {prefix}<总值>。");
            return null;
        }

        var text = raw[prefix.Length..];
        if (!uint.TryParse(text, out var value) || value is < 1 or > 10_000)
            throw new ArgumentException($"{prefix}<总值> 里的值要在 1..10000：'{text}'。");
        return value;
    }
}
