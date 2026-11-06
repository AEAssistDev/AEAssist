using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>R 读数的逐行观察器：在每条已执行行提交前只读地记下资源、DoT 剩余与团辅状态（不改世界）。</summary>
public sealed class RReadRowRecorder : IReplayRowObserver
{
    /// <summary>放血（Bloodletter）规范技能 id；117 / 36975 与它共享复唱组 9 的层数。</summary>
    public const uint BloodletterId = 110;

    // 充能恢复时间的上限裁剪，防止世界的"不可用"哨兵值溢出 long。
    private const double MaxReadMs = 1_000_000_000d;

    private readonly List<RReadRowSample> _samples = [];

    /// <summary>按重放顺序记下的样本。</summary>
    public IReadOnlyList<RReadRowSample> Samples => _samples;

    /// <summary>记下一行的提交前读数。</summary>
    public void BeforeRow(SimulatedCombatWorld world, FflogsReferenceSequence.ActionRow row)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(row);
        var mainTarget = (uint)TrainingWorld.MainTargetObjectId;
        var caustic = world.TryGetStatus(BardStatusIds.CausticBite, mainTarget, out var causticRemaining);
        var stormbite = world.TryGetStatus(BardStatusIds.Stormbite, mainTarget, out var stormbiteRemaining);
        var gauge = ReadBard(world);

        _samples.Add(new RReadRowSample
        {
            RowT = row.T,
            WorldMs = world.MonotonicTimeMs,
            ActionId = (uint)row.Id,
            IsGcd = row.Kind == "gcd",
            Charges = (int)world.CurrentCharges(BloodletterId),
            MaxCharges = world.MaxCharges(BloodletterId),
            NextChargeMs = (long)Math.Clamp(Math.Ceiling(world.GetNextChargeMs(BloodletterId)), 0d, MaxReadMs),
            PerChargeMs = (long)Math.Clamp(world.GetRecastTime(BloodletterId).TotalMilliseconds, 0d, MaxReadMs),
            SoulVoice = gauge is { } g ? (int)g.SoulVoice : null,
            Repertoire = gauge is { } r ? (int)r.Repertoire : null,
            CodaCount = gauge is { } c ? CountCodas(c) : null,
            Codas = gauge is { } k ? CodaNames(k) : null,
            Song = gauge is { } s ? s.ActiveSong.ToString() : null,
            SupportActive = world.PartySupportActive,
            CausticPresent = caustic,
            CausticRemainingMs = caustic ? Math.Max(0L, causticRemaining) : 0L,
            StormbitePresent = stormbite,
            StormbiteRemainingMs = stormbite ? Math.Max(0L, stormbiteRemaining) : 0L,
        });
    }

    // 诗人量谱：读不到（非诗人或无模型）返回 null，由调用方标成 unread。
    private static BardGauge? ReadBard(SimulatedCombatWorld world) =>
        world.TryReadGauge(out var payload) ? payload.Bard : null;

    // 三个尾声槽里非 None 的种类数（派生量，与 BardGaugeModel.CodaCountOf 同口径）。
    private static int CountCodas(BardGauge gauge)
    {
        var count = 0;
        if (gauge.Coda1 != BardCoda.None) count++;
        if (gauge.Coda2 != BardCoda.None) count++;
        if (gauge.Coda3 != BardCoda.None) count++;
        return count;
    }

    // 尾声种类名，按槽位顺序，逗号分隔；无则空串。
    private static string CodaNames(BardGauge gauge)
    {
        var names = new List<string>(3);
        foreach (var coda in new[] { gauge.Coda1, gauge.Coda2, gauge.Coda3 })
        {
            if (coda != BardCoda.None)
                names.Add(coda.ToString());
        }

        return string.Join(',', names);
    }
}

