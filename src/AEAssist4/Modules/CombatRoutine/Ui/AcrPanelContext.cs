using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine.Ui;

// 交给 ACR 独立面板的绘制上下文：提供只读文案解析与弹出态标记。
internal sealed class AcrPanelContext(bool isPoppedOut) : IAcrPanelContext
{
    public bool IsPoppedOut { get; } = isPoppedOut;

    public string Resolve(string textId) => App.Loc(textId);

    public string Resolve(string textId, params object?[] args) => App.Loc(textId, args);
}
