using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Framework.MemApi;

// 把当前职业的量谱装成帧上的闭合载荷。
//
// **为什么要单独一个纯函数**：真实采样器 `MemApiCombatFrameSnapshotSource` 依赖 `IObjectTable` / `IJobGauges`
// 等 Dalamud 接口，在测试工程里构造不出来（本仓的 mock 层在 `ICombatFrameSnapshotSource` 那一层）。
// 而"按职业分发"恰好是这块里唯一带分支的逻辑，做成只依赖两个接口的静态纯函数之后，
// 22 条路径就能用假 `IMemApiJobGauge` 全部走一遍。
//
// **一帧只装一个职业**：有量谱分区的职业各走一个分支，其余（基础职业、能工采集匠、青魔法师）返回 false。
// 返回 false 时帧上的量谱缺失，但**帧照发**——量谱只是帧的一项事实，读不到不等于整帧不可信。
internal static class JobGaugeMapping
{
    // 载荷结构版本。加职业槽位不改已有槽位的结构语义，所以它固定为 1（理由见 JobGaugePayload 的说明）。
    public const int PayloadSchemaVersion = 1;

    /// <summary>按当前职业读那唯一一份量谱并装成载荷；该职业没有量谱分区或读取失败时返回 false。</summary>
    public static bool TryBuild(JobId job, IMemApiJobGauge source, out JobGaugePayload payload)
    {
        payload = default;
        if (source is null) return false;

        try
        {
            return TryBuildCore(job, source, out payload);
        }
        catch
        {
            // 来源抛错（量谱类型在当前客户端不存在、职业刚切换导致缓存里那个对象还没建起来）时，
            // 这一帧就是"没有量谱"。异常不能往上抛：发布器遇到异常是整帧跳过，那会把别的分区一起丢掉。
            payload = default;
            return false;
        }
    }

    private static bool TryBuildCore(JobId job, IMemApiJobGauge source, out JobGaugePayload payload)
    {
        switch (job)
        {
            case JobId.Paladin:
                payload = new(JobGaugeKind.Paladin, PayloadSchemaVersion, null) { Paladin = source.Paladin };
                return true;
            case JobId.Warrior:
                payload = new(JobGaugeKind.Warrior, PayloadSchemaVersion, null) { Warrior = source.Warrior };
                return true;
            case JobId.DarkKnight:
                payload = new(JobGaugeKind.DarkKnight, PayloadSchemaVersion, null) { DarkKnight = source.DarkKnight };
                return true;
            case JobId.Gunbreaker:
                payload = new(JobGaugeKind.Gunbreaker, PayloadSchemaVersion, null) { Gunbreaker = source.Gunbreaker };
                return true;
            case JobId.Monk:
                payload = new(JobGaugeKind.Monk, PayloadSchemaVersion, null) { Monk = source.Monk };
                return true;
            case JobId.Dragoon:
                payload = new(JobGaugeKind.Dragoon, PayloadSchemaVersion, null) { Dragoon = source.Dragoon };
                return true;
            case JobId.Ninja:
                payload = new(JobGaugeKind.Ninja, PayloadSchemaVersion, null) { Ninja = source.Ninja };
                return true;
            case JobId.Samurai:
                payload = new(JobGaugeKind.Samurai, PayloadSchemaVersion, null) { Samurai = source.Samurai };
                return true;
            case JobId.Reaper:
                payload = new(JobGaugeKind.Reaper, PayloadSchemaVersion, null) { Reaper = source.Reaper };
                return true;
            case JobId.Viper:
                payload = new(JobGaugeKind.Viper, PayloadSchemaVersion, null) { Viper = source.Viper };
                return true;
            case JobId.Bard:
                payload = new(JobGaugeKind.Bard, PayloadSchemaVersion, source.Bard);
                return true;
            case JobId.Machinist:
                payload = new(JobGaugeKind.Machinist, PayloadSchemaVersion, null) { Machinist = source.Machinist };
                return true;
            case JobId.Dancer:
                payload = new(JobGaugeKind.Dancer, PayloadSchemaVersion, null) { Dancer = source.Dancer };
                return true;
            case JobId.BlackMage:
                payload = new(JobGaugeKind.BlackMage, PayloadSchemaVersion, null) { BlackMage = source.BlackMage };
                return true;
            case JobId.Summoner:
                payload = new(JobGaugeKind.Summoner, PayloadSchemaVersion, null) { Summoner = source.Summoner };
                return true;
            case JobId.RedMage:
                payload = new(JobGaugeKind.RedMage, PayloadSchemaVersion, null) { RedMage = source.RedMage };
                return true;
            case JobId.WhiteMage:
                payload = new(JobGaugeKind.WhiteMage, PayloadSchemaVersion, null) { WhiteMage = source.WhiteMage };
                return true;
            case JobId.Scholar:
                payload = new(JobGaugeKind.Scholar, PayloadSchemaVersion, null) { Scholar = source.Scholar };
                return true;
            case JobId.Astrologian:
                payload = new(JobGaugeKind.Astrologian, PayloadSchemaVersion, null) { Astrologian = source.Astrologian };
                return true;
            case JobId.Sage:
                payload = new(JobGaugeKind.Sage, PayloadSchemaVersion, null) { Sage = source.Sage };
                return true;
            case JobId.Pictomancer:
                payload = new(JobGaugeKind.Pictomancer, PayloadSchemaVersion, null) { Pictomancer = source.Pictomancer };
                return true;
            default:
                // 基础职业（剑术师/秘术师…）、能工采集匠、以及青魔法师都没有量谱分区。
                // 青魔在游戏侧根本没有这个分区，不是"还没做"——见 JobGaugeKind.BlueMage 的说明。
                payload = default;
                return false;
        }
    }
}
