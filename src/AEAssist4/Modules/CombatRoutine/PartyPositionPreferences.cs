using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;

namespace AEAssist4.CombatRoutine;

// 队伍位置偏好：按当前职业给出默认位置，用户选择优先；供宿主设置、快捷面板与时间轴读取。
internal static class PartyPositionPreferences
{
    // 设置面板与快捷面板里可选的位置（顺序固定，不含 None）。
    internal static readonly PartyPosition[] Options =
    [
        PartyPosition.MT,
        PartyPosition.ST,
        PartyPosition.H1,
        PartyPosition.H2,
        PartyPosition.D1,
        PartyPosition.D2,
        PartyPosition.D3,
        PartyPosition.D4,
    ];

    // 是否是用户可选的八个位置之一。
    internal static bool IsSelectable(PartyPosition position)
        => position is >= PartyPosition.MT and <= PartyPosition.D4;

    // 职业默认位置：坦克按主坦、纯治疗/盾治疗分开、近战/远敏/法系各自给一个默认标记。
    internal static PartyPosition DefaultFor(JobId? job) => job switch
    {
        JobId.Paladin or JobId.Warrior or JobId.DarkKnight or JobId.Gunbreaker
            or JobId.Gladiator or JobId.Marauder => PartyPosition.MT,
        JobId.WhiteMage or JobId.Astrologian or JobId.Conjurer => PartyPosition.H1,
        JobId.Scholar or JobId.Sage => PartyPosition.H2,
        JobId.Monk or JobId.Dragoon or JobId.Ninja or JobId.Samurai or JobId.Reaper or JobId.Viper
            or JobId.Pugilist or JobId.Lancer or JobId.Rogue => PartyPosition.D1,
        JobId.Bard or JobId.Machinist or JobId.Dancer or JobId.Archer => PartyPosition.D3,
        JobId.BlackMage or JobId.Summoner or JobId.RedMage or JobId.Pictomancer
            or JobId.Thaumaturge => PartyPosition.D4,
        _ => PartyPosition.None,
    };

    // 解析当前职业的有效位置：用户偏好优先，缺失或值无效时回退职业默认。
    internal static PartyPosition Resolve(CombatRoutineSettings? settings, JobId? job)
    {
        if (job is not { } id)
            return PartyPosition.None;

        if (settings?.PartyPositionByJob is { } configured
            && configured.TryGetValue(id, out var preferred)
            && IsSelectable(preferred))
        {
            return preferred;
        }

        return DefaultFor(id);
    }

    // 写入某职业的用户偏好；None 或无效值表示清除偏好、回退职业默认。返回是否发生变更。
    internal static bool Set(CombatRoutineSettings settings, JobId job, PartyPosition position)
    {
        var byJob = settings.PartyPositionByJob ??= new();
        if (!IsSelectable(position))
            return byJob.Remove(job);

        if (byJob.TryGetValue(job, out var existing) && existing == position)
            return false;

        byJob[job] = position;
        return true;
    }

    // 位置对应的界面文案键。
    internal static string LocKey(PartyPosition position) => position switch
    {
        PartyPosition.MT => "combat.party_position.mt", // MT
        PartyPosition.ST => "combat.party_position.st", // ST
        PartyPosition.H1 => "combat.party_position.h1", // H1
        PartyPosition.H2 => "combat.party_position.h2", // H2
        PartyPosition.D1 => "combat.party_position.d1", // D1
        PartyPosition.D2 => "combat.party_position.d2", // D2
        PartyPosition.D3 => "combat.party_position.d3", // D3
        PartyPosition.D4 => "combat.party_position.d4", // D4
        _ => "combat.party_position.none", // 未设置
    };

    // 位置显示文本。
    internal static string Label(PartyPosition position) => App.Loc(LocKey(position));
}
