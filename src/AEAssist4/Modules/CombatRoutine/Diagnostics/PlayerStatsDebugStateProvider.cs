using System.Text.Json.Nodes;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Diagnostics;
using AEAssist4.Framework.MemApi;
using AEAssist4.JobPack;

namespace AEAssist4.CombatRoutine;

// 玩家速度与 GCD 的调试投影。
//
// 存在的理由：`state`/`window` 里的 GCD 是调度器算窗口用的读数，答不了"这个 GCD 为什么是 2415ms"。
// 真机上 GCD 由技能速度缩短，而 `world-probe` 只能告诉我们"GCD 是 2415"；这个 section 把**输入**
// （`PlayerState.Attributes[45/46]`）和**游戏自己算出的结果**（`GetGCDDurationMs`/`GetRemainingGCDMs`）
// 放在同一段里，才能用一次 `/query?path=stats` 把"2500 基准 → 速度 → 实际 GCD"这条链对上。
//
// 它**不计算**公式：真机上的权威值是游戏复唱组返回的那个时长；自己再写一份公式只会在版本/等级
// 边界上和游戏打架。等真机读数攒够、确认哪个公式成立，再决定要不要加一个标注为"推算"的字段。
[Service(typeof(IDebugStateProvider))]
internal sealed class PlayerStatsDebugStateProvider(IMemApiAction actions, ICombatRoutineService? service = null) : IDebugStateProvider
{
    private const string StatsSection = "stats";

    // 0 技能速度下的基准 GCD；真机上的实际值由游戏按速度缩短。
    private const int BaseGcdMs = 2500;

    public IReadOnlyList<DebugSectionInfo> Sections { get; } =
    [
        new(StatsSection, "Player skill/spell speed from PlayerState.Attributes, plus the game's GCD duration/remaining against the 2500ms base.")
    ];

    public bool Project(string section, JsonObject target, DebugProjectionLimits limits)
    {
        if (section != StatsSection)
            return false;

        target["skillSpeed"] = actions.SkillSpeed is { } skillSpeed ? JsonValue.Create(skillSpeed) : null;
        target["spellSpeed"] = actions.SpellSpeed is { } spellSpeed ? JsonValue.Create(spellSpeed) : null;
        // 伤害判定的三个面板属性（`PlayerState.Attributes[27/22/44]`）。模拟器用 `--crit/--dh/--det`
        // 把这三个数喂进模拟世界，换算与效果由那边的 `SimulatedCombatStats` 负责（这里只报输入）。
        target["criticalHit"] = actions.CriticalHit is { } criticalHit ? JsonValue.Create(criticalHit) : null;
        target["directHit"] = actions.DirectHit is { } directHit ? JsonValue.Create(directHit) : null;
        target["determination"] = actions.Determination is { } determination ? JsonValue.Create(determination) : null;

        // 战歌与诗心：4%/层的 GCD 加速只属于**军神的赞美歌**（真机观测：放浪神段 GCD 仍是
        // 2410ms，诗心是 Pitch Perfect 的档数；贤者段诗心不显示层数，效果是即时减碎心箭复唱）。
        //
        // 字段名与"怎么从量谱写出来"是职业内容知识，归包：宿主只遍历包给的字段并调用 `Read`。
        // 无包（例如尚未打开 ACR）时不加这些键——面板自然缺项，而不是显示一个假 0。
        if (service?.Snapshot.LastFrame.JobGauge is { } gauge
            && JobPackRegistry.ForGauge(gauge.Kind) is { } pack)
        {
            foreach (var field in pack.Client.StatsDebugFields)
                target[field.Key] = ToNode(field.Read(gauge));
        }

        var duration = actions.GetGCDDurationMs();
        var remaining = actions.GetRemainingGCDMs();
        target["gcdBaseMs"] = BaseGcdMs;
        target["gcdDurationMs"] = JsonValue.Create(duration);
        target["gcdRemainingMs"] = JsonValue.Create(remaining);
        // 减少量只在拿到有效时长时才有意义；0（读不到）不能算成"减少了 2500ms"。
        target["gcdReductionMs"] = duration > 0 ? JsonValue.Create(BaseGcdMs - duration) : null;
        return true;
    }

    // 包的 `Read` 返回 object?（byte/float/string/…）。显式分派保持 JSON 类型与旧实现一致：
    // 数字仍是数字、字符串仍是字符串，不让反序列化端看到 "4" 这样的字符串。
    private static JsonNode? ToNode(object? value) => value switch
    {
        null => null,
        string text => JsonValue.Create(text),
        bool flag => JsonValue.Create(flag),
        byte number => JsonValue.Create(number),
        sbyte number => JsonValue.Create(number),
        short number => JsonValue.Create(number),
        ushort number => JsonValue.Create(number),
        int number => JsonValue.Create(number),
        uint number => JsonValue.Create(number),
        long number => JsonValue.Create(number),
        ulong number => JsonValue.Create(number),
        float number => JsonValue.Create(number),
        double number => JsonValue.Create(number),
        _ => JsonValue.Create(value.ToString()),
    };
}
