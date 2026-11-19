using System.Globalization;
using System.Text;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack;

// 探针行的共享格式层：宿主 `WorldProbeLines` 与职业包 tracker 都用这一份，保证同一种读数在
// 宿主与包里拼出**逐字相同**的 `WORLD` 行。
//
// 为什么不各写一份：这些行是分析脚本的输入，两处各写一份时只要有一处 token 拼错（多一个空格、
// 少一个 `:`），脚本就会把真机与模拟器的同一事实读成两列。**改 token 名等于改分析脚本**。
//
// 约定同宿主：行首 `WORLD <kind>`、字段 ` | key=value`、未知写 `-`（不是 `0`）、浮点固定小数点。
public static class JobProbeLines
{
    /// <summary>浮点一律用固定小数点、invariant 文化：日志是给脚本读的，逗号小数点会让整列错位。</summary>
    public static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>开始一行：清空缓冲并写上 `WORLD &lt;kind&gt; | t=&lt;毫秒&gt;`。</summary>
    public static StringBuilder Begin(StringBuilder builder, string kind, long nowMs) =>
        builder.Clear().Append("WORLD ").Append(kind).Append(" | t=").Append(nowMs);

    public static void Field(StringBuilder builder, string key, long value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value);

    public static void Field(StringBuilder builder, string key, long? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value?.ToString(Invariant) ?? "-");

    public static void Field(StringBuilder builder, string key, int value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value);

    public static void Field(StringBuilder builder, string key, int? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value?.ToString(Invariant) ?? "-");

    public static void Field(StringBuilder builder, string key, uint value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value);

    public static void Field(StringBuilder builder, string key, uint? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value?.ToString(Invariant) ?? "-");

    public static void Field(StringBuilder builder, string key, byte value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value);

    public static void Field(StringBuilder builder, string key, byte? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value?.ToString(Invariant) ?? "-");

    public static void Field(StringBuilder builder, string key, float value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value.ToString("F2", Invariant));

    public static void Field(StringBuilder builder, string key, float? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value is { } actual ? Fixed(actual) : "-");

    public static void Field(StringBuilder builder, string key, ushort? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value?.ToString(Invariant) ?? "-");

    public static void Field(StringBuilder builder, string key, ulong value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value);

    public static void Field(StringBuilder builder, string key, ulong? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value?.ToString(Invariant) ?? "-");

    public static void Field(StringBuilder builder, string key, bool value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value ? '1' : '0');

    public static void Field(StringBuilder builder, string key, bool? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(Tri(value));

    public static void Field(StringBuilder builder, string key, string? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(string.IsNullOrEmpty(value) ? "-" : value);

    /// <summary>三态布尔：`1` / `0` / `-`（未知）。**未知不能折成 0**，那会被读成"事实为假"。</summary>
    public static string Tri(bool? value) => value is null ? "-" : value.Value ? "1" : "0";

    /// <summary>帧头之外的本帧执行窗口：ACR 做决策时看到的那一份。</summary>
    public static void AppendWindow(StringBuilder builder, in ExecutionWindow window)
    {
        builder.Append(" | gcd=").Append(window.GcdRemainingMs?.ToString(Invariant) ?? "-")
            .Append('/').Append(window.GcdDurationMs?.ToString(Invariant) ?? "-")
            .Append(" | lock=").Append(window.AnimationLockRemainingMs?.ToString(Invariant) ?? "-")
            .Append(" | cycle=").Append(window.GcdCycle)
            .Append(" | weave=").Append(window.ConfirmedWeaveCount).Append('+').Append(window.SubmittedWeaveReservations)
            .Append('/').Append(window.AllowedWeaves)
            .Append(" | canGcd=").Append(window.CanSubmitGcd ? '1' : '0')
            .Append(" | canOgcd=").Append(window.CanSubmitOgcd ? '1' : '0')
            .Append(" | secondHalf=").Append(window.SecondHalfOpen ? '1' : '0')
            .Append(" | closed=").Append(window.ClosedForCycle ? '1' : '0');
    }

    /// <summary>量谱：目前只有诗人那一份有内容，其余职业只报种类（`JobGaugePayload` 一帧至多一个槽位）。</summary>
    public static void AppendGauge(StringBuilder builder, in JobGaugePayload? payload)
    {
        if (payload is not { } gauge)
        {
            builder.Append(" | gauge=none");
            return;
        }

        builder.Append(" | gauge=").Append(gauge.Kind);
        if (gauge.Bard is { } bard)
        {
            builder.Append(":song=").Append(bard.ActiveSong)
                .Append(",last=").Append(bard.LastSong)
                .Append(",remain=").Append(bard.SongRemainingMs)
                .Append(",soul=").Append(bard.SoulVoice)
                .Append(",rep=").Append(bard.Repertoire)
                .Append(",codas=").Append(bard.Coda1).Append('/').Append(bard.Coda2).Append('/').Append(bard.Coda3);
        }
    }

    /// <summary>
    /// `songProc.source` 的**相关性标签**：自上帧以来用了九天连箭 = `ea`；用了别的**非 GCD** 动作 = `trait`；
    /// 其余 = `natural`。GCD 本身不产生诗心（它只加灵魂之声），所以 GCD 不让这个标签变成 `trait`。
    /// </summary>
    public static string SongProcSource(bool empyrealArrowSinceLastFrame, bool nonGcdUseSinceLastFrame) =>
        empyrealArrowSinceLastFrame ? "ea" : nonGcdUseSinceLastFrame ? "trait" : "natural";

    /// <summary>
    /// `link.soulSource`：同帧诗心 +1 = `proc`；同帧有 GCD = `gcd`；其余 = `trait`。
    /// </summary>
    public static string SoulSource(bool repertoireChanged, bool gcdUseSinceLastFrame) =>
        repertoireChanged ? "proc" : gcdUseSinceLastFrame ? "gcd" : "trait";

    /// <summary>一次诗心判定的前后读数。`checkIndex` 从**这首歌唱起**算 1，切歌归零。</summary>
    public static void AppendSongProc(
        StringBuilder builder,
        long songElapsedMs,
        int checkIndex,
        byte repBefore,
        byte repAfter,
        byte soulBefore,
        byte soulAfter,
        string source)
    {
        Field(builder, "songElapsed", songElapsedMs);
        Field(builder, "checkIndex", checkIndex);
        Field(builder, "repBefore", repBefore);
        Field(builder, "repAfter", repAfter);
        Field(builder, "soulBefore", soulBefore);
        Field(builder, "soulAfter", soulAfter);
        Field(builder, "source", source);
    }

    /// <summary>军神加护（Army's Muse）的读数。`museStacks`/`remainMs` 帧上没有，写 `-`。</summary>
    public static void AppendMuse(
        StringBuilder builder,
        byte repertoire,
        long? museStacks,
        long? remainMs,
        long? gcdDurationMs,
        string sourceSong,
        long songRemainMs)
    {
        Field(builder, "rep", repertoire);
        Field(builder, "museStacks", museStacks);
        Field(builder, "remainMs", remainMs);
        Field(builder, "gcdDurationMs", gcdDurationMs);
        Field(builder, "sourceSong", sourceSong);
        Field(builder, "songRemain", songRemainMs);
    }

    /// <summary>`link` 的灵魂之声增量与来源（见 <see cref="SoulSource"/>）。</summary>
    public static void AppendLinkSoul(StringBuilder builder, int soulDelta, string soulSource)
    {
        Field(builder, "soulDelta", soulDelta);
        Field(builder, "soulSource", soulSource);
    }

    /// <summary>一个拥有者的状态列表：`id:剩余毫秒:层数:来源`。</summary>
    public static void AppendStatuses(
        StringBuilder builder,
        string key,
        ReadOnlySpan<StatusSnapshot> statuses,
        ulong ownerId,
        ulong selfId,
        int capacity)
    {
        builder.Append(" | ").Append(key).Append('=');
        var written = 0;
        foreach (var status in statuses)
        {
            if (status.TargetObjectId != ownerId)
                continue;
            if (written >= capacity)
            {
                builder.Append(",...");
                break;
            }

            if (written > 0)
                builder.Append(',');
            written++;
            builder.Append(status.StatusId).Append(':')
                .Append(status.RemainingMs?.ToString(Invariant) ?? "-").Append(':')
                .Append(status.Stacks?.ToString(Invariant) ?? "-").Append(':')
                .Append(status.SourceObjectId is { } source ? (source == selfId ? "s" : "o") : "-");
        }

        if (written == 0)
            builder.Append("none");
    }

    /// <summary>一条动作状态：`键:实际id:总时长:剩余:充能/上限:下一层:组:射程:可用:解锁:转好:资源:读条`。</summary>
    public static void AppendActionState(StringBuilder builder, in ActionStateSnapshot state)
    {
        builder.Append(state.ActionKey.Value).Append(':')
            .Append(state.ResolvedId?.ToString(Invariant) ?? "-").Append(':')
            .Append(state.CooldownDurationMs?.ToString(Invariant) ?? "-").Append(':')
            .Append(state.CooldownRemainingMs?.ToString(Invariant) ?? "-").Append(':')
            .Append(state.CurrentCharges?.ToString(Invariant) ?? "-").Append('/')
            .Append(state.MaximumCharges?.ToString(Invariant) ?? "-").Append(':')
            .Append(state.NextChargeRemainingMs?.ToString(Invariant) ?? "-").Append(':')
            .Append(state.RecastGroup?.ToString(Invariant) ?? "-").Append(':')
            .Append(state.RangeYalms is { } range ? Fixed(range) : "-").Append(':')
            .Append(Tri(state.IsUsable)).Append(':')
            .Append(Tri(state.IsUnlocked)).Append(':')
            .Append(Tri(state.IsOffCooldown)).Append(':')
            .Append(Tri(state.IsResourceSufficient)).Append(':')
            .Append(state.CastTimeMs?.ToString(Invariant) ?? "-");
    }

    /// <summary>多充能动作的当前读数：`键:充能/上限:剩余/总时长`。</summary>
    public static void AppendCharges(StringBuilder builder, ReadOnlySpan<ActionStateSnapshot> states, int capacity)
    {
        builder.Append(" | charges=");
        var written = 0;
        foreach (var state in states)
        {
            if (state.MaximumCharges is not { } maximum || maximum <= 1)
                continue;
            if (written >= capacity)
            {
                builder.Append(",...");
                break;
            }

            if (written++ > 0)
                builder.Append(';');
            builder.Append(state.ActionKey.Value).Append(':')
                .Append(state.CurrentCharges?.ToString(Invariant) ?? "-").Append('/')
                .Append(maximum.ToString(Invariant)).Append(':')
                .Append(state.CooldownRemainingMs?.ToString(Invariant) ?? "-").Append('/')
                .Append(state.CooldownDurationMs?.ToString(Invariant) ?? "-");
        }

        if (written == 0)
            builder.Append("none");
    }

    private static string Fixed(float value) => value.ToString("F2", Invariant);
}
