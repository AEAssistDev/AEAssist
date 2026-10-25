using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Simulation;

/// <summary>
/// 训练器与模拟器共用的时间轴预设。**时间轴是战斗数据，不是权重**：换一场战斗只换这一份，
/// 策略/ACR 看到的永远只是帧里的事实（目标还能不能选中、这个动作放不放得出去）。
///
/// 预设回答不同的问题：
/// * <see cref="Free"/> —— 木桩：动作层有没有余量（P0 已经回答：没有）。
/// * <see cref="Demo"/> —— 十分钟、六段上天与锁行动：**能被感知**的"打不了"窗口。
///   循环看得见（目标不可选中 / 动作不就绪），所以这一份测的是"反应得对不对、恢复得快不快"。
/// * <see cref="Immune"/> —— 在 Demo 之上再插两段免疫：**不能被感知**的窗口。帧里一切正常、
///   提交也成功，只是伤害不结算。反应式策略没有能力避开它，所以这一份测的是"知道未来值多少"
///   ——它正是规划器（P3）与时间轴输入（P7）的收益来源。
/// * <see cref="Mix"/>（`mix1..mix8`）—— 确定性生成的场次族：总长 8~12.5 分钟，
///   在爆发周期边界附近按概率插免疫。**训练 mix1..4 / 留出 mix5..8**
///   （"泛化"只有几份样本时，任何一个改进都可能是对这些剧本的拟合）。
/// * **死亡轴**（`death-burst` / `death-song` / `death-empty`）—— 三种**显式死亡时点**：
///   第一套爆发刚开完、第一次换歌前后、第二个 120 秒爆发窗口之前。`mix*` 里的死亡位置是生成器
///   摇出来的，这一族把它钉死，好让"复活后多快回到正轨"在同一批尺上比较。
/// * **boss 轴**（`Schedules/*.json`）—— **实战标定**的时间轴是数据文件，不是代码：一个 boss
///   一份 JSON（格式与校验在 `Schedules/FightScheduleFile.cs`，契约见 `docs/contracts/fight-schedule.md`），
///   宿主启动时 <see cref="LoadDirectory"/> 注册进 <see cref="Resolve"/>（训练器在 `CliOptions.Parse`、
///   模拟器在 `ParseSchedule`）。第一份是 `lindwurm`：国服 FFLogs encounter 104，前 20 诗人
///   施法序列对齐出的统一停手窗口（真实机制，不是生成器产物）。
/// </summary>
public static class FightSchedules
{
    /// <summary>教程里那条时间轴的形状：1:20 上天 → 1:30 落地 → 1:40 锁行动 → 1:44 恢复。</summary>
    private static readonly FightSegment Opening = new(80_000, 90_000, FightWindow.Untargetable);
    private static readonly FightSegment OpeningLock = new(100_000, 104_000, FightWindow.ActionLocked);

    /// <summary>全程可打（木桩）。</summary>
    public static FightSchedule Free => FightSchedule.Free;

    /// <summary>十分钟、六段窗口，全部是循环**能感知**的两种（不可选中 / 锁行动）。</summary>
    public static FightSchedule Demo { get; } = new([
        Opening,
        OpeningLock,
        new FightSegment(240_000, 248_000, FightWindow.Untargetable),
        new FightSegment(300_000, 302_000, FightWindow.ActionLocked),
        new FightSegment(460_000, 466_000, FightWindow.Untargetable),
        new FightSegment(520_000, 525_000, FightWindow.ActionLocked),
    ]);

    /// <summary>
    /// Demo + 两段免疫：能选中、能提交、伤害不结算的窗口（反应式策略看不见）。
    /// </summary>
    public static FightSchedule Immune { get; } = new([
        Opening,
        OpeningLock,
        new FightSegment(160_000, 176_000, FightWindow.Invulnerable),
        new FightSegment(240_000, 248_000, FightWindow.Untargetable),
        new FightSegment(300_000, 302_000, FightWindow.ActionLocked),
        new FightSegment(380_000, 400_000, FightWindow.Invulnerable),
        new FightSegment(460_000, 466_000, FightWindow.Untargetable),
        new FightSegment(520_000, 525_000, FightWindow.ActionLocked),
    ]);

    /// <summary>
    /// boss 轴注册表：`Schedules/*.json` 经 <see cref="LoadDirectory"/> 进来。
    /// 键 = 文件 id（kebab-case，`Resolve` 的小写化不改变它）；注册是幂等的——同一 id 同一内容
    /// 重复加载是 no-op（宿主各自启动一次、测试并行加载都安全），同一 id 不同内容当场抛
    /// （两个 checkout 的轴串进同一个进程 = 读数没有意义）。
    /// </summary>
    private static readonly Dictionary<string, FightScheduleFile> FileSchedules = new(StringComparer.Ordinal);
    private static readonly object FileLock = new();

    /// <summary>内置预设名（文件 id 撞上它们当场抛：`demo` 是演示场的名字，不许被数据文件顶掉）。</summary>
    private static readonly HashSet<string> BuiltinNames = new(StringComparer.Ordinal)
    {
        "free", "none", "demo", "immune", "mix1", "mix2", "mix3", "mix4", "mix5", "mix6", "mix7", "mix8",
        "death-burst", "death-song", "death-empty",
    };

    /// <summary>
    /// 加载一个目录里的全部 `*.json` boss 轴（按文件名 ordinal 序，坏文件当场抛、不静默跳过）。
    /// 宿主在启动/解析参数时调一次；目录必须存在——它随源码走，缺了说明 checkout 坏了。
    /// </summary>
    public static void LoadDirectory(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        if (!Directory.Exists(full))
            throw new DirectoryNotFoundException($"Fight schedule directory not found: '{full}'.");

        foreach (var file in Directory.GetFiles(full, "*.json").OrderBy(Path.GetFileName, StringComparer.Ordinal))
            Register(FightScheduleFile.Load(file));
    }

    /// <summary>注册一份已解析的轴文件（幂等；id 撞内置名或撞不同内容的已注册项都抛）。</summary>
    public static void Register(FightScheduleFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        lock (FileLock)
        {
            if (BuiltinNames.Contains(file.Id))
                throw new ArgumentException($"Fight schedule id '{file.Id}' collides with a built-in preset name.", nameof(file));
            if (FileSchedules.TryGetValue(file.Id, out var existing))
            {
                if (SameSchedule(existing.Schedule, file.Schedule))
                    return;
                throw new ArgumentException(
                    $"Fight schedule id '{file.Id}' is already registered with different segments/length.", nameof(file));
            }

            FileSchedules[file.Id] = file;
        }
    }

    /// <summary>已注册的 boss 轴 id（ordinal 升序快照；错误信息与测试用）。</summary>
    public static IReadOnlyList<string> LoadedIds
    {
        get
        {
            lock (FileLock)
                return FileSchedules.Keys.Order(StringComparer.Ordinal).ToArray();
        }
    }

    // 注册表的"同一份"判据：全局窗口、总长、目标表、DoT 黑名单与爆发时段逐位相同（文件对象本身可以不是同一个实例）。
    private static bool SameSchedule(FightSchedule left, FightSchedule right) =>
        left.LengthMs == right.LengthMs && left.Segments.SequenceEqual(right.Segments)
        && SameTimeline(left.Timeline, right.Timeline);

    private static bool SameTimeline(TimelineSchedule left, TimelineSchedule right)
    {
        if (left.LengthMs != right.LengthMs
            || !left.Segments.SequenceEqual(right.Segments)
            || !left.BurstWindows.SequenceEqual(right.BurstWindows)
            || left.DotBlacklist.Count != right.DotBlacklist.Count
            || left.Targets.Count != right.Targets.Count)
            return false;

        var leftBlacklist = left.DotBlacklist.OrderBy(entry => entry.DataId).ThenBy(entry => entry.Name, StringComparer.Ordinal).ToArray();
        var rightBlacklist = right.DotBlacklist.OrderBy(entry => entry.DataId).ThenBy(entry => entry.Name, StringComparer.Ordinal).ToArray();
        for (var index = 0; index < leftBlacklist.Length; index++)
        {
            if (leftBlacklist[index].DataId != rightBlacklist[index].DataId
                || !string.Equals(leftBlacklist[index].Name, rightBlacklist[index].Name, StringComparison.Ordinal))
                return false;
        }

        for (var index = 0; index < left.Targets.Count; index++)
        {
            var a = left.Targets[index];
            var b = right.Targets[index];
            if (a.Id != b.Id || a.DataId != b.DataId || a.BnpcNameId != b.BnpcNameId
                || !string.Equals(a.Name, b.Name, StringComparison.Ordinal)
                || a.Role != b.Role || a.SpawnMs != b.SpawnMs || a.DespawnMs != b.DespawnMs
                || !a.Targetable.SequenceEqual(b.Targetable))
                return false;
        }

        return true;
    }

    /// <summary>按名字查已注册的 boss 轴文件（内置预设返回 null）；找不到返回 null。</summary>
    public static FightScheduleFile? TryGetFile(string? name)
    {
        var key = name?.Trim().ToLowerInvariant();
        if (key is null)
            return null;
        lock (FileLock)
            return FileSchedules.GetValueOrDefault(key);
    }

    /// <summary>
    /// 场次族的编号：`mix1..mix8`。**训练 1..4、留出 5..8**（`FightSuite` 里那条边界只有一处定义）。
    /// 生成器是确定性的（显式 xorshift，不用 `Random`），同一个编号永远同一条时间轴。
    ///
    /// 生成规则刻意压住"知道未来才值钱"的那一类局面：每个爆发周期边界（120/240/360…秒）附近
    /// 按概率插一段 12~24 秒的免疫，其余位置撒 3~5 段不可选中/锁行动。
    /// </summary>
    public static FightSchedule Mix(int index) => index switch
    {
        1 => Mix1,
        2 => Mix2,
        3 => Mix3,
        4 => Mix4,
        5 => Mix5,
        6 => Mix6,
        7 => Mix7,
        8 => Mix8,
        _ => throw new ArgumentOutOfRangeException(nameof(index), $"mix index must be 1..8, got {index}."),
    };

    /// <summary>`mix1`：训练场次 1。</summary>
    public static FightSchedule Mix1 { get; } = Generated(0x1D2B_9F31, death: true);

    /// <summary>`mix2`：训练场次 2。</summary>
    public static FightSchedule Mix2 { get; } = Generated(0x5C71_E2A7);

    /// <summary>`mix3`：训练场次 3。</summary>
    public static FightSchedule Mix3 { get; } = Generated(0x7A0C_41D9, death: true);

    /// <summary>`mix4`：训练场次 4。</summary>
    public static FightSchedule Mix4 { get; } = Generated(0x39F6_8B53);

    /// <summary>`mix5`：留出场次 1（不参与训练）。</summary>
    public static FightSchedule Mix5 { get; } = Generated(0x2C4E_7B19, death: true);

    /// <summary>`mix6`：留出场次 2。</summary>
    public static FightSchedule Mix6 { get; } = Generated(0x6F31_0D87);

    /// <summary>`mix7`：留出场次 3。</summary>
    public static FightSchedule Mix7 { get; } = Generated(0x1B87_A5C3, death: true);

    /// <summary>`mix8`：留出场次 4。</summary>
    public static FightSchedule Mix8 { get; } = Generated(0x4D2F_E691);

    // 三条死亡轴共用 150 秒：跨两个 120 秒爆发周期，与 `EpisodeScenario.Free` 同量级。
    // 总长**显式声明**，所以 `DurationFor` 不需要为这一族特判（与 `mix*` 同一条路）。
    private const long DeathAxisLengthMs = 150_000;

    // 三条死亡轴共用的构造器：一段 `PlayerDead` + 若干"不平凡"的填充窗，走与 `mix*` 相同的
    // `Normalize`（排序 / 去重叠 / 丢残段）。生成器只负责 `mix*`，死亡时点由调用方钉死。
    private static FightSchedule DeathAxis(FightSegment death, params FightSegment[] fillers)
    {
        var segments = new List<FightSegment>(fillers.Length + 1) { death };
        segments.AddRange(fillers);
        return new FightSchedule(Normalize(segments, DeathAxisLengthMs), DeathAxisLengthMs);
    }

    /// <summary>
    /// `death-burst`：死在**第一套爆发刚开完**（`[30s, 38s)`）——buff 全丢、复唱不动，
    /// 复活后要重新起手。填充窗：`[12s, 18s)` 免疫（爆发前白打一段）、`[70s, 76s)` 上天。
    /// </summary>
    public static FightSchedule DeathBurst { get; } = DeathAxis(
        new FightSegment(30_000, 38_000, FightWindow.PlayerDead),
        new FightSegment(12_000, 18_000, FightWindow.Invulnerable),
        new FightSegment(70_000, 76_000, FightWindow.Untargetable));

    /// <summary>
    /// `death-song`：死在**第一次换歌前后**（`[47s, 55s)`）——歌与尾声清零，复活后要重新唱。
    /// 填充窗：`[100s, 106s)` 上天、`[130s, 137s)` 免疫。
    /// </summary>
    public static FightSchedule DeathSong { get; } = DeathAxis(
        new FightSegment(47_000, 55_000, FightWindow.PlayerDead),
        new FightSegment(100_000, 106_000, FightWindow.Untargetable),
        new FightSegment(130_000, 137_000, FightWindow.Invulnerable));

    /// <summary>
    /// `death-empty`：死在**第二个 120 秒爆发窗口之前**（`[115s, 123s)`）——复活时资源全空，
    /// 正好赶在 `[125s, 145s)` 的支援/爆发窗口门口重新起手。
    /// 填充窗：`[55s, 62s)` 免疫、`[95s, 100s)` 上天。
    /// </summary>
    public static FightSchedule DeathEmpty { get; } = DeathAxis(
        new FightSegment(115_000, 123_000, FightWindow.PlayerDead),
        new FightSegment(55_000, 62_000, FightWindow.Invulnerable),
        new FightSegment(95_000, 100_000, FightWindow.Untargetable));

    /// <summary>
    /// 生成一份"像真战斗"的时间轴（确定性：同一个 seed 永远同一条）。
    /// <paramref name="death"/> = 这场里死一次（6~10 秒）；族里混着有/没有，训练与评测都不许只见到一种。
    /// </summary>
    public static FightSchedule Generated(int seed, bool death = false)
    {
        var rng = new Xorshift(seed);
        // 8~12.5 分钟：真实团本里"长战斗"的量级，且一定跨过好几个 120 秒爆发周期。
        var totalMs = 480_000L + (rng.Next(4) * 90_000L);
        var segments = new List<FightSegment>(8);

        // 爆发周期边界附近放免疫：这套时间轴存在的理由就是这一类局面。
        for (var boundary = 120_000L; boundary < totalMs - 40_000; boundary += 120_000)
        {
            if (rng.Next(2) == 0)
                continue;
            var start = boundary - 4_000 + rng.Next(9_000);
            var duration = 12_000 + (rng.Next(4) * 4_000);
            segments.Add(new FightSegment(start, Math.Min(start + duration, totalMs - 30_000), FightWindow.Invulnerable));
        }

        // 再撒几段"打不了"：以不可选中为主（Boss 上天），偶发锁行动（演出/点名）。
        var count = 3 + rng.Next(3);
        for (var index = 0; index < count; index++)
        {
            var start = 60_000L + rng.Next((int)(totalMs - 180_000));
            var duration = 2_000 + (rng.Next(5) * 3_000);
            var window = rng.Next(5) == 0 ? FightWindow.ActionLocked : FightWindow.Untargetable;
            segments.Add(new FightSegment(start, start + duration, window));
        }

        // 一半的场次死一次：6~10 秒躺地（清 buff 与量谱、不清 CD）。它不是"机制"，
        // 而是最容易被忽略的那一类状态断裂——复活之后歌、DoT、爆发全都要重新起手。
        // **由调用方决定**（`death`），不摇号：族里"哪几场会死"必须是可复现的固定属性，
        // 否则两次训练的分布不一样，读数没得比。
        if (death)
        {
            var start = 90_000L + rng.Next((int)(totalMs - 150_000));
            var duration = 6_000 + (rng.Next(5) * 1_000);
            segments.Add(new FightSegment(start, start + duration, FightWindow.PlayerDead));
        }

        return new FightSchedule(Normalize(segments, totalMs), totalMs);
    }

    // 排序 → 去重叠 → 丢掉太短的残段。**生成器不改世界规则**：重叠窗口在 `FightSchedule` 里
    // 是非法输入，所以这里必须裁干净，而不是指望构造器宽容。
    private static List<FightSegment> Normalize(List<FightSegment> segments, long totalMs)
    {
        segments.Sort(static (left, right) => left.StartMs.CompareTo(right.StartMs));
        var result = new List<FightSegment>(segments.Count);
        var cursor = 0L;
        foreach (var segment in segments)
        {
            var start = Math.Max(segment.StartMs, cursor);
            var end = Math.Min(segment.EndMs, totalMs);
            if (end - start < 1_500)
                continue;
            result.Add(new FightSegment(start, end, segment.Window));
            cursor = end + 1_000;
        }

        return result;
    }

    // 显式 xorshift：生成器是可复现的输入，不该依赖 BCL 的随机算法。
    private struct Xorshift
    {
        private uint _state;

        public Xorshift(int seed) => _state = (uint)(seed * 2_246_822_519L) | 1u;

        /// <summary>`[0, max)` 里的下一个数。</summary>
        public int Next(int max)
        {
            if (max <= 0)
                return 0;
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return (int)(_state % (uint)max);
        }
    }

    /// <summary>
    /// 按名字取预设：先认内置名，再认 <see cref="LoadDirectory"/> 注册进来的 boss 轴 id；
    /// 都不认识当场抛（静默退回木桩会让"我明明给了时间轴"查不出来）。
    /// </summary>
    public static FightSchedule Resolve(string? name)
    {
        var key = name?.Trim().ToLowerInvariant();
        if (key is "mix5" or "mix6" or "mix7" or "mix8")
            return Mix(key[3] - '0');
        switch (key)
        {
            case null or "" or "free" or "none": return Free;
            case "demo": return Demo;
            case "immune": return Immune;
            case "mix1": return Mix1;
            case "mix2": return Mix2;
            case "mix3": return Mix3;
            case "mix4": return Mix4;
            case "death-burst": return DeathBurst;
            case "death-song": return DeathSong;
            case "death-empty": return DeathEmpty;
        }

        lock (FileLock)
        {
            if (key is not null && FileSchedules.TryGetValue(key, out var file))
                return file.Schedule;
        }

        var loaded = LoadedIds;
        throw new ArgumentException(
            $"Unknown schedule '{name}' (built-in: free|demo|immune|mix1..mix8|death-burst|death-song|death-empty; loaded from Schedules/: "
            + (loaded.Count == 0 ? "<none — call FightSchedules.LoadDirectory first>" : string.Join('|', loaded)) + ").");
    }

    /// <summary>
    /// 这份时间轴配多长的推演：优先用声明的总长；没有声明就"最后一个窗口结束 + 1 分钟收尾"，
    /// 向上取整到 30 秒，最少 120 秒。收尾那一分钟是给"恢复阶段"留的观测窗——只在窗口结束处
    /// 截断会把爆发后摇裁掉。
    /// </summary>
    public static int DurationFor(FightSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        var length = schedule.LengthMs > 0
            ? schedule.LengthMs
            : schedule.LastEndMs > 0 ? schedule.LastEndMs + 60_000 : 0;
        if (length <= 0)
            return 120_000;
        var rounded = (length + 29_999) / 30_000 * 30_000;
        return (int)Math.Max(120_000, rounded);
    }
}
