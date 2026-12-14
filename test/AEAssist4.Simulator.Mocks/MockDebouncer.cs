using AEAssist4.Framework.Services;
using Dalamud.Utility;

namespace AEAssist4.Simulator.Mocks;

// IDebouncer 的确定性模拟实现：锚定虚拟时钟并在 MockFramework.TriggerFrame 上单线程触发，不走 ThreadPool，完整释放 CancellationTokenSource。
public sealed class MockDebouncer : IDebouncer
{
    private readonly TimeSpan _delay;
    private readonly Action _action;
    private readonly IClock? _clock;
    private readonly MockFramework? _framework;
    private readonly object _sync = new();
    private CancellationTokenSource? _pending;
    private long _dueAtMs;
    private bool _isPending;
    private bool _disposed;

    public MockDebouncer(TimeSpan delay, Action action, IClock? clock = null, MockFramework? framework = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        _delay = delay;
        _action = action;
        _clock = clock;
        _framework = framework;
    }

    public bool IsPending
    {
        get
        {
            lock (_sync)
                return _isPending && !_disposed;
        }
    }

    public void Debounce()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            CancelLocked();
            _pending = new CancellationTokenSource();
            var delayMs = Math.Max(0L, (long)Math.Ceiling(_delay.TotalMilliseconds));
            _dueAtMs = (_clock?.ElapsedMs ?? 0L) + delayMs;
            _isPending = true;
        }
    }

    public void FlushIfDue(long nowMs)
    {
        lock (_sync)
        {
            if (!_isPending || _disposed || nowMs < _dueAtMs)
                return;
            _pending?.Dispose();
            _pending = null;
            _isPending = false;
        }

        _action();
    }

    public void Cancel()
    {
        lock (_sync)
            CancelLocked();
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;
            CancelLocked();
        }

        _framework?.UnregisterDebouncer(this);
    }

    private void CancelLocked()
    {
        if (_pending is { } cts)
        {
            _pending = null;
            cts.Cancel();
            cts.Dispose();
        }

        _isPending = false;
    }
}
