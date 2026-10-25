using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Lifecycle;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Windows;
using AEAssist4.Framework.Services;

namespace AEAssist4.CombatRoutine;

// 唯一生产 Update owner 固定采样、关联、作者交互、决策和提交的全序。
// CombatRoutine 帧协调器：发布 CombatFrame、驱动 scheduler 与 timeline。
[Service]
public sealed class CombatRoutineFrameCoordinator(
    RotationManager rotations,
    CombatRoutineHotkeys hotkeys,
    CombatRoutineService combatRoutine,
    TimelineInterpreter timeline,
    IBindingDispatcher dispatcher) : IFrameworkUpdate
{
    int IFrameworkUpdate.Priority => UpdatePriorities.CombatRoutine;

    // 首帧自动加载所有 ACR 包。以前只有用户手动点"重载全部 ACR"按钮才会加载，
    // 导致插件启动后 ACR 面板空白、倒计时触发 opener 时没有 rotation 可选。
    private bool _autoLoaded;

    public void OnFrameworkUpdate()
    {
        if (!_autoLoaded)
        {
            _autoLoaded = true;
            rotations.ReloadAll();
        }

        rotations.ProcessFrameRequests();
        combatRoutine.ProcessFrame(hotkeys, timeline, dispatcher);
    }
}
