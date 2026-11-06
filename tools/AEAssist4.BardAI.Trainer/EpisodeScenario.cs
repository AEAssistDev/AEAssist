using System.Text;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一场 episode 的设定：**手动控制**（模拟玩家在实战里关掉爆发 / 关掉 DoT / 禁用若干技能）
/// 加上这场用的**时间轴与时长**。
///
/// 训练里带这些场景的理由：不受限制的最优循环会把资源攒给爆发窗口，而"爆发被关掉"时
/// 那套习惯是错的（攒着等一个不会来的窗口）。让同一个策略见到两类局面，它才学得出
/// "控制事实 → 该不该现在就把资源打掉"的分别。
///
/// 时间轴按场景给（不是整轮一个）：木桩（120 秒、无窗口）与十分钟的窗口场次必须能**同代一起**训，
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
    // 训练族用它把"候选之间的运气"变成"同一代所有候选共享的一份运气"（P0.3）。
    SimulatedProcScript? ProcScript = null)
{
    /// <summary>不加任何手动控制。**150 秒**：要把第 2 个 2 分钟爆发窗口跑完才看得见歌轴收益。</summary>
    public static EpisodeScenario Free => new("free", DurationMs: 150_000);

    /// <summary>这个动作在本场景里是否被禁止（与包内 mask 同一条判据）。</summary>
    public bool IsBlocked(BardAction action) =>
        BardControl.IsBlockedBy(action, BurstBlocked, DotBlocked, BannedActions);

    /// <summary>
    /// "这一场是什么局面"的稳定签名：时间轴结构（逐段时刻与窗口）+ 手动控制 + 禁用名单 + 时长。
    /// 用来数 **`n_eff`**——两个 seed 的签名相同就是同一场，配对区间不能把它们当两个独立样本
    /// （`tools/AEAssist4.BardAI.Trainer/AGENTS.md` 的 P0.1/P0.2）。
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
        // （`n_eff` 按签名去重）。身份取**发放位置**的折，不只看发放总数——"10 次"与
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

        return builder.ToString();
    }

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

