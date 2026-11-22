using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;

namespace AEAssist4.TargetSelector;

// 温达斯第三巡行：绝对防御期间排除受保护单位，优先击破没有防护的戈耳狄系统。
[Service(typeof(IDutyTargetRule))]
internal sealed class WindurstAlexanderTargetRule : IDutyTargetRule
{
    internal const uint TerritoryType = 1368;
    internal const uint ContentId = 1117;
    internal const uint AlexanderDataId = 19804;
    internal const uint GordiusSystemDataId = 19805;
    internal const uint AlexanderPerfectDefenseStatusId = 5376;
    internal const uint GordiusPerfectDefenseStatusId = 5377;

    public IReadOnlyCollection<uint> TerritoryIds { get; } = [TerritoryType];

    public int? GetPriority(in CombatFrame frame, in EntitySnapshot candidate)
    {
        if (frame.Header.TerritoryId != TerritoryType
            || frame.Encounter.ContentId is { } content && content != ContentId)
            return 0;

        return candidate.DataId switch
        {
            GordiusSystemDataId => HasDefense(frame, candidate.ObjectId, GordiusPerfectDefenseStatusId) ? null : 1,
            AlexanderDataId => HasDefense(frame, candidate.ObjectId, AlexanderPerfectDefenseStatusId) ? null : 0,
            _ => 0
        };
    }

    private static bool HasDefense(in CombatFrame frame, ulong objectId, uint statusId) =>
        // 两种状态都是无倒计时的效果，剩余时间 0 仍有效；状态移除后本帧索引自然查不到。
        FrameQuery.Status(frame, objectId, statusId) is not null;
}
