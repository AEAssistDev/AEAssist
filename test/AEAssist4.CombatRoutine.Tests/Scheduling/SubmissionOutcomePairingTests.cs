using AEAssist4.CombatRoutine.Contracts;
using Xunit;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;

namespace AEAssist4.CombatRoutine.Tests;

// 接受回收的配对前提：规则返回的每个 intent，恰好收到一次 `OnSubmissionFailed`（未提交）
// 或一次终态 `OnExecutionEvent`（已成 attempt）；被拒的那一发不会挤占后续 intent 的回调。
// benchmark 若要按提交顺序配对接受结果，这条必须先成立（见 readings.md round 15）。
public sealed partial class CombatSchedulerTests
{
    [Fact]
    public void EveryReturnedIntentReceivesExactlyOneOutcomeInOrder()
    {
        var scheduler = new CombatScheduler();
        // 第二个请求被宿主拒绝（未成 attempt），第一、三个接受。
        var host = new ScriptedAcceptHost([true, false, true]);
        var rotation = new OutcomeRecordingRotation([10u, 11u, 12u]);

        for (var step = 0; step < 3; step++)
        {
            var now = 100 + step * 2_500;
            WithFrame(frame => scheduler.ExecuteFrame(frame, State(now, gcd: 2_500, duration: 2_500), host, rotation, true, false), nowMs: now);
        }

        // 被拒的 11 走 OnSubmissionFailed；10、12 成 attempt 并在同一批次里各有一条终态事件。
        Assert.Equal([11u], rotation.SubmissionFailedIds);
        // 被拒的 11 不产生 attempt；成功的 10、12 按提交顺序各产生一条 attempt，动作 id 与顺序都要对上。
        Assert.Equal([10u, 12u], scheduler.Attempts.Select(attempt => attempt.ActualId).ToArray());
    }

    /// <summary>按调用序号给出 accept / reject；超出脚本长度时接受。</summary>
    private sealed class ScriptedAcceptHost(bool[] accept) : IActionExecutionHost
    {
        private int _index;

        public FrozenSubmission Freeze(ActionIntent intent, CombatFrame frame) =>
            new(ContractErrorCode.None, uint.Parse(intent.ActionKey.Value.AsSpan(7)), AEAssist4.Framework.MemApi.ResolvedActionTarget.ForObjectId(7));

        public ContractErrorCode ValidateLive(ActionIntent intent, uint actualId, AEAssist4.Framework.MemApi.ResolvedActionTarget target) => ContractErrorCode.None;

        public bool Request(ActionIntent intent, uint actualId, AEAssist4.Framework.MemApi.ResolvedActionTarget target)
        {
            var ok = _index >= accept.Length || accept[_index];
            _index++;
            return ok;
        }
    }

    /// <summary>逐次返回脚本里的动作 id，并记录两条回调各收到哪些 id。</summary>
    private sealed class OutcomeRecordingRotation(IReadOnlyList<uint> ids) : TestRotation(Intent(99)), IRotationCallbackHost
    {
        private int _index;

        public List<uint> ExecutionEventIds { get; } = [];

        public List<uint> SubmissionFailedIds { get; } = [];

        public override ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
        {
            if (_index >= ids.Count)
                return ResolverResult.NoDecision;
            return ResolverResult.Execute(Intent(ids[_index++]));
        }

        public override void OnExecutionEvent(ExecutionEvent value, ICombatFrame frame)
        {
            if (value.Kind == ExecutionEventKind.AttemptTransition && value.AttemptState is ActionAttemptState.Confirmed or ActionAttemptState.Rejected or ActionAttemptState.TimedOut)
                ExecutionEventIds.Add(value.AttemptId is { } id ? (uint)id.Sequence : 0u);
        }

        void IRotationCallbackHost.OnSubmissionFailed(ActionCatalogKey actionKey, ContractErrorCode errorCode, ICombatFrame frame) =>
            SubmissionFailedIds.Add(uint.Parse(actionKey.Value.AsSpan(7)));
    }
}



