using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Di;

namespace AEAssist4.Framework.Services;

// 爆发药解析服务：职业 → 主属性（游戏知识，写死）→ 用户为该属性选的物品 id（读配置）。
[Service(typeof(IPotionItemResolver))]
internal sealed class PotionItemResolver : IPotionItemResolver
{
    private readonly Configuration _configuration;

    public PotionItemResolver(Configuration configuration)
    {
        _configuration = configuration;
    }

    public PotionStat? StatForJob(JobId? job) => job switch
    {
        // 近战与坦克一律看力量；基础职业按它的上位职业算。
        JobId.Gladiator or JobId.Pugilist or JobId.Marauder or JobId.Lancer
            or JobId.Paladin or JobId.Monk or JobId.Warrior or JobId.Dragoon
            or JobId.DarkKnight or JobId.Gunbreaker or JobId.Samurai or JobId.Reaper
            or JobId.Beastmaster => PotionStat.Strength,
        // 远程物理看敏捷。
        JobId.Archer or JobId.Rogue or JobId.Bard or JobId.Ninja
            or JobId.Machinist or JobId.Dancer or JobId.Viper => PotionStat.Dexterity,
        // 法系看智力。
        JobId.Thaumaturge or JobId.Arcanist or JobId.BlackMage or JobId.Summoner
            or JobId.RedMage or JobId.BlueMage or JobId.Pictomancer => PotionStat.Intelligence,
        // 治疗看意力。
        JobId.Conjurer or JobId.WhiteMage or JobId.Scholar or JobId.Astrologian or JobId.Sage => PotionStat.Mind,
        // 能工巧匠与大地使者没有主属性，也不吃爆发药。
        _ => null
    };

    public uint? ResolveForJob(JobId? job)
    {
        if (StatForJob(job) is not { } stat)
            return null;
        // 配置对象可能因外部改写或旧文件缺失而没有 CombatRoutine 段，这里兜一手：
        // 解析跑在每帧采样路径上，不值得为一份坏配置把整帧打崩。
        var choices = _configuration.CombatRoutine?.PotionChoices;
        if (choices is null)
            return null;
        return choices.TryGetValue(stat, out var itemId) && itemId != 0 ? itemId : null;
    }
}
