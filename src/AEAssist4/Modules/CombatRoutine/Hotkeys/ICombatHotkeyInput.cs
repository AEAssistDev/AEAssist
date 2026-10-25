using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Windows;
using AEAssist4.Framework.Services;
// 热键输入源接口：捕获一帧宿主输入。
namespace AEAssist4.CombatRoutine;

// 热键输入源接口：捕获一帧宿主输入供热键判定。
public interface ICombatHotkeyInput
{
    HostInputState Capture(bool isPaused, bool inCombat);
}
