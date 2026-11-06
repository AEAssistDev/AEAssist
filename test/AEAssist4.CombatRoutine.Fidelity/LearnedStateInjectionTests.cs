using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// P0-④ 状态注入验证（方案 b：前缀重放）。
///
/// <para>
/// 世界没有 Clone/Snapshot/Restore，所以"快照续跑"在这里无法直接测。本类测的是它的可替代前提：
/// (1) 同种子、同前缀，两次从零重放得到的世界读数逐位相等；
/// (2) 丢弃一段中断的运行之后，再整条重放，最终伤害日志与 ledger 与"一次跑完"逐位相等——
///     若世界或策略里有跨运行的隐藏可变状态（静态缓存、未清的队列），这里就会红。
/// 注意：(2) 的"续跑"不是状态注入，它只证明"中断不污染后续运行"，不证明"从 t 处续跑等于整条"。
/// </para>
/// </summary>
public sealed class LearnedStateInjectionTests
{
    private const int CutSamples = 6;

    /// <summary>合成 parse：覆盖 DoT、战斗之声、gcd/oGCD 交错与一次队列。同一份输入反复重放必须逐位一致。</summary>
    [Fact]
    public void SameSeedSamePrefixReplaysBitwiseIdentically()
    {
        var parse = SyntheticParse();
        AssertPrefixIdentityAtCuts(parse);
    }

    /// <summary>真实 parse（artifacts 中的第一份 reference 序列）；找不到数据时跳过，不算失败。</summary>
    [Fact]
    public void RealParseSamePrefixReplaysBitwiseIdentically()
    {
        var path = FindRealSequences();
        if (path is null)
            return;
        var parse = FflogsSequenceImporter.ReadSequences(path)[0];
        AssertPrefixIdentityAtCuts(parse);
    }

    /// <summary>
    /// 丢弃中断运行后，整条重放与"一次跑完"逐位相等（伤害日志、ledger、状态时间轴、逐行读数）。
    /// 顺序：先跑完整条得基线 → 对每个切点先跑一次前缀（模拟中断）→ 再跑整条，必须与基线相等。
    /// </summary>
    [Fact]
    public void InterruptedRunDoesNotLeakIntoAFullRerun()
    {
        var parse = SyntheticParse();
        var baseline = PrefixReplayRun.Execute(parse, gcdDurationMs: 2_500);

        foreach (var index in PrefixReplay.CutIndices(parse, CutSamples))
        {
            // 中断：只跑到切点的前缀，结果丢弃。
            _ = PrefixReplayRun.Execute(PrefixReplay.Truncate(parse, index), gcdDurationMs: 2_500);
            // 续跑（以从零重放的形式）：整条再跑一次，必须与基线逐位相等。
            var resumed = PrefixReplayRun.Execute(parse, gcdDurationMs: 2_500);
            Assert.Null(PrefixReplayIdentity.FirstMismatch(baseline, resumed));
        }
    }

    /// <summary>对同一份 parse，在若干切点上比较前缀与整条的历史，以及同前缀两次运行。</summary>
    private static void AssertPrefixIdentityAtCuts(FflogsReferenceSequence parse)
    {
        var gcd = ReferenceCadence.MedianGcd(parse.Actions);
        var full = PrefixReplayRun.Execute(parse, gcd);
        var sorted = PrefixReplay.SortedRows(parse);

        var cuts = PrefixReplay.CutIndices(parse, CutSamples);
        Assert.NotEmpty(cuts);
        foreach (var index in cuts)
        {
            var prefixParse = PrefixReplay.Truncate(parse, index);
            var first = PrefixReplayRun.Execute(prefixParse, gcd);
            var second = PrefixReplayRun.Execute(prefixParse, gcd);

            // 同前缀两次：行读数（含 ActiveSong/Repertoire/SoulVoice）、TotalDamageDealt、DamageLog、StatusTimeline、
            // Attempts、QueuedFires 全部逐位相等。
            Assert.Null(PrefixReplayIdentity.FirstMismatch(first, second));
            Assert.Equal(first.Result.TotalDamageDealt, second.Result.TotalDamageDealt);
            // 探针只记可执行的已映射行，所以读数行数不超过前缀行数；最后一条读数对应切点行。
            Assert.True(first.Rows.Count <= prefixParse.Actions.Count);
            Assert.Equal((uint)sorted[index].Id, first.Rows[^1].ActionId);

            // 前缀对整条：切点之前（严格小于 cutMs）的伤害日志、状态时间轴与逐行读数一致。
            Assert.Null(PrefixReplayIdentity.PrefixMismatch(first, full, sorted[index].T));
        }
    }

    /// <summary>
    /// 合成 parse：gcd 7406/7407（DoT 家族）、oGCD 118（战斗之声）与 101（猛攻之枪），
    /// 中间穿插 oGCD 与一条短间隔 gcd，触发队列与复唱语义。
    /// </summary>
    private static FflogsReferenceSequence SyntheticParse() => Sequence(
        Row(1_000, 7_406, "gcd"),
        Row(1_200, 118, "ogcd"),
        Row(2_000, 7_407, "gcd"),
        Row(2_300, 101, "ogcd"),
        Row(3_000, 7_406, "gcd"),
        Row(3_400, 118, "ogcd"),
        Row(4_200, 7_407, "gcd"),
        Row(4_400, 101, "ogcd"),
        Row(5_000, 7_406, "gcd"),
        Row(5_900, 7_407, "gcd"));

    private static string? FindRealSequences()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "artifacts", "fflogs", "reference", FflogsSequenceImporter.SequencesFileName);
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }

        return null;
    }

    private static FflogsReferenceSequence Sequence(params FflogsReferenceSequence.ActionRow[] rows)
    {
        var duration = 0L;
        foreach (var row in rows)
            duration = Math.Max(duration, row.T + 10_000);

        return new FflogsReferenceSequence
        {
            Rank = 1,
            Player = "Synthetic",
            Server = "Test",
            ReportId = "SYNTHSTATEINJECT",
            FightId = 1,
            BardActorId = 1,
            ADps = 0,
            RDps = 0,
            DurationMs = duration,
            Actions = [.. rows],
        };
    }

    private static FflogsReferenceSequence.ActionRow Row(long t, long id, string kind) => new()
    {
        T = t,
        Id = id,
        Name = string.Empty,
        Kind = kind,
        Mapped = true,
        Target = "boss",
    };
}
