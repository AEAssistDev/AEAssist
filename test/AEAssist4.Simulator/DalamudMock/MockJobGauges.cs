using Dalamud.Game.ClientState.JobGauge.Types;
using Dalamud.Plugin.Services;

namespace AEAssist4.Simulator.DalamudMock;

// IJobGauges 的模拟实现。
public class MockJobGauges : IJobGauges
{
    public nint Address => nint.Zero;

    public T Get<T>() where T : JobGaugeBase => throw new NotImplementedException();
}
