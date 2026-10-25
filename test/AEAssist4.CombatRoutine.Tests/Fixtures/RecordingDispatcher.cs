using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;

namespace AEAssist4.CombatRoutine.Tests;

// 绑定派发的录制替身（S16）：记次数，也记每一发的 (名字, invokerKey)。
//
// 三处调用点原先各持一份：两处只要计数（"这次没派发"用 0 断言），一处要比对派发序列。
// 合并取并集——只数次数的那边不看列表，行为不变；而"断言同一份 dispatch 序列"那条用例要的正是列表。
internal sealed class RecordingDispatcher : IBindingDispatcher
{
    public int Dispatches { get; private set; }

    public List<(string Name, string? Invoker)> Dispatched { get; } = [];

    public BindingDispatchResult Dispatch(Binding binding, PackageSessionKey? sessionKey = null, string? invokerKey = null)
    {
        Dispatches++;
        Dispatched.Add((binding.Name, invokerKey));
        return new BindingDispatchResult(BindingDispatchOutcome.Accepted);
    }
}
