using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P0-④ 只读状态探针：每条已映射施法行提交前记下一份 <see cref="ReplayStateRow"/>。
/// 只调用世界的只读属性，不改任何状态，不影响判定与时序。
/// </summary>
public sealed class ReplayStateProbe : IReplayRowObserver
{
    private readonly List<ReplayStateRow> _rows = [];

    /// <summary>按重放顺序记下的逐行读数。</summary>
    public IReadOnlyList<ReplayStateRow> Rows => _rows;

    /// <summary>记下一行的提交前读数。</summary>
    public void BeforeRow(SimulatedCombatWorld world, FflogsReferenceSequence.ActionRow row)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(row);
        _rows.Add(new ReplayStateRow(
            RowT: row.T,
            WorldMs: world.MonotonicTimeMs,
            ActionId: (uint)row.Id,
            ActiveSong: (int)world.ActiveSong,
            Repertoire: world.Repertoire,
            SoulVoice: world.SoulVoice,
            TotalDamageDealt: world.TotalDamageDealt,
            DamageEvents: world.DamageEvents,
            PartyDamage: world.PartyDamage,
            StatusTimelineCount: world.StatusTimeline.Count,
            QueuedFiresCount: world.QueuedFires.Count,
            PartySupportActive: world.PartySupportActive));
    }
}
