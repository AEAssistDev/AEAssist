using System.Globalization;
using System.Text;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.JobPack;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一场 episode 的设定：手动控制（关爆发 / 关 DoT / 禁用若干技能）、时间轴、时长与相位轴。
/// 同一策略要同时见到受限与不受限的局面，否则它会把资源攒给一个不会来的爆发窗口。
/// <c>Schedule</c> 为空 = 用 <c>--schedule</c> 给的那份（默认木桩）。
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
    // 这一场的时间轴；null = 用 --schedule（默认木桩）。
    FightSchedule? Schedule = null,
    // 这一场的推演时长；null = 用 --episode-ms（默认 120 秒）。
    int? DurationMs = null,
    // 适应度权重覆盖；null = 按"是否受限"推（正常 2、受限 1）。
    double? FitnessWeight = null,
    // 钉死的运气脚本（鹰眼 / 诗心）；null = 世界按内置节拍。训练族用它让同代候选共享一份运气。
    SimulatedProcScript? ProcScript = null,
    // 钉死的 GCD 有效复唱（毫秒）；null = 世界基准（2500 或 --skill-speed 折算值）。
    // 场景值覆盖技能速度基准，--gcd-jitter-ms 仍在这个基准上叠加。
    long? GcdDurationMs = null,
    // 队友支援窗起点的平移（毫秒，正 = 更晚）；只挪"队友给玩家"的那一段，不改窗口长度。
    long PartySupportStartShiftMs = 0,
    // DoT 全局节拍相位的平移（毫秒，正 = 更晚）；0 = 世界的 3 秒节拍从 0 起。
    long DotTickPhaseMs = 0)
{
    /// <summary>不加任何手动控制。150 秒：要把第 2 个 2 分钟爆发窗口跑完才看得见歌轴收益。</summary>
    public static EpisodeScenario Free => new("free", DurationMs: 150_000);

    /// <summary>这个动作在本场景里是否被禁止（与包内 mask 同一条判据）。</summary>
    public bool IsBlocked(BardAction action) =>
        BardControl.IsBlockedBy(action, BurstBlocked, DotBlocked, BannedActions);

    /// <summary>
    /// "这一场是什么局面"的稳定签名（时间轴结构 + 手动控制 + 禁用名单 + 时长 + 运气脚本 + 相位轴）。
    /// 用来数 <c>n_eff</c>：签名相同就是同一场，配对区间不能把它们当两个独立样本。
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

        // 钉住的运气也是局面的一部分：身份取发放位置的折，不只看发放总数（"10 次"与"另外 10 个位置上的 10 次"必须是两个签名）。
        builder.Append('|').Append(ProcScript?.ScriptedGrantCount ?? -1);
        if (ProcScript is { } script)
        {
            // 鹰眼序号是集合语义，用可交换的加法折（与遍历顺序无关，不分配、不排序）。
            var fold = 0u;
            foreach (var ordinal in script.HawksEyeAfterWeaponUse)
                fold += EpisodeScenarios.Mix((uint)ordinal + 1u);
            // 诗心按 (歌序号, 这首歌第几次判定) 折叠：位置变了签名就变，同一份脚本两次折叠相同。
            for (var song = 0; song < script.RepertoirePerSong.Count; song++)
            {
                var ticks = script.RepertoirePerSong[song];
                for (var tick = 0; tick < ticks.Count; tick++)
                {
                    if (ticks[tick])
                        fold = (fold ^ EpisodeScenarios.Mix((uint)((song << 12) | tick))) * 16_777_619u;
                }
            }

            builder.Append(':').Append(fold);
        }

        // 相位轴不进签名的话，phase-2415 与 phase-2500 会在 n_eff 去重时并成一个样本，
        // 而两者的读数差正是这一族要量的东西。签名只用于去重，不落盘、不进报告。
        builder.Append('|').Append(GcdDurationMs?.ToString(CultureInfo.InvariantCulture) ?? "-")
            .Append(':').Append(PartySupportStartShiftMs.ToString(CultureInfo.InvariantCulture))
            .Append(':').Append(DotTickPhaseMs.ToString(CultureInfo.InvariantCulture));

        return builder.ToString();
    }

    /// <summary>
    /// 这一场该用的 GCD 有效复唱（毫秒）：场景钉了基准就用它，否则沿用扰动拍出来的绝对值（null = 世界默认）。
    /// 扰动余量叠加在场景基准上（"钉 2415 + 扰动 +N" = 2415+N）；造世界与 <c>Run</c> 两处调它，给的是同一个绝对值。
    /// </summary>
    public long? GcdDurationMsFor(TrainingPerturbation? perturbation) =>
        GcdDurationMs is { } scene
            ? scene + (perturbation?.GcdSlackMs ?? 0)
            : perturbation?.GcdDurationMs;
}
