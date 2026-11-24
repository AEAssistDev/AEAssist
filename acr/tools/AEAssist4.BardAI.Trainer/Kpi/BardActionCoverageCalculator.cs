using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 逐动作冷却覆盖率：把一场 episode 的 KPI 采样集折成"每个 oGCD 该按几次、实际按了几次"。
/// 只读 <see cref="BardKpiSamples"/> 与一份"动作 id → 提交次数"的账，不读世界、不读时钟；采样帧不足两帧时返回空表（没有读数不能折成 0 空转）。
/// 不进表的是 GCD（复唱就是 GCD 本身）、药水（<c>CanonicalId = 0</c>）、防御/治疗、复唱低于 <see cref="MinimumMeasuredRecastMs"/> 的 oGCD（完美音调闸门是诗心层数）与三首歌（质量由 uptime 指标负责）。
/// </summary>
public static class BardActionCoverageCalculator
{
    /// <summary>低于这个复唱（毫秒）的 oGCD 不算"CD 节拍"（完美音调 1 秒，闸门是诗心层数）。</summary>
    public const float MinimumMeasuredRecastMs = 5_000f;
    /// <summary>
    /// 计算覆盖率表。动作顺序与 <see cref="BardActions.Defs"/> 一致，便于逐位对账。
    /// </summary>
    /// <param name="samples">这一场的 KPI 采样集（帧行 + 逐帧动作行）。</param>
    /// <param name="castsByCanonicalId">本场各动作实际提交次数（键 = canonical id）。</param>
    /// <param name="activeMs">有效时长（扣被迫空转），与 <c>EpisodeResult.ActiveMs</c> 同源。</param>
    public static IReadOnlyList<BardActionCoverageRow> Compute(
        BardKpiSamples samples,
        IReadOnlyDictionary<uint, int> castsByCanonicalId,
        long activeMs,
        bool singleTarget = false)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentNullException.ThrowIfNull(castsByCanonicalId);
        var rows = new List<BardActionCoverageRow>(BardActions.Count);
        var frames = samples.Frames;
        if (frames.Count < 2 || activeMs <= 0)
            return rows;

        for (var index = 0; index < BardActions.Count; index++)
        {
            ref readonly var def = ref BardActions.Defs[index];
            if (!IsMeasured(in def, singleTarget))
                continue;

            var action = (BardAction)index;
            var recastMs = EffectiveRecastMs(samples, action, in def);
            if (recastMs <= 0)
                continue;

            var cappedMs = 0L;
            for (var frameIndex = 1; frameIndex < frames.Count; frameIndex++)
            {
                var previous = samples.ActionSample(frameIndex - 1, action);
                // "就绪但没按"= 充能满格。单充能技能等价于"CD 转好了"。
                if (previous.MaxCharges > 0 && previous.Charges >= previous.MaxCharges)
                    cappedMs += frames[frameIndex].AtMs - frames[frameIndex - 1].AtMs;
            }

            var charges = Math.Max(1, (int)def.MaxCharges);
            var casts = castsByCanonicalId.TryGetValue(def.CanonicalId, out var count) ? count : 0;
            // 收尾那一发可能在战斗结束前还没来得及转好：向下取整把"最后一段攒不完的尾巴"去掉，
            // 否则 120 秒复唱在 150 秒里恒报 11% 空转（那是时长结构，不是浪费）。
            var earned = Math.Floor(EarnedCharges(samples, action, charges, recastMs, activeMs));
            var opportunities = Math.Max(earned, casts);
            var idle = opportunities <= 0
                ? 0d
                : Math.Clamp(1d - casts / opportunities, 0d, 1d);
            rows.Add(new BardActionCoverageRow(def.Key.Value, casts, opportunities, activeMs, cappedMs, idle));
        }

        return rows;
    }

    // 一场里"实际攒出多少发"：开场层数 + ∫dt/有效复唱。
    // 不能写 floor(有效时长 × 层数 / 复唱) + 层数：充能条按单层复唱顺序攒（`RecastState` 用掉一层扣一整轮），乘层数会把 3 层技能算成三倍；
    // 逐帧积分还能吃下诗心给碎心箭一族的减复唱，读的是每帧世界报的有效复唱。
    private static double EarnedCharges(
        BardKpiSamples samples,
        BardAction action,
        int maxCharges,
        float fallbackRecastMs,
        long activeMs)
    {
        var frames = samples.Frames;
        var actionSample = samples.ActionSample(0, action);
        double earned = actionSample.MaxCharges > 0
            ? Math.Max(1, (int)actionSample.Charges)
            : Math.Max(1, maxCharges);

        var lastRecastMs = fallbackRecastMs;
        for (var frameIndex = 1; frameIndex < frames.Count; frameIndex++)
        {
            var deltaMs = frames[frameIndex].AtMs - frames[frameIndex - 1].AtMs;
            if (deltaMs <= 0)
                continue;

            var recastMs = samples.ActionSample(frameIndex - 1, action).RecastMs;
            if (recastMs <= 0f)
                recastMs = fallbackRecastMs;
            if (recastMs > 0f)
            {
                earned += deltaMs / recastMs;
                lastRecastMs = recastMs;
            }
        }

        // 采样首尾之外还有战斗时长（起手的第一帧不是 0 毫秒）：那一段同样在攒充能，
        // 用最后一帧的有效复唱补上。少补这一段会让 15 秒复唱在 150 秒里少算整整一发。
        var sampledMs = frames[^1].AtMs - frames[0].AtMs;
        var unsampledMs = activeMs - sampledMs;
        if (unsampledMs > 0 && lastRecastMs > 0f)
            earned += unsampledMs / lastRecastMs;

        return earned;
    }

    // 世界的有效复唱优先（含动作速度 / 诗心加速）：取整场最大值，读不到才回退静态表。
    private static float EffectiveRecastMs(BardKpiSamples samples, BardAction action, in BardActionDef def)
    {
        var recastMs = 0f;
        for (var frameIndex = 0; frameIndex < samples.Frames.Count; frameIndex++)
        {
            var sample = samples.ActionSample(frameIndex, action);
            if (sample.RecastMs > recastMs)
                recastMs = sample.RecastMs;
        }

        return recastMs > 0f ? recastMs : def.RecastMs;
    }

    // 不进表的五类，判据只读动作目录：种类、物品 id、防御标签、复唱是否资源节拍、歌。
    // 完美音调 1 秒复唱，真正的闸门是放浪神三层诗心；三首歌是 45 秒一换的循环，不是 CD，按 120 秒折算只会算出假的空转。
    private static bool IsMeasured(in BardActionDef def, bool singleTarget) =>
        def.Kind == ActionKind.Ogcd
        && def.CanonicalId != 0
        && (def.Tags & BardActionTag.Defensive) == 0
        && (def.Tags & BardActionTag.Song) == 0
        && def.RecastMs >= MinimumMeasuredRecastMs
        // 单体场里只有 AoE 版本的技能不可能被正确使用（死亡箭雨与碎心箭共用充能），算成 100% 空转是口径错误。
        && (!singleTarget || (def.Tags & BardActionTag.Aoe) == 0);
}
