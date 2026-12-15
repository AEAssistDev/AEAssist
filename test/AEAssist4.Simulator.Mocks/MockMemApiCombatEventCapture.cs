using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.Simulator.Mocks;

/// <summary>模拟环境下的空实现事件采集器（不挂接原生游戏钩子，避免调用 MockGameInteropProvider）。</summary>
internal sealed class MockMemApiCombatEventCapture : IMemApiCombatEventCapture
{
    public void Start() { }

    public void Stop() { }

    public int CopyPendingEvents(Span<CombatEvent> destination, out bool overflowed)
    {
        overflowed = false;
        return 0;
    }

    public void AdvancePublished(int count) { }
}
