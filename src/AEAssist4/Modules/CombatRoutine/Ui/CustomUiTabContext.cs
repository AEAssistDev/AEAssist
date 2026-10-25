using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine.Ui;

// 交给 ACR 自定义 tab 的文案解析面。作者引用不到 App（那是 Core 的），所以本地化文案只能由宿主代查；
// 这个类无状态，整进程一个实例就够——CombatRoutineModule 直接持有它，不必进 DI。
internal sealed class CustomUiTabContext : ICustomUiTabContext
{
    // 词条查不到时 App.Loc 原样返回 id，与契约里写的回退一致。
    public string Resolve(string textId) => App.Loc(textId);

    public string Resolve(string textId, params object?[] args) => App.Loc(textId, args);
}
