using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// 框架按职业目录识别爆发与进攻性AoE，所有爆发药也进入同一道门。
internal static class CombatActionToggleGate
{
    public static bool RequiresBurst(in ActionCatalogEntry entry) =>
        entry.StartsBurst || entry.Kind == ActionKind.Potion;

    public static ErrorCode RejectionReason<TFrame>(in TFrame frame, in ActionIntent intent,
        ActionCatalog? catalog, uint? resolvedId = null) where TFrame : ICombatFrame
    {
        if (!frame.BurstDisabled && !frame.AoeDisabled)
            return ErrorCode.None;
        if (frame.BurstDisabled && intent.Kind == ActionKind.Potion)
            return ErrorCode.BurstDisabled;
        if (catalog is not null)
        {
            var entries = catalog.Entries;
            for (var index = 0; index < entries.Count; index++)
            {
                var entry = entries[index];
                if (entry.Key != intent.ActionKey)
                    continue;
                if (frame.BurstDisabled && RequiresBurst(entry))
                    return ErrorCode.BurstDisabled;
                if (frame.AoeDisabled && entry.HasOffensiveAoe(resolvedId
                    ?? (entry.AoeReplacementId == 0 ? null : FrameQuery.Action(frame, entry.Key)?.ResolvedId)))
                    return ErrorCode.AoeDisabled;
                break;
            }
        }
        return ErrorCode.None;
    }
}
