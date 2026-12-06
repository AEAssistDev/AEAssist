using AEAssist4.Simulation;
using Dalamud.Plugin.Services;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace AEAssist4.Simulator.DalamudMock;

// 副本开始状态由世界快照供给，模拟器不发送 Dalamud 副本事件。
internal sealed class MockDutyState(SimulatedCombatWorld world) : IDutyState
{
    public bool IsDutyStarted => world.Encounter.IsDutyStarted == true;
    public RowRef<ContentFinderCondition> ContentFinderCondition => default;

    public event IDutyState.DutyStartedDelegate DutyStarted { add { } remove { } }
    public event IDutyState.DutyWipedDelegate DutyWiped { add { } remove { } }
    public event IDutyState.DutyRecommencedDelegate DutyRecommenced { add { } remove { } }
    public event IDutyState.DutyCompletedDelegate DutyCompleted { add { } remove { } }
}
