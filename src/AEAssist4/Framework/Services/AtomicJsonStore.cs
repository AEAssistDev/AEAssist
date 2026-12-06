using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.Framework.Async;
using AEAssist4.Framework.Log;

using System.Diagnostics.CodeAnalysis;
namespace AEAssist4.Framework.Services;

// 原子 JSON 加载的恢复路径：主文件 / 备份文件 / 默认值。
public enum AtomicJsonRecoveryKind : byte
{
    /// <summary>从主文件恢复。</summary>
    Main,
    /// <summary>主文件损坏时从备份文件恢复。</summary>
    Backup,
    /// <summary>两者皆不可用时回退到默认值。</summary>
    Defaults
}

// 原子 JSON 加载结果：载荷 + 修订号 + 恢复路径。
public readonly record struct AtomicJsonLoadResult<T>(
    T Payload,
    long Revision,
    AtomicJsonRecoveryKind Recovery);

// 原子 JSON 保存结果类别。
public enum AtomicJsonSaveKind : byte
{
    /// <summary>已接受入队（**不代表已落盘**：真正的 I/O 失败记进 `State.LastFailure`，不抛）。</summary>
    Accepted,
    /// <summary>存储已关闭，写入被拒绝。</summary>
    RejectedClosed,
    /// <summary>修订过旧（被更新的写循环覆盖），写入被拒绝。</summary>
    RejectedStale
}

// 原子 JSON 保存结果：类别 + 修订号。
public readonly record struct AtomicJsonSaveResult(
    AtomicJsonSaveKind Kind,
    long Revision);

// 原子 JSON 存储的持久化状态（供 UI 展示上次成功/失败修订）。
public readonly record struct AtomicJsonStoreState(
    long LastSavedRevision,
    long LastFailedRevision,
    // 上次失败原因；无失败为 null。
    string? LastFailure)
{
    /// <summary>是否发生过失败。</summary>
    public bool HasFailure => LastFailure is not null;
}

// 原子 JSON 持久化：主/备份文件 + 修订号 + 串行写循环。
[SuppressMessage("AEAssist4", "AEAS0010",
    Justification = "Own background write loop: file IO is offloaded from the framework thread on purpose.")]
[SuppressMessage("AEAssist4", "AEAS0011",
    Justification = "The gate pairs the envelope with the file inside the write loop; callers only enqueue.")]
public sealed class AtomicJsonStore<T> : IAsyncDisposable
{
    private readonly string _main;
    private readonly string _backup;
    private readonly int _currentFormatVersion;
    private readonly T _defaults;
    private readonly IReadOnlyDictionary<int, Func<T, T>> _migrations;
    private readonly JsonSerializerOptions _json;
    private readonly object _gate = new();
    private Candidate? _pending;
    private Task _writer = Task.CompletedTask;
    private bool _running;
    private long _highestQueuedRevision;
    private AtomicJsonStoreState _state;
    private bool _disposed;

    public AtomicJsonStore(string path, int currentFormatVersion, T defaults, IReadOnlyDictionary<int, Func<T, T>>? migrations = null, JsonSerializerOptions? json = null)
    {
        if (currentFormatVersion < 1) throw new ArgumentOutOfRangeException(nameof(currentFormatVersion));
        _main = path;
        _backup = path + ".bak";
        _currentFormatVersion = currentFormatVersion;
        _defaults = defaults;
        _migrations = migrations ?? new Dictionary<int, Func<T, T>>();
        _json = json is null ? new JsonSerializerOptions(JsonSerializerDefaults.Web) : new JsonSerializerOptions(json);
        _json.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    }

    // 下面这几个出口返回 ContextFreeTask：ACR 重载路径会在框架线程上同步等待这条链
    // （RotationManager 的 GetAwaiter().GetResult()），续体一旦被捕获回框架线程就是死锁。
    // 用返回类型把“不捕获”钉在签名上，调用方不必逐个记得写 ConfigureAwait(false)。
    public async ContextFreeTask<AtomicJsonLoadResult<T>> LoadAsync(CancellationToken cancellationToken = default)
    {
        var main = await TryLoadAsync(_main, AtomicJsonRecoveryKind.Main, cancellationToken).ConfigureAwait(false);
        if (main is { } validMain) return validMain;
        var backup = await TryLoadAsync(_backup, AtomicJsonRecoveryKind.Backup, cancellationToken).ConfigureAwait(false);
        return backup ?? new(_defaults, 0, AtomicJsonRecoveryKind.Defaults);
    }

    public AtomicJsonStoreState State
    {
        get { lock (_gate) return _state; }
    }

    public AtomicJsonSaveResult QueueSave(T payload, long revision, CancellationToken cancellationToken = default)
    {
        if (revision < 1) throw new ArgumentOutOfRangeException(nameof(revision));
        lock (_gate)
        {
            if (_disposed) return new(AtomicJsonSaveKind.RejectedClosed, revision);
            if (revision < _highestQueuedRevision) return new(AtomicJsonSaveKind.RejectedStale, revision);
            _pending = new(payload, revision, cancellationToken);
            _highestQueuedRevision = revision;
            // 写循环放到池线程：`CommitAsync` 的同步前段（建目录 + `new FileStream(WriteThrough)`）
            // 在框架线程上实测 ~0.9 ms，而 `QueueSave` 的调用点全是帧内热路径（改设置、拖浮层、
            // 记到新 AoE）。写循环本身单写者、顺序由锁与 `_pending` 保证，换线程不换语义。
            if (!_running)
            {
                _running = true;
                _writer = Task.Run(WriteLoopAsync);
            }
            return new(AtomicJsonSaveKind.Accepted, revision);
        }
    }

    // 等整条排队写入序列写完，不把可能出错的 writer 任务交给调用方。
    internal async ContextFreeTask SaveAsync(T payload, long revision, CancellationToken cancellationToken = default)
    {
        QueueSave(payload, revision, cancellationToken);
        await DrainAsync();
    }

    public async ContextFreeTask<AtomicJsonStoreState> DrainAsync()
    {
        while (true)
        {
            Task writer;
            lock (_gate) writer = _writer;
            await writer.ConfigureAwait(false);
            lock (_gate)
            {
                if (ReferenceEquals(writer, _writer) && !_running)
                    return _state;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_gate) _disposed = true;
        await DrainAsync();
    }

    private async Task WriteLoopAsync()
    {
        try
        {
            while (true)
            {
                Candidate candidate;
                lock (_gate)
                {
                    if (_pending is not { } next)
                    {
                        _running = false;
                        return;
                    }
                    candidate = next;
                    _pending = null;
                }
                try
                {
                    await CommitAsync(candidate, candidate.CancellationToken).ConfigureAwait(false);
                    lock (_gate)
                    {
                        if (candidate.Revision > _state.LastSavedRevision)
                        {
                            _state = _state with
                            {
                                LastSavedRevision = candidate.Revision,
                                LastFailure = candidate.Revision >= _state.LastFailedRevision ? null : _state.LastFailure
                            };
                        }
                    }
                }
                catch (Exception ex)
                {
                    // 写入失败被记录为状态，而不是未被观察的任务异常；后续排队的修订版本仍可恢复。
                    string? previousFailure;
                    string failure;
                    lock (_gate)
                    {
                        previousFailure = _state.LastFailure;
                        failure = ex.GetType().Name;
                        _state = _state with
                        {
                            LastFailedRevision = candidate.Revision,
                            LastFailure = failure
                        };
                    }

                    // 失败状态变化时打一条 Error（带文件路径与异常类型）。这是用户唯一的线索：
                    // `QueueSave` 在落盘之前就返回 Accepted，内存快照里还是刚改的新值，界面看起来
                    // 一切正常，重启才发现设置回退了——没有这条日志，失败与成功无从区分。
                    //
                    // 判"要不要打"的键是"哪个文件 + 哪种失败"这一对（`FailureKey`），取的是上一次
                    // 记录下来的状态，而不是另设一个"已经报过了"的布尔位：布尔位会把"先 IOException、
                    // 后 JsonException"这第二次**不同的**失败一起吞掉。同类型的重复失败只降到 Debug——
                    // 每次编辑都会重新拉起写循环，不挡就是刷屏，而主日志的 async sink 满了是静默丢行，
                    // 会把别的线索一起丢掉。成功一次后 LastFailure 被清成 null，下一次失败自然又算一次
                    // 变化，不需要额外复位门控。
                    //
                    // 日志在锁外打：Error 那一路 sink 是**同步落盘**的，握着 _gate 打会让框架线程上的
                    // `QueueSave` 跟着一起等。
                    if (!string.Equals(FailureKey(previousFailure), FailureKey(failure), StringComparison.Ordinal))
                        CoreLogger.Error($"JSON store write failed: {_main} ({failure})");
                    else if (CoreLogger.IsDebugEnabled)
                        CoreLogger.Debug($"JSON store write failed again: {_main} ({failure})");
                }
            }
        }
        catch
        {
            lock (_gate) _running = false;
            throw;
        }
    }

    // 失败去重的键："哪个文件 + 哪种失败"。`_main` 在实例生命周期里不变，所以这一对实际只会因
    // 失败类型变化而变化——带上路径是为了让"状态变成共享的"这类改动退化成静默丢日志时能被测试抓住。
    //
    // 两个文件是**两个 store 实例、两份 `_state`**，因此各自的第一条失败都会各打一条 Error（同一个
    // 异常类型也一样）：回归网 `RotationUiTests.TwoFilesFailingWithTheSameExceptionEachGetTheirOwnErrorLine`。
    private string FailureKey(string? failure) => failure is null ? string.Empty : $"{_main}|{failure}";

    private async Task CommitAsync(Candidate candidate, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_main);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temporary = _main + ".tmp";
        var envelope = new Envelope(_currentFormatVersion, candidate.Revision, candidate.Payload);
        // 异步释放也要 ConfigureAwait(false)：DisposeAsync 的续体同样会被捕获，
        // 而这条链正是被框架线程同步等待的那条（CA2007 会把漏写的挡成编译错误）。
        var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough);
        await using (stream.ConfigureAwait(false))
        {
            await JsonSerializer.SerializeAsync(stream, envelope, _json, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            stream.Flush(true);
        }
        if (File.Exists(_main)) File.Replace(temporary, _main, _backup, true);
        else File.Move(temporary, _main);
    }

    private async ValueTask<AtomicJsonLoadResult<T>?> TryLoadAsync(string path, AtomicJsonRecoveryKind recovery, CancellationToken cancellationToken)
    {
        try
        {
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
            await using (stream.ConfigureAwait(false))
            {
                var envelope = await JsonSerializer.DeserializeAsync<Envelope>(stream, _json, cancellationToken).ConfigureAwait(false);
                if (envelope is null || envelope.FormatVersion < 1 || envelope.FormatVersion > _currentFormatVersion || envelope.Revision < 0) return null;
                var payload = Migrate(envelope.Payload, envelope.FormatVersion, _currentFormatVersion, _migrations);
                return new(payload, envelope.Revision, recovery);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }

    public static T Migrate(T payload, int sourceVersion, int targetVersion, IReadOnlyDictionary<int, Func<T, T>> migrations)
    {
        if (sourceVersion < 1 || sourceVersion > targetVersion) throw new InvalidDataException("Unsupported store format version.");
        var current = payload;
        for (var version = sourceVersion; version < targetVersion; version++)
            current = migrations.TryGetValue(version, out var migration) ? migration(current) : throw new InvalidDataException($"Missing migration from version {version}.");
        return current;
    }
    // 内部结构：落盘 JSON 的信封。
    private sealed record Envelope(
        int FormatVersion,
        long Revision,
        T Payload);

    // 内部结构：待写回候选。
    private sealed record Candidate(
        T Payload,
        long Revision,
        CancellationToken CancellationToken);
}
