using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// 提交门：一个 intent 此刻能不能交出去。调度器提交与优先级请求选择共用同一判定。
internal static class ExecutionWindowGates
{
    public static bool HoldsCast(ActionKind kind, long? castTimeMs) =>
        kind is ActionKind.Gcd or ActionKind.Ogcd && castTimeMs is > 0;

    public static bool HoldsCast(ICombatFrame frame, ActionIntent intent) =>
        HoldsCast(intent.Kind, FrameQuery.Action(frame, intent.ActionKey)?.CastTimeMs);

    // 共通能力技可以在 GCD 空闲时使用；GCD 转动时仍受常规织入容量和动画锁约束。
    public static bool AllowsFrameworkOgcd(in ExecutionWindow window, in ExecutionHostState state, bool allowPrePull = false)
        => window.OgcdQueueOpen && !window.ClosedForCycle && (allowPrePull || window.PrePullOpenMs is not > 0)
            && (window.CanSubmitOgcd || state.GcdRemainingMs == 0 && window.SubmittedReservations == 0);

    public static bool AllowsFrameworkAction(ActionIntent intent, in ExecutionWindow window, in ExecutionHostState state)
        => intent.Lane == ActionLane.Gcd
            ? window.PrePullOpenMs is not > 0 && Allows(intent, window)
            : AllowsFrameworkOgcd(window, state, intent.PrePull);

    // 判定顺序是关闸 → lane 队列 → 插槽容量 → 插槽时机。
    //   关闸：plan 要求本 GCD 周期不再出任何动作，谁都别放。
    //   容量：plan 步骤的序列布局本身就是它的容量声明——一个 GCD 后面跟三个 oGCD，那就是要占三个插槽，
    //         所以 plan 只受物理上限约束；常规决策（规则/优先级请求/utility）按宿主两插/三插配置封顶。
    //   时机：SecondHalf 要等后半段相位；后半段一开，本周期剩下的插槽都按 Asap 处理。
    public static bool Allows(ActionIntent intent, ExecutionWindow window, bool planStep = false)
    {
        if (window.ClosedForCycle)
            return false;
        if (intent.Lane == ActionLane.Gcd)
            return window.CanSubmitGcd;
        if (!window.OgcdQueueOpen)
            return false;
        // 常规决策按 `CanSubmitOgcd`（已扣掉本周期已用插槽）；plan 步骤的序列布局本身就是容量声明，
        // 只看"从此刻起还插不插得下"，不再拿整周期总数和已用数相减。
        if (!planStep && !window.CanSubmitOgcd
            && !(intent is { Lane: ActionLane.Ogcd, AllowIdleOgcd: true } && window.CanSubmitIdleOgcd))
            return false;
        if (planStep && window.WeavesThatFit <= 0)
            return false;
        return intent.Weave == WeaveTiming.Asap || window.SecondHalfOpen;
    }
}
