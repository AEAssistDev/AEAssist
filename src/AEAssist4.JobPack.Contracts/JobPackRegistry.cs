using System.Diagnostics.CodeAnalysis;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack;

// 职业包注册表：宿主启动时注册全部包，读侧走无锁不可变快照 O(1) 查表，写侧在锁内 Copy-On-Write 发布新快照。
// 同一职业/同一种量谱只保留最后一次注册（测试里 Clear 后重新注册是常态），替换与注销均同步清理双向索引。
// 豁免 AEAS0011：注册/注销发生在启动与测试重置，测试宿主会并行跑多个 collection 并发写，
// 写锁仅序列化快照重建，读侧全程无锁（Justification 只用 ASCII，AEAS0001 禁中文字面量）。
[SuppressMessage("AEAssist4", "AEAS0011",
    Justification = "Register/Unregister/Clear run at startup and in parallel test collections; writers serialize copy-on-write snapshot publication while readers are lock-free.")]
public static class JobPackRegistry
{
    private const int FastJobTableLength = 64;
    private const int FastGaugeTableLength = 32;

    private static readonly object Gate = new();
    private static readonly Dictionary<JobId, IJobPack> ByJob = [];
    private static readonly Dictionary<JobGaugeKind, IJobPack> ByGauge = [];
    private static Snapshot _snapshot = Snapshot.Empty;

    /// <summary>当前已注册的全部职业包（去重后的不可变快照）。</summary>
    public static IReadOnlyList<IJobPack> All => Volatile.Read(ref _snapshot).All;

    /// <summary>注册一个包；同一职业或同一量谱的旧包被替换，同时清理其残余的另一侧映射。</summary>
    public static void Register(IJobPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        lock (Gate)
        {
            if (ByJob.TryGetValue(pack.Job, out var oldByJob)
                && oldByJob.GaugeKind != pack.GaugeKind
                && ByGauge.TryGetValue(oldByJob.GaugeKind, out var mappedByOldGauge)
                && ReferenceEquals(mappedByOldGauge, oldByJob))
            {
                ByGauge.Remove(oldByJob.GaugeKind);
            }

            if (ByGauge.TryGetValue(pack.GaugeKind, out var oldByGauge)
                && oldByGauge.Job != pack.Job
                && ByJob.TryGetValue(oldByGauge.Job, out var mappedByOldJob)
                && ReferenceEquals(mappedByOldJob, oldByGauge))
            {
                ByJob.Remove(oldByGauge.Job);
            }

            ByJob[pack.Job] = pack;
            ByGauge[pack.GaugeKind] = pack;
            PublishSnapshotLocked();
        }
    }

    /// <summary>按包 Id 注销职业包，同步清理 ByJob 与 ByGauge 双向索引；返回是否移除了至少一个包。</summary>
    public static bool Unregister(string packId)
    {
        ArgumentNullException.ThrowIfNull(packId);
        lock (Gate)
        {
            var removed = false;
            List<JobId>? jobsToRemove = null;
            foreach (var pair in ByJob)
            {
                if (string.Equals(pair.Value.Id, packId, StringComparison.Ordinal))
                    (jobsToRemove ??= []).Add(pair.Key);
            }

            if (jobsToRemove is not null)
            {
                foreach (var job in jobsToRemove)
                {
                    if (ByJob.Remove(job, out var pack))
                    {
                        removed = true;
                        if (ByGauge.TryGetValue(pack.GaugeKind, out var mapped) && ReferenceEquals(mapped, pack))
                            ByGauge.Remove(pack.GaugeKind);
                    }
                }
            }

            List<JobGaugeKind>? gaugesToRemove = null;
            foreach (var pair in ByGauge)
            {
                if (string.Equals(pair.Value.Id, packId, StringComparison.Ordinal))
                    (gaugesToRemove ??= []).Add(pair.Key);
            }

            if (gaugesToRemove is not null)
            {
                foreach (var kind in gaugesToRemove)
                    removed |= ByGauge.Remove(kind);
            }

            if (removed)
                PublishSnapshotLocked();
            return removed;
        }
    }

    /// <summary>按职业注销职业包，同步清理双向索引；返回是否存在并已移除。</summary>
    public static bool Unregister(JobId job)
    {
        lock (Gate)
        {
            if (!ByJob.Remove(job, out var pack))
                return false;

            if (ByGauge.TryGetValue(pack.GaugeKind, out var mapped) && ReferenceEquals(mapped, pack))
                ByGauge.Remove(pack.GaugeKind);

            PublishSnapshotLocked();
            return true;
        }
    }

    /// <summary>按职业查包（无锁 O(1)）；没注册返回 null。</summary>
    public static IJobPack? For(JobId job) => Volatile.Read(ref _snapshot).For(job);

    /// <summary>判断指定职业是否已注册职业包（无锁 O(1)）。</summary>
    public static bool Has(JobId job) => Volatile.Read(ref _snapshot).For(job) is not null;

    /// <summary>按量谱种类查包（无锁 O(1)）；没注册返回 null。</summary>
    public static IJobPack? ForGauge(JobGaugeKind kind) => Volatile.Read(ref _snapshot).ForGauge(kind);

    /// <summary>清空注册表；仅供测试在用例之间重置。</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            ByJob.Clear();
            ByGauge.Clear();
            Volatile.Write(ref _snapshot, Snapshot.Empty);
        }
    }

    private static void PublishSnapshotLocked()
    {
        if (ByJob.Count == 0 && ByGauge.Count == 0)
        {
            Volatile.Write(ref _snapshot, Snapshot.Empty);
            return;
        }

        var jobTable = new IJobPack?[FastJobTableLength];
        Dictionary<JobId, IJobPack>? jobOverflow = null;
        foreach (var pair in ByJob)
        {
            var index = (uint)pair.Key;
            if (index < FastJobTableLength)
                jobTable[index] = pair.Value;
            else
                (jobOverflow ??= [])[pair.Key] = pair.Value;
        }

        var gaugeTable = new IJobPack?[FastGaugeTableLength];
        Dictionary<JobGaugeKind, IJobPack>? gaugeOverflow = null;
        foreach (var pair in ByGauge)
        {
            var index = (uint)pair.Key;
            if (index < FastGaugeTableLength)
                gaugeTable[index] = pair.Value;
            else
                (gaugeOverflow ??= [])[pair.Key] = pair.Value;
        }

        var unique = new List<IJobPack>(ByJob.Count);
        foreach (var pack in ByJob.Values)
            unique.Add(pack);
        foreach (var pack in ByGauge.Values)
        {
            if (!unique.Contains(pack))
                unique.Add(pack);
        }

        Volatile.Write(ref _snapshot, new Snapshot(jobTable, jobOverflow, gaugeTable, gaugeOverflow, unique.ToArray()));
    }

    // 不可变查询快照：热路径按枚举下标直查数组，零锁、零哈希、零分配。
    private sealed class Snapshot(
        IJobPack?[] byJob,
        Dictionary<JobId, IJobPack>? jobOverflow,
        IJobPack?[] byGauge,
        Dictionary<JobGaugeKind, IJobPack>? gaugeOverflow,
        IJobPack[] all)
    {
        public static readonly Snapshot Empty = new(new IJobPack?[FastJobTableLength], null, new IJobPack?[FastGaugeTableLength], null, []);

        public IReadOnlyList<IJobPack> All => all;

        public IJobPack? For(JobId job)
        {
            var index = (uint)job;
            if (index < (uint)byJob.Length)
                return byJob[index];
            return jobOverflow is not null && jobOverflow.TryGetValue(job, out var pack) ? pack : null;
        }

        public IJobPack? ForGauge(JobGaugeKind kind)
        {
            var index = (uint)kind;
            if (index < (uint)byGauge.Length)
                return byGauge[index];
            return gaugeOverflow is not null && gaugeOverflow.TryGetValue(kind, out var pack) ? pack : null;
        }
    }
}
