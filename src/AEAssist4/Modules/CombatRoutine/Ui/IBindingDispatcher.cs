using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Windows;

namespace AEAssist4.CombatRoutine.Ui;

public interface IBindingDispatcher
{
    /// <summary>派发一个绑定。<paramref name="invokerKey"/> 是触发它的把手名（热键 key 等），只用于诊断来源；不传时按绑定名记。</summary>
    BindingDispatchResult Dispatch(Binding binding, PackageSessionKey? sessionKey = null, string? invokerKey = null);
    BindingDispatchResult Dispatch(PriorityRequestTemplate template, InvocationKind sourceKind, string sourceKey, PackageSessionKey? sessionKey = null) => new(BindingDispatchOutcome.Unavailable);
}
