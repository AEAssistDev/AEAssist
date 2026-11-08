using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;

namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>
/// 从参考序列推导 Directive（π₀ 的替代，标签空间只有 <see cref="BardDirective.BitCount"/> 位）。
///
/// <para>
/// 在每个决策点找参考序列里"此刻该打的那一发"：先按时间游标跳过已错过的行，再在同车道里取
/// 落在 <c>[NowMs − 错过容差, NowMs + 前瞻]</c> 的第一行。拿到参考动作后：
/// ① 它若属于 Fire 组，就把该组标 Fire；
/// ② 让 L1 在当前位图下选一次；只要 L1 选的不是参考动作，就把 L1 所选释放组标 Hold 再选，
/// 最多 4 轮——直到 L1 别无选择只能打参考动作，或卡在无组的填充 GCD 上。
/// </para>
/// <para>
/// 这只是把参考动作翻译成位，不做任何训练，也不改 L1 的算术：G1 的读数回答"如果指挥层每次都说对，
/// 这套执行器能到多高"。游标与轮次都不跨副本共享。
/// </para>
/// </summary>
public sealed class ReferenceDirectiveProvider
{
    private const long MissedSlackMs = 900;
    private const long GcdLookAheadMs = 1_400;
    private const long OgcdLookAheadMs = 800;
    private const int MaxHoldRounds = 4;

    private readonly long[] _times;
    private readonly int[] _actionIds;
    private readonly bool[] _isGcd;
    private readonly BardPlanningKernel _kernel = new(long.MaxValue);
    private readonly GreedyCandidate[] _buffer = new GreedyCandidate[GreedyCandidates.Capacity];

    private int _cursor;

    /// <summary>构造：把参考序列贝归一化成"时刻 + 目录动作 id + 车道"三列（非 gcd/ogcd 与表外动作丢弃）。</summary>
    public ReferenceDirectiveProvider(FflogsReferenceSequence parse)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var times = new List<long>(parse.Actions.Count);
        var ids = new List<int>(parse.Actions.Count);
        var gcds = new List<bool>(parse.Actions.Count);
        foreach (var row in parse.Actions)
        {
            if (row.Kind is not ("gcd" or "ogcd") || row.Id is < 0 or > uint.MaxValue)
                continue;
            if (!BardActions.TryFindByCanonicalId((uint)row.Id, out var action))
                continue;
            var tags = BardActions.Of(action).Tags;
            times.Add(row.T);
            ids.Add((int)BardActions.Of(action).CanonicalId);
            gcds.Add((tags & BardActionTag.Gcd) != 0);
        }

        _times = [.. times];
        _actionIds = [.. ids];
        _isGcd = [.. gcds];
    }

    /// <summary>本副本里被游标跳过（来不及打）的参考动作数。</summary>
    public int Missed { get; private set; }

    /// <summary>本副本里按参考动作推出位图的决策数。</summary>
    public int Derived { get; private set; }

    /// <summary>按状态与车道给出这一决策点的位图；找不到参考动作时放行全开。</summary>
    public BardDirective For(in PlannerState state, PlanActionKind lane)
    {
        var referenceId = ReferenceActionAt(in state, lane);
        if (referenceId <= 0)
            return BardDirective.ReleaseEverything;

        Derived++;
        var directive = BardDirective.ReleaseEverything;
        var fireGroup = BardDirectiveGroups.GroupOf(referenceId);
        if (fireGroup is not BardDirectiveGroup.None
            && BardDirectiveGroups.ModeOf(fireGroup) is BardDirectiveMode.Fire)
        {
            directive = directive.With(fireGroup, true);
        }

        for (var round = 0; round < MaxHoldRounds; round++)
        {
            if (!GreedyExecutor.TryChoose(_kernel, in state, in directive, lane, _buffer, out var choice, out _))
                return BardDirective.ReleaseEverything;
            if (choice.Action.ActionId == referenceId)
                return directive;
            if (!TryGroupOf(choice.Action.ActionId, out var chosenGroup)
                || BardDirectiveGroups.ModeOf(chosenGroup) is not BardDirectiveMode.Release)
            {
                // 参考动作本身的组是 Fire 且当前被合法打出，或 L1 卡在无组填充：位图已到位。
                return directive;
            }

            directive = directive.With(chosenGroup, false);
        }

        return directive;
    }

    // 时间游标 + 前瞻窗口：同车道、落窗内的第一行。游标只前进——一条参考动作最多被消费一次。
    private int ReferenceActionAt(in PlannerState state, PlanActionKind lane)
    {
        var wantGcd = lane is PlanActionKind.Gcd;
        var lookAhead = wantGcd ? GcdLookAheadMs : OgcdLookAheadMs;

        var index = _cursor;
        while (index < _times.Length && _times[index] < state.NowMs - MissedSlackMs)
        {
            Missed++;
            index++;
        }

        _cursor = index;
        for (var i = _cursor; i < _times.Length && _times[i] <= state.NowMs + lookAhead; i++)
        {
            if (_isGcd[i] == wantGcd)
            {
                _cursor = i + 1;
                return _actionIds[i];
            }
        }

        return 0;
    }

    private static bool TryGroupOf(int actionId, out BardDirectiveGroup group)
    {
        group = BardDirectiveGroups.GroupOf(actionId);
        return group is not BardDirectiveGroup.None;
    }
}

