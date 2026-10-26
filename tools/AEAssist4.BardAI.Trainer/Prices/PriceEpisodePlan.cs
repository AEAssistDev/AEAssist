using AEAssist.ACR.BardAI.Ai;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>D3 的五个价格特征（键名与 `brd-prices-v1` 的 `coefficients` 一一对应）。</summary>
internal enum PriceFeature
{
    SoulVoice,
    Repertoire,
    DotRemaining,
    WindowSecond,
    Gcd,
}

/// <summary>
/// 在某一帧（`SampledAtMs`）对一个特征做**单向**扰动。`Direction` 是 +1 / −1 个单位：
/// 灵魂之声 ±1 点、诗心 ±1 层、DoT 剩余 ±3 000 ms、队友支援窗 ±3 000 ms、GCD 机会成本只在
/// −1（= 这一拍不交 GCD）时存在（+1 就是生产策略自己，不另跑一场）。
/// </summary>
internal readonly record struct PricePerturbation(long FrameIndex, PriceFeature Feature, int Direction);

/// <summary>一条 DoT 在某一帧的剩余（只记玩家自己挂上去的 1200 / 1201）。</summary>
internal readonly record struct PriceDotState(uint StatusId, long RemainingMs);

/// <summary>
/// 一帧的**可兑现状态**（价格特征 `x` 的原料）：灵魂之声、诗心、每条 DoT 剩余、窗口秒数。
/// 由 <see cref="PriceEpisodePlan"/> 在帧发布前从世界上读一次，用来核对"扰动真的改了多少"（`Δx`），
/// 不参与策略决策。
/// </summary>
internal readonly record struct PriceFrameState(
    int SoulVoice,
    int Repertoire,
    int MaxRepertoire,
    IReadOnlyList<PriceDotState> Dots,
    double WindowSeconds);

/// <summary>
/// D3 的**配对扰动接缝**：在一次普通 episode 上装两件事——①在指定帧读一份
/// <see cref="PriceFrameState"/>；②在指定帧改一处世界状态。
///
/// **只走现有的世界接缝**（`SetGauge` / `SetStatuses` / `DeclareParty` / `PutOnRecast`），不新开
/// 世界驱动、不改策略与门槛；世界推进仍由 <see cref="WorldFramePump"/> 那一份实现负责。两件都发生在
/// `World.Advance` 之后、帧发布之前，所以策略看到的是扰动后的状态——这与"同一状态 ±ε 续跑"的定义一致。
///
/// **已知副作用**（只影响拟合，不影响评估路径）：`SetGauge` 会重置量谱模型里的歌内诗心判定相位与
/// 军神加速/Army's Ethos；`DeclareParty` 会把队友伤害账归零。两侧（+ 与 −）以同一时刻、同一方式施加，
/// 所以配对差 `ΔV` 里这些分量相消；它们不会进 `--prices` 的评估路径。
/// </summary>
internal sealed class PriceEpisodePlan
{
    private readonly Dictionary<long, PricePerturbation> _perturbations;
    private readonly HashSet<long> _probeFrames;
    private readonly Dictionary<long, PriceFrameState> _observed = new();
    private readonly StatusSnapshot[] _statusBuffer = new StatusSnapshot[SimulatedCombatWorld.StatusCapacity];

    /// <param name="perturbations">这一场最多一条（配对样本每次只扰一个特征）；空 = 只观测。</param>
    /// <param name="probeFrames">要读状态快照的帧时刻（与扰动帧可以不同）。</param>
    internal PriceEpisodePlan(
        IEnumerable<PricePerturbation>? perturbations,
        IEnumerable<long>? probeFrames)
    {
        _perturbations = new Dictionary<long, PricePerturbation>();
        if (perturbations is not null)
        {
            foreach (var perturbation in perturbations)
            {
                if (!_perturbations.TryAdd(perturbation.FrameIndex, perturbation))
                {
                    throw new ArgumentException(
                        $"Two price perturbations share frame {perturbation.FrameIndex}ms; "
                        + "one perturbation per episode is the paired-sample contract.",
                        nameof(perturbations));
                }
            }
        }

        _probeFrames = new HashSet<long>();
        if (probeFrames is not null)
            foreach (var frame in probeFrames)
                _probeFrames.Add(frame);
    }

    /// <summary>逐帧读到的状态快照（只在 `probeFrames` 上出现）。</summary>
    internal IReadOnlyDictionary<long, PriceFrameState> Observed => _observed;

    /// <summary>真的施加了几次扰动（每次 episode 最多 1；用来核对接缝确实走了）。</summary>
    internal int Applied { get; private set; }

    /// <summary>这一场有没有任何工作（没有观测帧也没有扰动 = 调用方不该建这个对象）。</summary>
    internal bool IsEmpty => _probeFrames.Count == 0 && _perturbations.Count == 0;

    /// <summary>`WorldFramePump` 的 after-advance 钩子：先扰动、再观测（观测到的是策略将要看到的那份状态）。</summary>
    internal void AfterAdvance(long atMs, SimulatedCombatWorld world)
    {
        if (_perturbations.TryGetValue(atMs, out var perturbation))
        {
            Apply(perturbation, world);
            Applied++;
        }

        if (_probeFrames.Contains(atMs))
            Capture(atMs, world);
    }

    private void Apply(in PricePerturbation perturbation, SimulatedCombatWorld world)
    {
        switch (perturbation.Feature)
        {
            case PriceFeature.SoulVoice:
            {
                if (!world.TryReadGauge(out var gauge) || gauge.Bard is not { } bard)
                    return;
                var value = Math.Clamp(bard.SoulVoice + perturbation.Direction, 0, MaxSoulVoice);
                world.SetGauge(gauge with { Bard = bard with { SoulVoice = (byte)value } });
                return;
            }

            case PriceFeature.Repertoire:
            {
                if (!world.TryReadGauge(out var gauge) || gauge.Bard is not { } bard)
                    return;
                // 诗心上限随歌：放浪神 3 / 军神 4 / 贤者不显示层数。上限只在这里用来夹取。
                var max = MaxRepertoireFor(bard.ActiveSong);
                var value = Math.Clamp(bard.Repertoire + perturbation.Direction, 0, max);
                world.SetGauge(gauge with { Bard = bard with { Repertoire = (byte)value } });
                return;
            }

            case PriceFeature.DotRemaining:
            {
                if (!world.TryCopyStatuses(_statusBuffer, out var count) || count == 0)
                    return;
                var changed = false;
                for (var index = 0; index < count; index++)
                {
                    ref var status = ref _statusBuffer[index];
                    if (status.StatusId is not (BardStatusIds.CausticBite or BardStatusIds.Stormbite))
                        continue;
                    if (status.RemainingMs is not { } remaining)
                        continue;
                    var shifted = Math.Clamp(
                        remaining + (perturbation.Direction * DotPerturbationMs),
                        0,
                        BardRollout.DotDurationMs);
                    if (shifted == remaining)
                        continue;
                    status = status with { RemainingMs = shifted };
                    changed = true;
                }

                if (changed)
                    world.SetStatuses(_statusBuffer.AsSpan(0, count));
                return;
            }

            case PriceFeature.WindowSecond:
            {
                // 队友给玩家的支援窗长度 ±3 s。`DeclareParty` 会清队友伤害账——两侧同时刻同方式施加，
                // 配对差里恒定的那一截相消（见类注释）。
                var duration = SimulatedPartySpec.Default.SupportDurationMs
                               + (perturbation.Direction * (long)WindowPerturbationMs);
                world.DeclareParty(SimulatedPartySpec.Default with
                {
                    SupportDurationMs = Math.Max(1L, duration),
                });
                return;
            }

            case PriceFeature.Gcd:
            {
                // −1 = 这一拍不交 GCD：把 GCD 复唱组铺成"刚打出去"，策略这一帧没有可交的 GCD。
                // +1 就是生产策略自己（不另跑一场），所以只有 −1 会走进这里。
                if (perturbation.Direction >= 0)
                    return;
                world.PutOnRecast(SimulatedActionSpecs.BardDefaults[0].ActionId, 0);
                return;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(perturbation), perturbation.Feature, "unknown price feature");
        }
    }

    private void Capture(long atMs, SimulatedCombatWorld world)
    {
        var soulVoice = 0;
        var repertoire = 0;
        var maxRepertoire = 0;
        if (world.TryReadGauge(out var gauge) && gauge.Bard is { } bard)
        {
            soulVoice = bard.SoulVoice;
            repertoire = bard.Repertoire;
            maxRepertoire = MaxRepertoireFor(bard.ActiveSong);
        }

        List<PriceDotState>? dots = null;
        if (world.TryCopyStatuses(_statusBuffer, out var count))
        {
            for (var index = 0; index < count; index++)
            {
                var status = _statusBuffer[index];
                if (status.StatusId is not (BardStatusIds.CausticBite or BardStatusIds.Stormbite))
                    continue;
                if (status.RemainingMs is not { } remaining)
                    continue;
                (dots ??= []).Add(new PriceDotState(status.StatusId, remaining));
            }
        }

        // 窗口秒数按这一帧的扰动方向记：+3 s 的臂报 23 s、−3 s 的臂报 17 s（基值 = 队友支援窗的默认长度）。
        var windowSeconds = SimulatedPartySpec.Default.SupportDurationMs / 1_000d;
        if (_perturbations.TryGetValue(atMs, out var perturbation)
            && perturbation.Feature == PriceFeature.WindowSecond)
        {
            windowSeconds += (perturbation.Direction * (WindowPerturbationMs / 1_000d));
        }

        _observed[atMs] = new PriceFrameState(
            soulVoice, repertoire, maxRepertoire, dots ?? (IReadOnlyList<PriceDotState>)[], windowSeconds);
    }

    // 生物表之外的内容知识：灵魂之声上限 100、诗心上限随歌（与 `BardGaugeModel` 的同一组数）。
    private const int MaxSoulVoice = 100;
    private const long DotPerturbationMs = 3_000L;
    private const int WindowPerturbationMs = 3_000;

    private static int MaxRepertoireFor(BardSong song) => song switch
    {
        BardSong.ArmysPaeon => 4,
        BardSong.WanderersMinuet => 3,
        _ => 0,
    };
}
