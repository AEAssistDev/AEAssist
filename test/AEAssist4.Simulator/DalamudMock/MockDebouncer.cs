using Dalamud.Utility;

namespace AEAssist4.Simulator.DalamudMock;

// IDebouncer 的模拟实现：每次 Debounce 重置定时器，延迟到期后执行一次动作。
public sealed class MockDebouncer(TimeSpan delay, Action action) : IDebouncer
{
    private CancellationTokenSource? _pending;

    public bool IsPending => _pending != null;

    public void Debounce()
    {
        Cancel();
        var cts = new CancellationTokenSource();
        _pending = cts;
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(delay, cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            if (_pending != cts)
                return;
            _pending = null;
            action();
        });
    }

    public void Cancel()
    {
        _pending?.Cancel();
        _pending = null;
    }

    public void Dispose() => Cancel();
}
