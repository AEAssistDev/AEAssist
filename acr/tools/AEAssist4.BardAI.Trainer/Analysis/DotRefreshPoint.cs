using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个「GCD 车道上伶牙俐齿是选项」的决策点：当帧规划状态整份拷贝 + 候选域（只留目录键与增益）+ 实际选择 + 命中哪道门。
/// <para>强制续期（<see cref="BardSafetyPolicy"/>）与排班续期（窗尾）不经过 <see cref="IPolicyProvider"/>，
/// 由 <see cref="DotRefreshProbeHost"/> 在 resolver 前后按计数器判定，域留空（<see cref="DomainCaptured"/> = false）。</para>
/// </summary>
internal sealed class DotRefreshPoint
{
    /// <summary>决策时刻（= 当帧状态里的 `NowMs`）。</summary>
    internal required long NowMs { get; init; }

    /// <summary>决策前的规划状态（DoT 槽、自身 buff、敌人寿命都在里面）。</summary>
    internal required PlannerState State { get; init; }

    /// <summary>是否抓到了候选域；false = 这一拍不是策略给的（强制/排班）。</summary>
    internal required bool DomainCaptured { get; init; }

    /// <summary>候选域的目录键（与 <see cref="Gains"/> 同序）。</summary>
    internal required BardAction[] Catalogs { get; init; }

    /// <summary>候选域的增益（与 <see cref="Catalogs"/> 同序）。</summary>
    internal required float[] Gains { get; init; }

    /// <summary>实际选中的候选下标；-1 = 没有选择（域没抓到或未出手）。</summary>
    internal required int SelectedIndex { get; init; }

    /// <summary>Iron Jaws 在候选域里的下标；-1 = 没有域。</summary>
    internal required int IronJawsIndex { get; init; }

    /// <summary>这一拍交出去的动作；null = 未出手。</summary>
    internal required BardAction? Pick { get; init; }

    /// <summary>命中哪道门：policy / safety / scheduled。</summary>
    internal required string Gate { get; init; }

    /// <summary>决策时 GCD 是否就绪。</summary>
    internal required bool GcdReady { get; init; }

    /// <summary>决策时的 GCD 余量（毫秒）。</summary>
    internal required long GcdRemainingMs { get; init; }

    /// <summary>这一场策略侧用的支援窗起点（估值模板由它派生，见 <see cref="BardPartyWindow.ProfileFor"/>）。</summary>
    internal required long PartyWindowStartMs { get; init; }

    /// <summary>这一拍药水是否还挂着（运行时事实，不在 <see cref="PlannerState"/> 里）；只有「此刻」的倍率乘它。</summary>
    internal required bool HasPotionBuff { get; init; }
}
