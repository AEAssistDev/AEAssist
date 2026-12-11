using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;

namespace AEAssist4.CombatRoutine.Tests;

// 绑定派发的录制替身：记录派发次数与 `(Name, Invoker)` 序列。
public sealed class RecordingDispatcher : IBindingDispatcher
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
