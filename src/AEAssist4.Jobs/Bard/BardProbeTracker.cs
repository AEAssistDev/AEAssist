using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;

namespace AEAssist4.Jobs.Bard;

// 诗人 WORLD 探针：量谱联动行（`songProc` / `muse` / `link`）在这里生成。
// 跨帧比较按**探针实例**保存：同一进程可能有多个 `WorldProbe`（真机、训练、模拟），
// 放进包类型会互相污染，所以包类型本身无状态。行骨架走 ABI 的 `JobProbeLines`，诗人字段走 `BardProbeLines`。
public sealed class BardProbeTracker : IJobProbeTracker
{
    // 九天连箭与侧风：id 与 `BardActionTable` 里那两条同源，改技能表时要一起核。
    private const uint EmpyrealArrowId = 3558;

    private const uint SidewinderId = 3562;

    // 九天连箭提交到它的诗心/灵魂之声落进量谱之间的归因窗口。真机上差 70–80 ms，中间还夹若干帧
    // （提交在 `Advance` 之前、量谱在 `Advance` 里变），而 `Use` 不推进 `_lastFrameMs`，"自上帧以来"会判丢。
    // 取一个采样间隔（默认 1000 ms）：够覆盖多帧延迟，又远小于九天的 15 秒复唱。
    private const long EmpyrealArrowAttributionWindowMs = 1_000;

    private readonly StringBuilder _builder = new(2048);

    // 量谱变化的形状指纹（歌/灵魂之声/诗心/尾声）。剩余时间每秒都在减，不能参与比较。
    private bool _gaugeSeeded;
    private JobGaugeKind _lastGaugeKind;
    private BardSong _lastSong;
    private BardSong _lastLastSong;
    private byte _lastSoulVoice;
    private byte _lastRepertoire;
    private BardCoda _lastCoda1;
    private BardCoda _lastCoda2;
    private BardCoda _lastCoda3;

    private long _lastLinkMs;

    // 当前这首歌的诗心计数与上一次写出去的 3 秒边界；切歌时归零。这是探针自己的计数，不是帧上的事实。
    private int _songCheckIndex;
    private int _lastSongProcBoundary = -1;

    // 上一帧的 GCD 总时长（`muse` 用），-1 = 还没读到过。时长只在速度变化时变，"变了"就是有一层加速上/下了。
    private long _lastGcdDurationMs = -1;

    // 最近一次成功提交的时刻与 lane，供 `songProc.source` 的 `trait` 与 `link.soulSource` 的 `gcd` 归因。
    private long _lastUsedAtMs;
    private ActionKind _lastUsedKind;

    // 最近一次成功的九天连箭提交时刻，-1 = 还没有。独立于 `_lastUsed*`：那两字段会被任何后续提交覆盖，
    // 而九天给的诗心可能隔几帧才落地，靠时间窗口归因而不是"谁是最后一次提交"。
    private long _empyrealArrowAtMs = -1;

    // 上一帧的采样时刻。"自上帧以来"的口径靠它，不能取"这一帧正好有"。
    private long _lastFrameMs;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        switch (context.Trigger)
        {
            case JobProbeTrigger.Use:
                // 失败提交不进入 `_lastUsed*` / 九天归因：否则诗心归因会把失败的那一发算进去。
                if (context.Success)
                {
                    Remember(context.Intent, context.NowMs);
                    if (context.ActualId == EmpyrealArrowId)
                        _empyrealArrowAtMs = context.NowMs;
                }
                return;
            case JobProbeTrigger.Blocked:
            case JobProbeTrigger.Event:
                return;
        }

        ObserveFrame(context, sink);
        _lastFrameMs = context.NowMs;
    }

    // 两个单层充能池。帧上 `MaximumCharges` 对它们与普通动作一样是 1，宿主分不出来，只能在这里声明；
    // 上限 ≥2 的多充能动作（碎心箭及其老 id）宿主自己认得出。
    public bool HasChargePool(uint actionId) => actionId is EmpyrealArrowId or SidewinderId;

    private void ObserveFrame(in JobProbeContext context, IJobProbeSink sink)
    {
        if (!context.HasGauge)
            return;

        if (context.Gauge.Bard is not { } bard)
        {
            // 不是诗人量谱也记种类：从别的职业切回诗人时，"Kind 变了"才是第一行 `gauge` 的触发条件。
            _gaugeSeeded = true;
            _lastGaugeKind = context.Gauge.Kind;
            return;
        }

        var now = context.NowMs;
        var gauge = context.Gauge;
        var songChanged = _gaugeSeeded && bard.ActiveSong != _lastSong;
        var repertoireChanged = _gaugeSeeded && bard.Repertoire != _lastRepertoire;
        var soulChanged = _gaugeSeeded && bard.SoulVoice != _lastSoulVoice;
        var changed = !_gaugeSeeded
                      || gauge.Kind != _lastGaugeKind
                      || songChanged
                      || repertoireChanged
                      || soulChanged
                      || bard.LastSong != _lastLastSong
                      || bard.Coda1 != _lastCoda1
                      || bard.Coda2 != _lastCoda2
                      || bard.Coda3 != _lastCoda3;
        var previousRepertoire = _lastRepertoire;
        var previousSoul = _lastSoulVoice;
        var previousGcdDuration = _lastGcdDurationMs;
        var seeded = _gaugeSeeded;
        _gaugeSeeded = true;
        _lastGaugeKind = gauge.Kind;
        _lastSong = bard.ActiveSong;
        _lastLastSong = bard.LastSong;
        _lastSoulVoice = bard.SoulVoice;
        _lastRepertoire = bard.Repertoire;
        _lastCoda1 = bard.Coda1;
        _lastCoda2 = bard.Coda2;
        _lastCoda3 = bard.Coda3;

        if (songChanged || !seeded)
        {
            _songCheckIndex = 0;
            _lastSongProcBoundary = -1;
        }

        var gcdDuration = context.Frame.ExecutionWindow.GcdDurationMs;
        var gcdDurationChanged = previousGcdDuration >= 0 && gcdDuration is { } currentDuration && currentDuration != previousGcdDuration;
        if (gcdDuration is { } duration)
            _lastGcdDurationMs = duration;

        if (changed)
        {
            EmitGauge(sink, now, gauge);
            if (repertoireChanged && bard.Repertoire > previousRepertoire && bard.ActiveSong != BardSong.None)
                EmitSongProc(sink, now, bard, previousRepertoire, previousSoul);
        }

        // GCD 时长单变（歌/诗心都没变）也是一层加速上/下，必须单独记一行。
        if (seeded && (songChanged || repertoireChanged || gcdDurationChanged))
            EmitMuse(sink, now, bard, gcdDuration);

        if (changed && seeded && (songChanged || repertoireChanged || soulChanged))
            EmitLink(sink, context, bard, bard.Repertoire - previousRepertoire, bard.SoulVoice - previousSoul);
    }

    private void EmitGauge(IJobProbeSink sink, long now, in JobGaugePayload gauge)
    {
        JobProbeLines.Begin(_builder, "gauge", now);
        JobProbeLines.AppendGauge(_builder, gauge);
        // 诗人字段归包：ABI 只写 `gauge=<Kind>`，`song/last/remain/soul/rep/codas` 在这里拼。
        if (gauge.Bard is { } bard)
        {
            _builder.Append(":song=").Append(bard.ActiveSong)
                .Append(",last=").Append(bard.LastSong)
                .Append(",remain=").Append(bard.SongRemainingMs)
                .Append(",soul=").Append(bard.SoulVoice)
                .Append(",rep=").Append(bard.Repertoire)
                .Append(",codas=").Append(bard.Coda1).Append('/').Append(bard.Coda2).Append('/').Append(bard.Coda3);
        }

        sink.Append("gauge", _builder.ToString());
    }

    // 一次诗心判定：前后读数 + 同帧动作归因。真机用它回答"一首歌 14 还是 15 次"与"灵魂之声 +5 跟谁走"。
    // `songElapsed`/`boundaryIndex` 必须与 3 秒边界用同一个时钟（量谱的 `45 秒 − songRemain`）：
    // 探针帧时刻会快/慢一帧（真机差 50 ms 量级），相邻两条读数（相隔 123 ms）就会看起来像同一条判定写了两遍。
    private void EmitSongProc(IJobProbeSink sink, long now, in BardGauge bard, byte previousRepertoire, byte previousSoul)
    {
        var songElapsed = Math.Clamp(
            BardGaugeFacts.SongDurationMs - bard.SongRemainingMs,
            0,
            BardGaugeFacts.SongDurationMs);
        var boundary = (int)(songElapsed / BardGaugeFacts.SongProcIntervalMs);

        var usedSinceLastFrame = UsedSinceLastFrame();
        var empyrealArrow = EmpyrealArrowAttribution(now);
        var source = BardProbeLines.SongProcSource(empyrealArrow, usedSinceLastFrame && _lastUsedKind != ActionKind.Gcd);

        // 同一个 3 秒边界只写一条自然判定，探针重看同一层诗心时不再写；九天给的那层不是判定，照写不误。
        // 抑制时不动 `_songCheckIndex`：它是"记到第几次"的计数器，不是"看到第几次"。
        if (!empyrealArrow)
        {
            if (boundary == _lastSongProcBoundary)
                return;
            _lastSongProcBoundary = boundary;
        }

        _songCheckIndex++;
        JobProbeLines.Begin(_builder, "songProc", now);
        BardProbeLines.AppendSongProc(
            _builder,
            songElapsed,
            boundary,
            _songCheckIndex,
            previousRepertoire,
            bard.Repertoire,
            previousSoul,
            bard.SoulVoice,
            source);
        sink.Append("songProc", _builder.ToString());
    }

    // "自上帧以来有过一次成功提交"——不是"这一帧正好有"：动作与量谱变化常差一帧，按严格同帧判会把
    // GCD 的 +5 全标成 trait。这一条只管 `trait` / `gcd`；九天走下面那条时间窗口。
    private bool UsedSinceLastFrame() => _lastUsedAtMs > 0 && _lastUsedAtMs >= _lastFrameMs;

    // 这次量谱变化能否归因到最近一发九天连箭，按"提交时刻 → 变化时刻"的时间差判。不清除标志，靠窗口过期：
    // 一次提交可能同时写出 `songProc` 与 `link` 两行，两处要用同一个归因。
    private bool EmpyrealArrowAttribution(long now) =>
        _empyrealArrowAtMs >= 0
        && now >= _empyrealArrowAtMs
        && now - _empyrealArrowAtMs <= EmpyrealArrowAttributionWindowMs;

    // GCD 时长变化 = 有一层加速上/下了。`museStacks`/`remainMs` 帧上没有，写 `-`；
    // `rep` 是当前歌的诗心，切歌后 Muse 层数与它无关。
    private void EmitMuse(IJobProbeSink sink, long now, in BardGauge bard, long? gcdDurationMs)
    {
        JobProbeLines.Begin(_builder, "muse", now);
        BardProbeLines.AppendMuse(_builder, bard.Repertoire, null, null, gcdDurationMs, bard.ActiveSong.ToString(), bard.SongRemainingMs);
        sink.Append("muse", _builder.ToString());
    }

    // 联动行：量谱变化那一刻，把同帧的多充能动作读数与目标身上的状态一起写下来。
    // 判读方式：某条多充能动作的剩余在诗心 +1 的同一帧掉了 7500 ms（贤者的叙事谣下的碎心箭），
    // 而平时间隔的减少量只应等于两次量谱变化之间的 `dt`。
    private void EmitLink(IJobProbeSink sink, in JobProbeContext context, in BardGauge bard, int repertoireDelta, int soulDelta)
    {
        var now = context.NowMs;
        JobProbeLines.Begin(_builder, "link", now);
        JobProbeLines.Field(_builder, "dt", _lastLinkMs == 0 ? 0 : now - _lastLinkMs);
        _lastLinkMs = now;
        JobProbeLines.Field(_builder, "song", bard.ActiveSong.ToString());
        JobProbeLines.Field(_builder, "songRemain", bard.SongRemainingMs);
        JobProbeLines.Field(_builder, "rep", bard.Repertoire);
        JobProbeLines.Field(_builder, "repDelta", repertoireDelta);
        JobProbeLines.Field(_builder, "soul", bard.SoulVoice);
        BardProbeLines.AppendLinkSoul(
            _builder,
            soulDelta,
            soulDelta == 0
                ? "-"
                : BardProbeLines.SoulSource(
                    EmpyrealArrowAttribution(now),
                    repertoireDelta > 0,
                    UsedSinceLastFrame() && _lastUsedKind == ActionKind.Gcd));
        JobProbeLines.AppendCharges(_builder, context.Frame.ActionStates.Span, 4);

        var targetId = context.Frame.CurrentTarget.ObjectId ?? context.Frame.Player.CurrentTargetObjectId ?? 0;
        if (targetId != 0)
            JobProbeLines.AppendStatuses(_builder, "target", context.Frame.Statuses.Span, targetId, context.Frame.Player.ObjectId, 8);

        var window = context.Frame.ExecutionWindow;
        _builder.Append(" | gcd=").Append(window.GcdRemainingMs?.ToString(JobProbeLines.Invariant) ?? "-")
            .Append('/').Append(window.GcdDurationMs?.ToString(JobProbeLines.Invariant) ?? "-")
            .Append(" | lock=").Append(context.AnimationLockMs is { } animationLock
                ? animationLock.ToString("F0", JobProbeLines.Invariant)
                : "-");
        sink.Append("link", _builder.ToString());
    }

    private void Remember(in ActionIntent intent, long now)
    {
        _lastUsedAtMs = now;
        _lastUsedKind = intent.Kind;
    }
}
