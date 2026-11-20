using System.Globalization;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 以 GCD 为 epoch 的 beam 搜索：每个 epoch 只解决"这一发 GCD 打什么"，歌、爆发与补伤害的 oGCD 走固定节奏层。
///
/// <para>
/// 为什么只搜 GCD 车道：纯 buff（猛者强击、战斗之声、光明神的最终乐章）与开歌单发的边际期望收益都是 0，
/// 它们只在后续的几十条决策上才体现出来。用"眼前这一发的边际收益"去择优，永远不会选它们。
/// 这一点在报告里写成已知边界，而不是假装搜索覆盖了它们。
/// </para>
/// <para>
/// 状态就是模型的可观测资源（歌／诗心／灵魂之声／尾声／DoT 剩余／自身 buff 剩余），转移用
/// <see cref="PriorityModel"/> 的前向一步，评分用"已累计期望伤害 + 期末 DoT 存量"——与目标函数同口径。
/// </para>
/// </summary>
internal sealed class PriorityBeam
{
    // GCD 车道：满级单目标里能打出去的武器技。
    //
    // 辉煌箭（7409）在表里：现在模型的鹰眼 proc 由世界同一份脚本逐发裁决，搜索知道这一发现在有没有 proc，
    // 不再是"只能靠运气的发次"。它的前提（鹰眼 3861 或纷乱箭 128）由动作表声明，`PreconditionsMet` 直接判。
    // 直射（98）不单列：92 级以上它被 7409 顶掉，计划里写 98 在候选域里根本不存在。
    private static readonly uint[] GcdLane =
    [
        16495, 7409, 7406, 7407, 3560, 16496, 25784, 36976, 36977
    ];

    // 开歌与爆发：按循环固定推进，不参与择优（见类注释）。
    private static readonly uint[] SongCycle = [3559, 114, 116];
    private static readonly uint[] BurstCycle = [101, 118, 107, 25785];

    // 有直接伤害的 oGCD：这几发按边际收益逐发择优（最多两层 weave）。
    //
    // 满级只用血雨（110）的替代技心碎箭（36975）：世界在 92 级以上把 110 换掉，候选域里根本没有 110，
    // 计划里写 110 会被整条拒掉——那条路只在"模型以为自己能打"时才存在。
    private static readonly uint[] DamageOgcd = [3558, 36975, 3562, 7404];

    private const int WeaveSlots = 2;
    private const long PitchPerfectWindowMs = 3_000;

    // 铁颚箭的续 DoT 窗口：还剩这么多秒以内才算"值得占一发 GCD"。
    private const long IronJawsRefreshWindowMs = 15_000;

    // 绝峰箭的攒气门槛：灵魂之声到这个数才打（顺手给出爆破箭窗口）。
    private const int ApexSoulVoiceFloor = 80;

    // 战斗只剩这么多毫秒时，绝峰箭不再等 80。
    private const long ApexHoldWindowMs = 30_000;

    private readonly PriorityModelProfile _profile;
    private readonly long _epochMs;
    private readonly int _width;
    private readonly long _startMs;
    private readonly long _endMs;
    private readonly Dictionary<uint, long> _cooldowns = new();
    private readonly Dictionary<uint, ushort> _recastGroups = new();
    private readonly HashSet<uint> _gcdIds = [];
    private readonly SimulatedProcScript? _procScript;
    private readonly IReadOnlyList<long>? _epochs;

    /// <summary>按口径与搜索规模造一次 beam。</summary>
    /// <param name="profile">这场战斗的口径。</param>
    /// <param name="epochMs">一个 epoch 有多长（没给 <paramref name="epochs"/> 时按它切网格）。</param>
    /// <param name="width">beam 宽度。</param>
    /// <param name="startMs">第一次决策的时刻。</param>
    /// <param name="procScript">鹰眼 proc 脚本（与回放侧同一份）。</param>
    /// <param name="epochs">显式 epoch 时刻表（世界时钟）：给了就按这些时刻切，不再用固定网格。</param>
    public PriorityBeam(
        PriorityModelProfile profile,
        long epochMs,
        int width,
        long startMs = 0,
        SimulatedProcScript? procScript = null,
        IReadOnlyList<long>? epochs = null)
    {
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(epochMs);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        _epochMs = epochMs;
        _width = width;
        _startMs = Math.Max(0, startMs);
        _endMs = profile.FightEndMs;
        _procScript = procScript;
        _epochs = epochs;

        foreach (var spec in BardActionTable.Actions)
        {
            var charges = Math.Max(1, (int)spec.Charges);
            _cooldowns[spec.ActionId] = Math.Max(1L, (long)MathF.Round(spec.RecastMs / charges));
            if (spec.RecastGroup is { } group)
                _recastGroups[spec.ActionId] = group;
            if (spec.Kind == SimulatedActionKind.Gcd)
                _gcdIds.Add(spec.ActionId);
        }
    }

    /// <summary>
    /// 跑到战斗结束，返回最优 GCD 计划与模型口径的预测总额。
    ///
    /// <para>
    /// 预测总额来自把选出来的计划**在干净模型上从头重放一遍**：beam 的节点为了省内存不记逐事件账，
    /// 报告要的账必须在完整的一遍里重新算。
    /// </para>
    /// </summary>
    public PriorityBeamResult Solve()
    {
        var root = new Node(new PriorityModel(_profile) { ProcScript = _procScript }, [], [], 0);
        var nodes = new List<Node>(_width) { root };
        var epochs = 0;
        var branches = 0;

        if (_epochs is { Count: > 0 } world)
        {
            // 世界时钟：epoch 就是基线那次真实 GCD 的时刻，每个 epoch 的长度是到下一发 GCD 的距离。
            // 这样计划里的时刻与回放时策略被问到的时刻天然对齐，不会出现"整表都比真实 GCD 早半拍"。
            for (var index = 0; index < world.Count; index++)
            {
                var atMs = world[index];
                if (atMs >= _endMs)
                    break;
                var nextAtMs = index + 1 < world.Count ? Math.Min(world[index + 1], _endMs) : _endMs;
                var expanded = new List<Node>(nodes.Count * GcdLane.Length);
                for (var node = 0; node < nodes.Count; node++)
                    Expand(nodes[node], atMs, nextAtMs, epochs, expanded);
                branches += expanded.Count;
                nodes = Prune(expanded);
                epochs++;
            }
        }
        else
        {
            for (var atMs = _startMs; atMs < _endMs; atMs += _epochMs)
            {
                var nextAtMs = Math.Min(atMs + _epochMs, _endMs);
                var expanded = new List<Node>(nodes.Count * GcdLane.Length);
                for (var index = 0; index < nodes.Count; index++)
                    Expand(nodes[index], atMs, nextAtMs, epochs, expanded);

                branches += expanded.Count;
                nodes = Prune(expanded);
                epochs++;
            }
        }

        var best = nodes[0];
        var replay = Replay(best.Plan);
        var fight = replay.TotalExpectedDamage;

        // 期末存量是总额里的子集（模型已经推进到战斗结束把那段跳伤结进总额了），
        // 只当诊断量报出去，不能再加一次——加一次就是同一批 DoT 跳伤记两遍。
        var stock = replay.RemainingDotExpectedDamage;

        return new PriorityBeamResult(
            fight,
            fight,
            stock,
            best.Plan,
            BuildStateTable(best.Plan),
            _width,
            epochs,
            branches);
    }

    // 状态索引用表：把最优计划**重放一遍**，对轨迹上出现过的每个桶建一行完整的 GCD 优先级。
    //
    // 一行分两段：① 轨迹在这个桶里**实际选过**的动作，按次数降序（求解器自己的投票）；
    // ② 轨迹没选过、但模型认为还值得打的其余车道动作，按模型边际期望降序。
    // 只留 ① 的话表太窄（回放里这些动作一旦不可选，整格就用不上）；只留 ② 的话会把求解器的证据丢掉。
    // 排序用的全是模型自己的边际量（这一发多出的期望伤害 + 期末 DoT 存量的变化），不掺贪心收益。
    private PriorityStateTable BuildStateTable(IReadOnlyList<PriorityBeamDecision> plan)
    {
        var table = new PriorityStateTable();
        var model = new PriorityModel(_profile) { ProcScript = _procScript };
        var tally = new Dictionary<PriorityStateBucket, Dictionary<uint, int>>();
        var suffix = new Dictionary<PriorityStateBucket, List<PriorityStateEntry>>();

        for (var index = 0; index < plan.Count; index++)
        {
            var decision = plan[index];
            model.GrantSongProcs(decision.AtMs);

            var bucket = BucketOf(model);
            if (!tally.TryGetValue(bucket, out var votes))
            {
                votes = [];
                tally[bucket] = votes;
                var horizon = index + 1 < plan.Count ? plan[index + 1].AtMs : _endMs;
                suffix[bucket] = RankGcd(bucket, model, decision.AtMs, horizon);
                table.SetRanking(bucket, false, RankOgcd(bucket, model, decision.AtMs));
            }

            if (_gcdIds.Contains(decision.ActionId))
                votes[decision.ActionId] = votes.GetValueOrDefault(decision.ActionId) + 1;

            model.Step(new PriorityModelStep(decision.AtMs, decision.ActionId));
        }

        foreach (var (bucket, votes) in tally)
        {
            var entries = new List<PriorityStateEntry>(GcdLane.Length);
            var seen = new HashSet<uint>();

            foreach (var (actionId, count) in votes.OrderByDescending(static pair => pair.Value)
                         .ThenBy(static pair => pair.Key))
            {
                entries.Add(new PriorityStateEntry(bucket, true, actionId, KeyOf(actionId), count));
                seen.Add(actionId);
            }

            foreach (var entry in suffix[bucket])
            {
                if (seen.Add(entry.ActionId))
                    entries.Add(entry with { Count = 0 });
            }

            table.SetRanking(bucket, true, entries);
        }

        return table;
    }

    // 一个桶里的 oGCD 优先级：同样逐发问模型边际期望（只排有直接伤害的那几条，增益类走爆发与歌的固定节奏）。
    private List<PriorityStateEntry> RankOgcd(PriorityStateBucket bucket, PriorityModel model, long atMs)
    {
        var scored = new List<(uint ActionId, string Key, double Score)>(DamageOgcd.Length);

        for (var index = 0; index < DamageOgcd.Length; index++)
        {
            var actionId = DamageOgcd[index];

            // 同 GCD 车道：行要排满，不看建行那一刻的前提（绝峰箭的诗心档、共鸣箭的 3862 都是瞬时的状态）。
            var probe = model.Fork();
            probe.Step(new PriorityModelStep(atMs, actionId));
            scored.Add((actionId, KeyOf(actionId), probe.TotalAccumulated - model.TotalAccumulated));
        }

        scored.Sort(static (left, right) => right.Score.CompareTo(left.Score));
        var entries = new List<PriorityStateEntry>(scored.Count);
        for (var index = 0; index < scored.Count; index++)
        {
            entries.Add(new PriorityStateEntry(
                bucket,
                false,
                scored[index].ActionId,
                scored[index].Key,
                scored.Count - index));
        }

        return entries;
    }

    // 一个桶里的 GCD 优先级：逐发问模型"现在打它能多出多少期望伤害"。
    private List<PriorityStateEntry> RankGcd(PriorityStateBucket bucket, PriorityModel model, long atMs, long horizon)
    {
        var scored = new List<(uint ActionId, string Key, double Score)>(GcdLane.Length);
        var baseStock = model.DotStockAtCurrent(horizon);

        for (var index = 0; index < GcdLane.Length; index++)
        {
            var actionId = GcdLane[index];

            // 不过滤前提：行要在**每条车道动作**上都排满，否则"建行那一刻前提不成立的动作"（爆破箭要 2692、
            // 共鸣箭要 3862）会从这个桶里永久消失，回放里即使条件满足也永远轮不到它。合法性由世界判。
            var probe = model.Fork();
            probe.Step(new PriorityModelStep(atMs, actionId));
            var score = probe.TotalAccumulated - model.TotalAccumulated
                + (probe.DotStockAtCurrent(horizon) - baseStock);
            scored.Add((actionId, KeyOf(actionId), score));
        }

        scored.Sort(static (left, right) => right.Score.CompareTo(left.Score));
        var entries = new List<PriorityStateEntry>(scored.Count);
        for (var index = 0; index < scored.Count; index++)
        {
            entries.Add(new PriorityStateEntry(
                bucket,
                true,
                scored[index].ActionId,
                scored[index].Key,
                scored.Count - index));
        }

        return entries;
    }

    // 一个 epoch 的全部分支：开歌（若断歌）→ 爆发 → 这一发 GCD → 补伤害 oGCD。
    private void Expand(Node node, long atMs, long nextAtMs, int epoch, List<Node> output)
    {
        for (var index = 0; index < GcdLane.Length; index++)
        {
            var gcd = GcdLane[index];
            var branch = node.Fork();

            branch.Model.GrantSongProcs(atMs);
            SingIfIdle(branch, atMs, epoch);
            FireBursts(branch, atMs, epoch);

            if (!branch.Model.PreconditionsMet(gcd))
                continue;

            // 铁颚箭只续已有 DoT：还剩很多秒的时候续它等于白扔一发 220 威力的 GCD，
            // 所以只在"快到期（≤ 15 秒）或已经断了"时才让搜索考虑它。这是规划规则，不是模型的一部分。
            if (gcd == 7406 && branch.Model.StatusRemainingAt(1200) > IronJawsRefreshWindowMs)
                continue;
            if (gcd == 7407 && branch.Model.StatusRemainingAt(1201) > IronJawsRefreshWindowMs)
                continue;
            if (gcd == 3560 && !IronJawsWorthwhile(branch.Model, atMs))
                continue;

            // 绝峰箭攒到 80 以上再打：那样才顺手给出爆破箭的 10 秒窗口（模型里那条条件是 ≥ 80）。
            // 战斗只剩最后 30 秒时不再等，20 以上就打掉。
            if (gcd == 16496
                && branch.Model.GaugeState.SoulVoice < ApexSoulVoiceFloor
                && _endMs - atMs > ApexHoldWindowMs)
                continue;

            var bucket = BucketOf(branch.Model);
            branch.Model.Step(new PriorityModelStep(atMs, gcd));
            branch.Plan.Add(new PriorityBeamDecision(epoch, atMs, gcd, KeyOf(gcd), bucket, true));

            Weave(branch, atMs, epoch);

            branch.Score = branch.Model.TotalAccumulated + branch.Model.DotStockAtCurrent(nextAtMs);
            output.Add(branch);
        }
    }

    // 断歌就按 米诺斯 → 玛巴斯 → 阿帕 的循环补一首。
    //
    // 歌的收益全在后续的 proc 与 1 % 增伤上：求解按"每跳必给"前推（见 `PriorityModel.GrantSongProcs`），
    // 回放时再按真实量谱把决策过一遍。
    private void SingIfIdle(Node node, long atMs, int epoch)
    {
        if (node.Model.GaugeState.ActiveSong != 0)
            return;

        for (var offset = 0; offset < SongCycle.Length; offset++)
        {
            var song = SongCycle[(node.NextSong + offset) % SongCycle.Length];
            if (!IsReady(node, song, atMs))
                continue;
            if (!node.Model.PreconditionsMet(song))
                continue;

            var songBucket = BucketOf(node.Model);
            node.Model.Step(new PriorityModelStep(atMs, song));
            node.ReadyAt[song] = atMs + CooldownOf(song);
            node.NextSong = (node.NextSong + offset + 1) % SongCycle.Length;
            node.Plan.Add(new PriorityBeamDecision(
                epoch, atMs, song, KeyOf(song), songBucket, _gcdIds.Contains(song)));
            return;
        }
    }

    // 爆发按固定顺序在同一时刻一起交：先猛者强击与战斗之声（给这一发 GCD 吃上增伤），
    // 再弹幕（给辉煌箭铺路），最后光明神的最终乐章（要三个尾声齐）。
    private void FireBursts(Node node, long atMs, int epoch)
    {
        for (var index = 0; index < BurstCycle.Length; index++)
        {
            var burst = BurstCycle[index];
            if (!IsReady(node, burst, atMs))
                continue;
            if (!node.Model.PreconditionsMet(burst))
                continue;
            if (burst == 25785 && node.Model.GaugeState.CodaCount < 3)
                continue;

            Apply(node, burst, atMs, epoch);
        }
    }

    // 有直接伤害的 oGCD 逐发择优：问模型"打这一发能多多少期望伤害"，取最大者，最多打两层。
    //
    // 绝峰箭单独一条规则：它按诗心档位给 100／220／360，四层诗心一次打空，
    // 所以攒到三层（或歌只剩三秒、再不打就浪费）才打。
    private void Weave(Node node, long atMs, int epoch)
    {
        for (var slot = 0; slot < WeaveSlots; slot++)
        {
            var best = 0u;
            var bestGain = 0d;

            for (var index = 0; index < DamageOgcd.Length; index++)
            {
                var actionId = DamageOgcd[index];
                if (!IsReady(node, actionId, atMs))
                    continue;
                if (!node.Model.PreconditionsMet(actionId))
                    continue;
                if (actionId == 7404 && !PitchPerfectWorthwhile(node, atMs))
                    continue;

                var probe = node.Model.Fork();
                probe.Step(new PriorityModelStep(atMs, actionId));
                var gain = probe.TotalAccumulated - node.Model.TotalAccumulated;
                if (gain > bestGain)
                {
                    bestGain = gain;
                    best = actionId;
                }
            }

            if (best == 0)
                return;

            Apply(node, best, atMs, epoch);
        }
    }

    // 铁颚箭的规划规则：两条 DoT 里还有一条剩得比阈值多，就先不续（续它不会多出任何一跳）。
    private static bool IronJawsWorthwhile(PriorityModel model, long atMs)
    {
        _ = atMs;
        var caustic = model.StatusRemainingAt(1200);
        var storm = model.StatusRemainingAt(1201);
        return caustic <= IronJawsRefreshWindowMs || storm <= IronJawsRefreshWindowMs;
    }

    // 诗心三层（360 威力）时打最划算；歌要到点、手里还有诗心时也不再等。
    private static bool PitchPerfectWorthwhile(Node node, long atMs)
    {
        var gauge = node.Model.GaugeState;
        if (gauge.Repertoire >= 3)
            return true;
        return gauge.Repertoire >= 1 && node.Model.SongRemainingAt(atMs) <= PitchPerfectWindowMs;
    }

    // 计划里的 oGCD 用"现在就能打就打"的节奏落：这些动作没有跨决策的机会成本（冷却与增伤都在模型里）。
    //
    // 复唱组共享：血雨/死亡箭雨/心碎箭共用一个充能池（组 9），放掉一发整组都要重新等，
    // 否则搜索会以为同一刻能连打两发同组技——回放里第二发根本不是候选。
    private void Apply(Node node, uint actionId, long atMs, int epoch)
    {
        var bucket = BucketOf(node.Model);
        node.Model.Step(new PriorityModelStep(atMs, actionId));
        var readyAt = atMs + CooldownOf(actionId);
        node.ReadyAt[actionId] = readyAt;
        if (_recastGroups.TryGetValue(actionId, out var group))
        {
            foreach (var pair in _recastGroups)
            {
                if (pair.Value == group)
                    node.ReadyAt[pair.Key] = readyAt;
            }
        }

        node.Plan.Add(new PriorityBeamDecision(
            epoch, atMs, actionId, KeyOf(actionId), bucket, _gcdIds.Contains(actionId)));
    }

    // 决策那一刻的可观测状态桶：量谱 + proc + DoT 健康度。模型与投影状态读的是同一组事实，桶才对得上。
    private static PriorityStateBucket BucketOf(PriorityModel model)
    {
        var gauge = model.GaugeState;
        var proc = model.OwnsStatus(3861) || model.OwnsStatus(128);
        var dotTier = PriorityStateBucket.DotTierOf(
            model.StatusRemainingAt(1200),
            model.StatusRemainingAt(1201));
        return PriorityStateBucket.From((BardSong)gauge.ActiveSong, gauge.SoulVoice, gauge.Repertoire, proc, dotTier);
    }

    // 粗剪枝：按分数降序取前 width 条。`OrderByDescending` 是稳定排序，
    // 同分时保留"先展开的那条"，所以整次求解对输入完全确定。
    private List<Node> Prune(List<Node> expanded)
    {
        if (expanded.Count <= _width)
            return expanded;

        expanded.Sort(static (left, right) => right.Score.CompareTo(left.Score));
        return expanded.GetRange(0, _width);
    }

    // 把选出来的计划在干净模型上重放一遍，拿逐事件账与终局数字。
    private PriorityModelResult Replay(List<PriorityBeamDecision> plan)
    {
        var model = new PriorityModel(_profile) { ProcScript = _procScript };
        for (var index = 0; index < plan.Count; index++)
        {
            var decision = plan[index];
            model.GrantSongProcs(decision.AtMs);
            model.Step(new PriorityModelStep(decision.AtMs, decision.ActionId));
        }

        return model.Snapshot(_endMs);
    }

    private static bool IsReady(Node node, uint actionId, long atMs) =>
        !node.ReadyAt.TryGetValue(actionId, out var readyAt) || readyAt <= atMs;

    private long CooldownOf(uint actionId) =>
        _cooldowns.TryGetValue(actionId, out var cooldown) ? cooldown : 0;

    private static string KeyOf(uint actionId) =>
        BardActionTable.TryGetBardActionKey(actionId, out var key)
            ? key
            : actionId.ToString(CultureInfo.InvariantCulture);

    // beam 的一个节点：一份模型状态 + 这条路径的决策表 + 还没转好的冷却 + 下一首该唱的歌。
    private sealed class Node
    {
        public Node(
            PriorityModel model,
            List<PriorityBeamDecision> plan,
            Dictionary<uint, long> readyAt,
            int nextSong)
        {
            Model = model;
            Plan = plan;
            ReadyAt = readyAt;
            NextSong = nextSong;
        }

        public PriorityModel Model { get; }

        public List<PriorityBeamDecision> Plan { get; }

        public Dictionary<uint, long> ReadyAt { get; }

        public int NextSong { get; set; }

        public double Score { get; set; }

        public Node Fork() => new(
            Model.Fork(),
            new List<PriorityBeamDecision>(Plan),
            new Dictionary<uint, long>(ReadyAt),
            NextSong);
    }
}
