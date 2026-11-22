using AEAssist.ACR.BardAI.Policy;

using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 一个搜索点：旋钮 → 数值。它**只**描述"相对某个装配改了哪几个数"，
/// 真正的装配由 <see cref="Apply"/> 从基准装配推出来，因此任意两点之间的差永远只是旋钮差。
///
/// <para>
/// 读（<see cref="TryRead"/>）与写（<see cref="Apply"/>）必须成对：搜索的每一轮都先把当前冠军的
/// 数值读出来，再对每个旋钮试别的值。若某一项读不出来（例如冠军的排班表里没有绝峰箭暂缓），
/// 那个旋钮就**跳过并在日志里记一条**，不许悄悄当成 0——那会让"没这个能力"变成"这个能力的值是 0"。
/// </para>
/// </summary>
internal sealed class SearchPoint
{
    private readonly Dictionary<SearchKnob, long> _values;

    /// <summary>用一组数值建点。</summary>
    /// <param name="values">旋钮 → 值；缺失的旋钮不进表。</param>
    public SearchPoint(IReadOnlyDictionary<SearchKnob, long> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        _values = new Dictionary<SearchKnob, long>(values);
    }

    /// <summary>这个点上的全部数值（只读）。</summary>
    public IReadOnlyDictionary<SearchKnob, long> Values => _values;

    /// <summary>读一个旋钮在装配里的当前值；装配里没有这一项返回 false。</summary>
    /// <param name="assembly">基准装配。</param>
    /// <param name="knob">旋钮。</param>
    /// <param name="value">读到的值。</param>
    public static bool TryRead(PolicyAssembly assembly, SearchKnob knob, out long value)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var plan = assembly.Plan;
        switch (knob)
        {
            case SearchKnob.SongCutLeadFirst:
            case SearchKnob.SongCutLeadSecond:
            case SearchKnob.SongCutLeadThird:
            {
                var index = knob switch
                {
                    SearchKnob.SongCutLeadFirst => 0,
                    SearchKnob.SongCutLeadSecond => 1,
                    _ => 2,
                };
                if (index < plan.SongAxis.Count)
                {
                    value = plan.SongAxis[index].CutLeadMs;
                    return true;
                }

                value = 0;
                return false;
            }

            case SearchKnob.SongCutWeaveLeadMs:
                value = assembly.Parameters.SongCutWeaveLeadMs;
                return true;
            case SearchKnob.BurstStepSkipGraceMs:
                value = assembly.Parameters.BurstStepSkipGraceMs;
                return true;
            case SearchKnob.BurstHeadOffsetRaging:
            case SearchKnob.BurstHeadOffsetBattleVoice:
            case SearchKnob.BurstHeadOffsetRadiantFinale:
            case SearchKnob.BurstHeadOffsetBarrage:
            case SearchKnob.WeaveSlotRaging:
            case SearchKnob.WeaveSlotBattleVoice:
            case SearchKnob.WeaveSlotRadiantFinale:
            case SearchKnob.WeaveSlotBarrage:
            {
                var actionId = ActionOf(knob);
                foreach (var step in plan.BurstHead)
                {
                    if (step.ActionId == actionId)
                    {
                        value = IsWeaveSlot(knob) ? step.WeaveSlot : step.GcdOffset;
                        return true;
                    }
                }

                value = 0;
                return false;
            }

            case SearchKnob.ApexRagingRemainingMs:
                if (plan.ApexHold is { } hold)
                {
                    value = hold.RagingRemainingAtLeastMs;
                    return true;
                }

                value = 0;
                return false;
            case SearchKnob.ApexRagingCooldownMs:
                if (plan.ApexHold is { } cooldown)
                {
                    value = cooldown.RagingCooldownBelowMs;
                    return true;
                }

                value = 0;
                return false;
            default:
                throw new ArgumentOutOfRangeException(nameof(knob), knob, "unknown search knob.");
        }
    }

    /// <summary>把当前冠军的数值读成一个点；读不出来的旋钮不进表。</summary>
    /// <param name="assembly">基准装配。</param>
    /// <param name="knobs">要读的旋钮。</param>
    /// <param name="skipped">读不出来（装配里没有这一项）的旋钮。</param>
    public static SearchPoint From(PolicyAssembly assembly, IReadOnlyList<SearchKnob> knobs, out List<string> skipped)
    {
        var values = new Dictionary<SearchKnob, long>();
        skipped = [];
        foreach (var knob in knobs)
        {
            if (TryRead(assembly, knob, out var value))
                values[knob] = value;
            else
                skipped.Add($"{SearchKnobs.Name(knob)}: the assembly has no such item");
        }

        return new SearchPoint(values);
    }

    /// <summary>把点上的数值写回装配；装配缺项、或值超出形状范围即抛（参数错误，不许静默跳过）。</summary>
    /// <param name="assembly">基准装配。</param>
    /// <param name="label">新装配的人读标签（不进指纹）。</param>
    public PolicyAssembly Apply(PolicyAssembly assembly, string label)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);

        var plan = assembly.Plan;
        var parameters = assembly.Parameters;
        // 按旋钮枚举顺序应用：同一组数值永远得到同一张装配，也就永远得到同一个指纹。
        foreach (var knob in SearchKnobs.All)
        {
            if (!_values.TryGetValue(knob, out var value))
                continue;

            var (min, max) = SearchKnobs.Range(knob);
            if (value < min || value > max)
            {
                throw new InvalidDataException(
                    $"knob '{SearchKnobs.Name(knob)}' value {value} is outside [{min}, {max}].");
            }

            switch (knob)
            {
                case SearchKnob.SongCutLeadFirst:
                    plan = plan with { SongAxis = ReplaceSongLead(plan.SongAxis, 0, value) };
                    break;
                case SearchKnob.SongCutLeadSecond:
                    plan = plan with { SongAxis = ReplaceSongLead(plan.SongAxis, 1, value) };
                    break;
                case SearchKnob.SongCutLeadThird:
                    plan = plan with { SongAxis = ReplaceSongLead(plan.SongAxis, 2, value) };
                    break;
                case SearchKnob.SongCutWeaveLeadMs:
                    parameters = parameters with { SongCutWeaveLeadMs = value };
                    break;
                case SearchKnob.BurstStepSkipGraceMs:
                    parameters = parameters with { BurstStepSkipGraceMs = value };
                    break;
                case SearchKnob.BurstHeadOffsetRaging:
                case SearchKnob.BurstHeadOffsetBattleVoice:
                case SearchKnob.BurstHeadOffsetRadiantFinale:
                case SearchKnob.BurstHeadOffsetBarrage:
                    plan = plan with { BurstHead = ReplaceBurstOffset(plan.BurstHead, ActionOf(knob), (int)value) };
                    break;
                case SearchKnob.WeaveSlotRaging:
                case SearchKnob.WeaveSlotBattleVoice:
                case SearchKnob.WeaveSlotRadiantFinale:
                case SearchKnob.WeaveSlotBarrage:
                    plan = plan with { BurstHead = ReplaceBurstWeaveSlot(plan.BurstHead, ActionOf(knob), (int)value) };
                    break;
                case SearchKnob.ApexRagingRemainingMs:
                    plan = plan with
                    {
                        ApexHold = (plan.ApexHold ?? throw MissingApex(knob)) with { RagingRemainingAtLeastMs = value },
                    };
                    break;
                case SearchKnob.ApexRagingCooldownMs:
                    plan = plan with
                    {
                        ApexHold = (plan.ApexHold ?? throw MissingApex(knob)) with { RagingCooldownBelowMs = value },
                    };
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(knob), knob, "unknown search knob.");
            }
        }

        return assembly with { Label = label, Plan = plan, Parameters = parameters };
    }

    /// <summary>一行紧凑描述：`song-cut-lead-first-ms=1600 apex-raging-remaining-ms=20000`。</summary>
    public string Describe()
    {
        var parts = new List<string>(_values.Count);
        foreach (var knob in SearchKnobs.All)
        {
            if (_values.TryGetValue(knob, out var value))
                parts.Add($"{SearchKnobs.Name(knob)}={value}");
        }

        return parts.Count == 0 ? "-" : string.Join(' ', parts);
    }

    /// <summary>这个点上的一个数值；没设过返回 false。</summary>
    /// <param name="knob">旋钮。</param>
    /// <param name="value">值。</param>
    public bool TryGet(SearchKnob knob, out long value) => _values.TryGetValue(knob, out value);

    /// <summary>同样的点换一个旋钮的值（不修改本对象）。</summary>
    /// <param name="knob">旋钮。</param>
    /// <param name="value">新值。</param>
    public SearchPoint With(SearchKnob knob, long value)
    {
        var copy = new Dictionary<SearchKnob, long>(_values) { [knob] = value };
        return new SearchPoint(copy);
    }

    private static IReadOnlyList<SongAxisStep> ReplaceSongLead(IReadOnlyList<SongAxisStep> axis, int index, long leadMs)
    {
        if (index >= axis.Count)
        {
            throw new InvalidDataException(
                $"the assembly's song axis has {axis.Count} entries; cannot set the entry at index {index}.");
        }

        var copy = axis.ToArray();
        copy[index] = copy[index] with { CutLeadMs = leadMs };
        return copy;
    }

    private static IReadOnlyList<BurstHeadStep> ReplaceBurstOffset(IReadOnlyList<BurstHeadStep> head, uint actionId, int offset)
    {
        for (var i = 0; i < head.Count; i++)
        {
            if (head[i].ActionId != actionId)
                continue;

            var copy = head.ToArray();
            copy[i] = copy[i] with { GcdOffset = offset };
            return copy;
        }

        throw new InvalidDataException(
            $"the assembly's burst head has no step for action {actionId}; the knob cannot be applied.");
    }

    private static InvalidDataException MissingApex(SearchKnob knob) => new(
        $"knob '{SearchKnobs.Name(knob)}' needs an apex hold step, but the assembly has none.");

    // 织入格是窗头项的第二个可调轴：偏移说"第几个 GCD"，它说"这个 GCD 的第几格"。
    private static bool IsWeaveSlot(SearchKnob knob) => knob is
        SearchKnob.WeaveSlotRaging or SearchKnob.WeaveSlotBattleVoice
        or SearchKnob.WeaveSlotRadiantFinale or SearchKnob.WeaveSlotBarrage;

    private static IReadOnlyList<BurstHeadStep> ReplaceBurstWeaveSlot(
        IReadOnlyList<BurstHeadStep> head,
        uint actionId,
        int weaveSlot)
    {
        for (var i = 0; i < head.Count; i++)
        {
            if (head[i].ActionId != actionId)
                continue;

            var copy = head.ToArray();
            copy[i] = copy[i] with { WeaveSlot = weaveSlot };
            return copy;
        }

        throw new InvalidDataException(
            $"the assembly's burst head has no step for action {actionId}; the knob cannot be applied.");
    }

    private static uint ActionOf(SearchKnob knob) => knob switch
    {
        SearchKnob.BurstHeadOffsetRaging or SearchKnob.WeaveSlotRaging => SearchKnobs.RagingStrikesId,
        SearchKnob.BurstHeadOffsetBattleVoice or SearchKnob.WeaveSlotBattleVoice => SearchKnobs.BattleVoiceId,
        SearchKnob.BurstHeadOffsetRadiantFinale or SearchKnob.WeaveSlotRadiantFinale => SearchKnobs.RadiantFinaleId,
        SearchKnob.BurstHeadOffsetBarrage or SearchKnob.WeaveSlotBarrage => SearchKnobs.BarrageId,
        _ => throw new ArgumentOutOfRangeException(nameof(knob), knob, "not a burst-head knob."),
    };
}
