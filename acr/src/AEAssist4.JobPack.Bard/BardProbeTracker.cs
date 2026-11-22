using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;

namespace AEAssist4.JobPack.Bard;

// 诗人 WORLD 探针：把宿主以前硬编码在 `WorldProbe` 里的量谱联动行搬进包。
//
// 跨帧比较必须**按探针实例**保存：同一个进程里可能同时有多个 `WorldProbe`（真机、训练、模拟），
// 若把上一帧的歌/诗心放进 `BardJobPack` 或 `BardJobClient`，两个探针会互相污染；包类型本身因此保持无状态。
//
// 行的骨架走 ABI 的 `JobProbeLines`（`Begin`/`Field`/`AppendGauge`/`AppendCharges`/`AppendStatuses` 这些职业中立原语），
// 诗人专属的字段名与来源标签走本包的 `BardProbeLines`——P4 把诗人 token 从 ABI 搬了出来，契约里不再有职业字段。
public sealed class BardProbeTracker : IJobProbeTracker
{
    // 九天连箭。只用于给 `songProc.source` 归因：同帧出现这一发就是 `ea`。
    // 这个 id 与 `BardActionTable` 里那一条是同一个事实，改技能表时要一起核。
    private const uint EmpyrealArrowId = 3558;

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

    // 最近一条联动行的时刻（只用于算两次量谱变化之间的 `dt`）。
    private long _lastLinkMs;

    // 当前这首歌的诗心计数与"上一次写出去的 3 秒边界"（`songProc` 用）。切歌时归零。
    // 这是探针自己的计数，不是从帧上读的机制事实；边界号则由量谱的剩余时间算出来。
    private int _songCheckIndex;
    private int _lastSongProcBoundary = -1;

    // 上一帧的 GCD 总时长（`muse` 用）。-1 = 还没读到过。GCD 时长只在速度变化时变，
    // 所以"变了"就是"有一层加速上/下了"。
    private long _lastGcdDurationMs = -1;

    // 最近一次成功提交，供 `songProc`/`link` 的来源归因。
    private uint _lastUsedId;
    private long _lastUsedAtMs;
    private ActionKind _lastUsedKind;

    // 上一帧的采样时刻。"自上帧以来"的口径靠它，不能取"这一帧正好有"。
    private long _lastFrameMs;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        switch (context.Trigger)
        {
            case JobProbeTrigger.Use:
                // 失败提交不进入 `_lastUsed*`：旧探针也只在成功时 `Remember`，否则诗心归因会把失败的那一发算进去。
                if (context.Success)
                    Remember(context.Intent, context.ActualId, context.NowMs);
                return;
            case JobProbeTrigger.Blocked:
            case JobProbeTrigger.Event:
                return;
        }

        ObserveFrame(context, sink);
        _lastFrameMs = context.NowMs;
    }

    private void ObserveFrame(in JobProbeContext context, IJobProbeSink sink)
    {
        if (!context.HasGauge)
            return;

        if (context.Gauge.Bard is not { } bard)
        {
            // 不是诗人量谱也记下种类：从别的职业切回诗人时，"Kind 变了"才是第一行 `gauge` 的触发条件。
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
    //
    // **`songElapsed`/`boundaryIndex` 必须与 3 秒边界用同一个时钟。** 边界由量谱自己的剩余时间推
    // （`45 秒 − songRemain`），探针的帧时刻会快/慢一帧（真机日志里差 50 ms 量级）。之前用帧时刻算
    // `songElapsed`，于是相邻两个边界的两条读数（2921 与 3044，相隔 123 ms）看起来像同一条判定写了两遍。
    // 现在两条各自带着不同的 `boundaryIndex`，读日志的人一眼能分辨。
    private void EmitSongProc(IJobProbeSink sink, long now, in BardGauge bard, byte previousRepertoire, byte previousSoul)
    {
        var songElapsed = Math.Clamp(
            BardGaugeFacts.SongDurationMs - bard.SongRemainingMs,
            0,
            BardGaugeFacts.SongDurationMs);
        var boundary = (int)(songElapsed / BardGaugeFacts.SongProcIntervalMs);

        var usedSinceLastFrame = UsedSinceLastFrame();
        var empyrealArrow = usedSinceLastFrame && _lastUsedId == EmpyrealArrowId;
        var source = BardProbeLines.SongProcSource(empyrealArrow, usedSinceLastFrame && _lastUsedKind != ActionKind.Gcd);

        // 同一个 3 秒边界只写一条**判定**：探针重看一次同一层诗心时不该再写一行，而同一窗里
        // 九天连箭直接给的那一层不是判定（它由技能给、可以落在任何时刻），照写不误。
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

    // "自上帧以来有过一次成功提交"——不是"这一帧正好有"：真机上动作与量谱变化常常差一帧
    // （提交在 `Advance` 之前、量谱在 `Advance` 里变），按严格同帧判会把 GCD 的 +5 全标成 trait。
    private bool UsedSinceLastFrame() => _lastUsedAtMs > 0 && _lastUsedAtMs >= _lastFrameMs;

    // GCD 时长变化 = 有一层加速上/下了。`museStacks`/`remainMs` 帧上没有，写 `-`；`rep` 是**当前歌**的
    // 诗心，切歌后 Muse 层数与它无关。
    private void EmitMuse(IJobProbeSink sink, long now, in BardGauge bard, long? gcdDurationMs)
    {
        JobProbeLines.Begin(_builder, "muse", now);
        BardProbeLines.AppendMuse(_builder, bard.Repertoire, null, null, gcdDurationMs, bard.ActiveSong.ToString(), bard.SongRemainingMs);
        sink.Append("muse", _builder.ToString());
    }

    // 联动行：量谱变化那一刻，把同帧的**多充能动作读数**和**目标身上的状态**一起写下来。
    //
    // 判读方式：某条多充能动作的 `剩余` 在诗心 +1 的同一帧掉了 7500ms（贤者的叙事谣下的碎心箭），
    // 而平时间隔的减少量只应等于两次量谱变化之间的 `dt`。灵魂之声变化也走这一行，靠 `soulSource` 分辨。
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

    private void Remember(in ActionIntent intent, uint actualId, long now)
    {
        _lastUsedId = actualId;
        _lastUsedAtMs = now;
        _lastUsedKind = intent.Kind;
    }
}
