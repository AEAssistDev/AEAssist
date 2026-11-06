using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 把 <see cref="BardDirective"/> 翻译成"这发动作现在在不在域里、要不要抢先打"。
///
/// <para>
/// 它只做翻译，不改状态、不看世界。所有"现在能不能打"的判据仍在
/// <c>BardPlanningKernel.IsLegal</c> 里——把两件事压进一个函数会让"域里没有"与"打不出去"
/// 变成同一个原因，审计时分不清是 L2 蓄着还是机制不允许。
/// </para>
/// </summary>
public static class DirectiveApplier
{
    /// <summary>这一发在当前指挥下的裁定；不在任何组里的动作一律放行。</summary>
    public static BardDirectiveVerdict Judge(in BardDirective directive, int actionId)
    {
        var group = BardDirectiveGroups.GroupOf(actionId);
        if (group is BardDirectiveGroup.None)
            return BardDirectiveVerdict.Allow;

        var on = directive.Has(group);
        return BardDirectiveGroups.ModeOf(group) == BardDirectiveMode.Fire
            ? (on ? BardDirectiveVerdict.Fire : BardDirectiveVerdict.Skip)
            : (on ? BardDirectiveVerdict.Allow : BardDirectiveVerdict.Skip);
    }
}

