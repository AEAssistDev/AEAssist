using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Policy;

/// <summary>
/// 把应对轴（契约侧的纯值）翻译成策略侧的 <see cref="SchedulePlan"/> 与 <see cref="BardPolicyParameters"/>。
///
/// <para>
/// 这一层是**唯一**把"文件里的动作名"变成"动作 id"的地方，所以它严格：名字不在闭集里就整份失败，
/// 不做"跳过这一项、其余照用"的容错——半份应对轴会让歌轴与窗头错位，比退回出厂排班糟得多。
/// </para>
/// <para>
/// 不翻译爆发窗口：窗口是 `BardTimeline` 的输入（"现在能不能开爆发"），不是排班项；
/// 副本轴瘦身那一步会把它的来源从时间轴换到应对轴。
/// </para>
/// </summary>
public static class BardResponseMapper
{
    /// <summary>动作名闭集：kebab 名 → 动作。写错就整份失败。</summary>
    private static readonly Dictionary<string, BardAction> ActionsByName = new(StringComparer.Ordinal)
    {
        ["wanderers-minuet"] = BardAction.WanderersMinuet,
        ["mages-ballad"] = BardAction.MagesBallad,
        ["armys-paeon"] = BardAction.ArmysPaeon,
        ["raging-strikes"] = BardAction.RagingStrikes,
        ["battle-voice"] = BardAction.BattleVoice,
        ["radiant-finale"] = BardAction.RadiantFinale,
        ["barrage"] = BardAction.Barrage,
        ["apex-arrow"] = BardAction.ApexArrow,
        ["heartbreak-shot"] = BardAction.HeartbreakShot,
        ["rain-of-death"] = BardAction.RainOfDeath,
        ["iron-jaws"] = BardAction.IronJaws,
        ["empyreal-arrow"] = BardAction.EmpyrealArrow,
        ["sidewinder"] = BardAction.Sidewinder,
        ["refulgent-arrow"] = BardAction.RefulgentArrow,
        ["resonant-arrow"] = BardAction.ResonantArrow,
        ["radiant-encore"] = BardAction.RadiantEncore,
        ["blast-arrow"] = BardAction.BlastArrow
    };

    /// <summary>把应对轴翻成排班 + 参数；任一项翻译不了就整份失败。</summary>
    /// <param name="response">应对轴。</param>
    /// <param name="plan">翻出来的排班。</param>
    /// <param name="parameters">翻出来的参数。</param>
    /// <param name="reason">失败原因（`unknown action '...'` 这类）。</param>
    public static bool TryMap(
        BardResponse response,
        out SchedulePlan plan,
        out BardPolicyParameters parameters,
        out string reason)
    {
        ArgumentNullException.ThrowIfNull(response);

        plan = SchedulePlan.Empty;
        parameters = BardPolicyParameters.Default;
        reason = string.Empty;

        var songs = new List<SongAxisStep>(response.SongAxis.Count);
        foreach (var step in response.SongAxis)
        {
            if (!TryResolve(step.Song, out var action))
            {
                reason = $"unknown song '{step.Song}'";
                return false;
            }

            songs.Add(new SongAxisStep(BardActions.Of(action).CanonicalId, step.CutLeadMs));
        }

        var head = new List<BurstHeadStep>(response.BurstHead.Count);
        foreach (var step in response.BurstHead)
        {
            if (!TryResolve(step.Action, out var action))
            {
                reason = $"unknown burst-head action '{step.Action}'";
                return false;
            }

            head.Add(new BurstHeadStep(BardActions.Of(action).CanonicalId, step.GcdOffset, step.GcdOffsetWhenHeadUnweavable));
        }

        ApexHoldStep? apexHold = null;
        if (response.ApexHold is { } hold)
        {
            apexHold = new ApexHoldStep(
                BardActions.Of(BardAction.ApexArrow).CanonicalId,
                hold.RagingRemainingAtLeastMs,
                hold.RagingCooldownBelowMs,
                hold.RagingRemainingAtLeastMsWhenHeadUnweavable,
                hold.RagingCooldownBelowMsWhenHeadUnweavable);
        }

        var burstHeadHold = new List<BurstHeadHoldStep>(response.BurstHeadHold.Count);
        foreach (var id in response.BurstHeadHold)
        {
            if (id <= 0)
            {
                reason = $"burstHeadHold holds a non-positive id {id}";
                return false;
            }

            burstHeadHold.Add(new BurstHeadHoldStep((uint)id));
        }

        plan = new SchedulePlan
        {
            SongAxis = songs,
            BurstHead = head,
            ApexHold = apexHold,
            BurstHeadHold = burstHeadHold
        };
        parameters = new BardPolicyParameters
        {
            SongCutWeaveLeadMs = response.Parameters.SongCutWeaveLeadMs,
            BurstStepSkipGraceMs = response.Parameters.BurstStepSkipGraceMs
        };
        return true;
    }

    private static bool TryResolve(string name, out BardAction action)
    {
        if (ActionsByName.TryGetValue(name, out action))
            return true;

        action = default;
        return false;
    }
}
