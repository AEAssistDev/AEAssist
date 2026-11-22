using System.Globalization;
using System.Text;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.JobPack;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一场 episode 的设定：手动控制（模拟玩家在实战里关掉爆发 / 关掉 DoT / 禁用若干技能）
/// 加上这场用的时间轴与时长。
///
/// 训练里带这些场景的理由：不受限制的最优循环会把资源攒给爆发窗口，而"爆发被关掉"时
/// 那套习惯是错的（攒着等一个不会来的窗口）。让同一个策略见到两类局面，它才学得出
/// "控制事实 → 该不该现在就把资源打掉"的分别。
///
/// 时间轴按场景给（不是整轮一个）：木桩（120 秒、无窗口）与十分钟的窗口场次必须能同代一起训，
/// 否则策略只会见到其中一类局面。`Schedule` 为空 = 用 `--schedule` 给的那份（默认木桩）。
/// </summary>
public readonly record struct EpisodeScenario(
    // 报告里用的短名。
    string Name,
    // 玩家关掉了爆发（猛者/战斗之声/光明神/纷乱箭）。
    bool BurstBlocked = false,
    // 玩家关掉了 DoT 维持（烈毒咬箭/狂风蚀箭/伶牙俐齿）。
    bool DotBlocked = false,
    // 禁用名单位图（位序号 = <see cref="BardAction"/> 枚举值）。
    ulong BannedActions = 0,
    // 这一场的时间轴；null = 用 `--schedule`（默认木桩）。
    FightSchedule? Schedule = null,
    // 这一场的推演时长；null = 用 `--episode-ms`（默认 120 秒）。
    int? DurationMs = null,
    // 适应度权重覆盖；null = 按"是否受限"推（正常 2、受限 1）。
    double? FitnessWeight = null,
    // 这一场钉死的运气脚本（鹰眼 / 诗心）；null = 不钉，世界按内置节拍（缺省读数逐位不变）。
    // 训练族用它把"候选之间的运气"变成"同一代所有候选共享的一份运气"。
    SimulatedProcScript? ProcScript = null,
    // 这一场钉死的 GCD 有效复唱（毫秒）；null = 世界的默认基准（2500，或 `--skill-speed` 折算出来的值）。
    // 服务 `phase` 族：同一套策略在两档 GCD（2415 实战 / 2500 模拟默认）下必须能各读一次。
    // 与 `--skill-speed` 是同一条 `SetGcdDurationMs` 接缝，场景优先（场景值覆盖技能速度基准），
    // 而 `--gcd-jitter-ms` 仍在这个基准上叠加。
    long? GcdDurationMs = null,
    // 队友支援窗起点的平移（毫秒，正 = 更晚）；0 = 不动。只挪"队友给玩家"的那一段
    //（`SimulatedPartySpec.SupportStartMs`），不挪队友自己的爆发窗，也不改窗口长度。
    // 与训练扰动的同类偏移取和；服务 `phase` 族的团辅窗 ±2 秒。
    long PartySupportStartShiftMs = 0,
    // DoT 全局节拍相位的平移（毫秒，正 = 更晚）；0 = 不动（世界的 3 秒节拍从 0 起）。
    // 服务 `phase` 族的 DoT 相位 ±1 秒；与训练扰动的同类偏移取和。
    long DotTickPhaseMs = 0)
{
    /// <summary>不加任何手动控制。150 秒：要把第 2 个 2 分钟爆发窗口跑完才看得见歌轴收益。</summary>
    public static EpisodeScenario Free => new("free", DurationMs: 150_000);

    /// <summary>这个动作在本场景里是否被禁止（与包内 mask 同一条判据）。</summary>
    public bool IsBlocked(BardAction action) =>
        BardControl.IsBlockedBy(action, BurstBlocked, DotBlocked, BannedActions);

    /// <summary>
    /// "这一场是什么局面"的稳定签名：时间轴结构（逐段时刻与窗口）+ 手动控制 + 禁用名单 + 时长。
    /// 用来数 `n_eff`——两个 seed 的签名相同就是同一场，配对区间不能把它们当两个独立样本。
    /// </summary>
    public string Signature()
    {
        var builder = new StringBuilder();
        builder.Append(Schedule?.Segments.Count ?? 0).Append('|').Append(Schedule?.LengthMs ?? 0);
        if (Schedule is { } schedule)
        {
            foreach (var segment in schedule.Segments)
                builder.Append('|').Append(segment.StartMs).Append(':').Append(segment.EndMs)
                    .Append(':').Append((int)segment.Window);
        }

        builder.Append('|').Append(BurstBlocked).Append(':').Append(DotBlocked).Append(':')
            .Append(BannedActions).Append('|').Append(DurationMs);

        // 钉住的运气也是"这一场是什么局面"的一部分：只差脚本的两场读数不能当两个独立样本
        // （`n_eff` 按签名去重）。身份取发放位置的折，不只看发放总数——"10 次"与
        // "另外 10 个位置上的 10 次"必须是两个签名，否则运气剖面之间会被去重成一个。
        builder.Append('|').Append(ProcScript?.ScriptedGrantCount ?? -1);
        if (ProcScript is { } script)
        {
            // 鹰眼序号是集合语义，用可交换的加法折（与遍历顺序无关，不分配、不排序）。
            var fold = 0u;
            foreach (var ordinal in script.HawksEyeAfterWeaponUse)
                fold += Mix((uint)ordinal + 1u);
            // 诗心按 (歌序号, 这首歌第几次判定) 折叠：位置变了签名就变，同一份脚本两次折叠相同。
            for (var song = 0; song < script.RepertoirePerSong.Count; song++)
            {
                var ticks = script.RepertoirePerSong[song];
                for (var tick = 0; tick < ticks.Count; tick++)
                {
                    if (ticks[tick])
                        fold = (fold ^ Mix((uint)((song << 12) | tick))) * 16_777_619u;
                }
            }

            builder.Append(':').Append(fold);
        }

        // 相位（T3.2）：GCD 基准 / 团辅支援窗平移 / DoT 节拍相位也是"这一场是什么局面"的一部分。
        // 不折进签名的话，`phase-2415` 与 `phase-2500` 会被当成同一场、在 `n_eff` 去重时并成一个样本，
        // 而它们的读数差正是这一族要量的东西。默认值（null/0）不影响任何既有场景的相等关系，
        // 只把签名串整体换成新格式（签名只用于去重，不落盘、不进报告）。
        builder.Append('|').Append(GcdDurationMs?.ToString(CultureInfo.InvariantCulture) ?? "-")
            .Append(':').Append(PartySupportStartShiftMs.ToString(CultureInfo.InvariantCulture))
            .Append(':').Append(DotTickPhaseMs.ToString(CultureInfo.InvariantCulture));

        return builder.ToString();
    }

    /// <summary>
    /// 这一场该用的 GCD 有效复唱（毫秒）：场景钉了基准就用它，否则沿用扰动拍出来的绝对值
    ///（null = 世界的默认基准，也就是"今天"的读数）。
    ///
    /// 扰动的余量叠加在<b>场景基准</b>上，所以"钉 2415 + 扰动 +N"是 2415+N，而不是 2500+N。
    /// 训练/评测在造世界之前就调它（rolling 跑道要按这个值铺第一发 GCD 的复唱），
    /// <c>BardEpisodeRunner.Run</c> 再用同一个值补一次——两处给的是同一个绝对值。
    /// </summary>
    public long? GcdDurationMsFor(TrainingPerturbation? perturbation) =>
        GcdDurationMs is { } scene
            ? scene + (perturbation?.GcdSlackMs ?? 0)
            : perturbation?.GcdDurationMs;

    // 位置折用的固定混合（两轮 xorshift-multiply，与 `EpisodeScenarios.Mix` 同一套；不用 `Random`）。
    private static uint Mix(uint value)
    {
        value ^= value >> 16;
        value *= 0x7FEB_352D;
        value ^= value >> 15;
        value *= 0x846C_A68B;
        value ^= value >> 16;
        return value;
    }

    /// <summary>禁用名单的可读文本（日志与报告用）。</summary>
    public string DescribeBanned()
    {
        if (BannedActions == 0)
            return "-";
        var names = new List<string>(2);
        for (var index = 0; index < BardActions.Count; index++)
        {
            if ((BannedActions & (1UL << index)) != 0)
                names.Add(BardActions.Of((BardAction)index).Key.Value);
        }

        return string.Join("+", names);
    }
}

