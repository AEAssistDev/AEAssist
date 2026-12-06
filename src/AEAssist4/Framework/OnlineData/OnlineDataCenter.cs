using System.Collections.Immutable;
using System.Net.Http;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;
using Dalamud.Plugin;

using System.Diagnostics.CodeAnalysis;
namespace AEAssist4.Framework.OnlineData;

// 宿主的后台在线数据中心。集中声明资源，消费者只读取已验证的不可变快照。
[Service]
[SuppressMessage("AEAssist4", "AEAS0010",
    Justification = "Downloads run on background tasks; only immutable snapshots reach the framework thread.")]
public sealed class OnlineDataCenter(IDalamudPluginInterface pluginInterface) : IDisposable
{
    private const string RawResourceRoot = "https://raw.githubusercontent.com/aeassist-acr/Resource/main/";
    private const string DamageVfxResourceRoot = "https://raw.githubusercontent.com/AEAssistDev/Resources/main/";
    internal const string AoeActionsFile = "AoeActions.json";
    internal const string TankDeathSentenceFile = "TankDeathSentence.json";
    internal const string InvincibleStatusFile = "InvincibleStatus.json";
    internal const string NoCastingStatusFile = "NoCastingStatus.json";
    internal const string MultiHitSharedVfxFile = "MultiHitSharedVfx.json";
    internal const string SharedDamageVfxFile = "SharedDamageVfx.json";
    internal const string SpreadDamageVfxFile = "SpreadDamageVfx.json";
    internal const string TankBusterVfxFile = "TankBusterVfx.json";
    private readonly OnlineJsonResource<ImmutableHashSet<uint>> _aoeActions = CreateIdList(pluginInterface, AoeActionsFile);
    private readonly OnlineJsonResource<ImmutableHashSet<uint>> _tankDeathSentence = CreateIdList(pluginInterface, TankDeathSentenceFile);
    private readonly OnlineJsonResource<ImmutableHashSet<uint>> _invincibleStatus = CreateIdList(pluginInterface, InvincibleStatusFile);
    private readonly OnlineJsonResource<ImmutableHashSet<uint>> _noCastingStatus = CreateIdList(pluginInterface, NoCastingStatusFile);
    private readonly OnlineJsonResource<ImmutableHashSet<string>> _multiHitSharedVfx = CreateVfxList(pluginInterface, MultiHitSharedVfxFile);
    private readonly OnlineJsonResource<ImmutableHashSet<string>> _sharedDamageVfx = CreateVfxList(pluginInterface, SharedDamageVfxFile);
    private readonly OnlineJsonResource<ImmutableHashSet<string>> _spreadDamageVfx = CreateVfxList(pluginInterface, SpreadDamageVfxFile);
    private readonly OnlineJsonResource<ImmutableHashSet<string>> _tankBusterVfx = CreateVfxList(pluginInterface, TankBusterVfxFile);
    private readonly HttpClient _client = new()
    {
        Timeout = TimeSpan.FromSeconds(10),
        MaxResponseContentBufferSize = 256 * 1024
    };
    private readonly CancellationTokenSource _shutdown = new();
    private Task? _worker;
    private bool _disposed;

    /// <summary>来自在线资源或其有效缓存的AoE动作 ID。尚无有效名单时为 null。</summary>
    public IReadOnlySet<uint>? AoeActions => _aoeActions.Current;

    /// <summary>来自在线资源或其有效缓存的坦克死刑动作 ID。尚无有效名单时为 null。</summary>
    public IReadOnlySet<uint>? TankDeathSentence => _tankDeathSentence.Current;

    /// <summary>来自在线资源或其有效缓存的无敌状态 ID。尚无有效名单时为 null。</summary>
    public IReadOnlySet<uint>? InvincibleStatus => _invincibleStatus.Current;

    /// <summary>要求本地玩家停手的状态 ID。尚无有效在线名单或缓存时为 null。</summary>
    public IReadOnlySet<uint>? NoCastingStatus => _noCastingStatus.Current;

    internal OnlineResourceSnapshot<ImmutableHashSet<uint>> AoeActionsSnapshot => _aoeActions.Snapshot;
    internal OnlineResourceSnapshot<ImmutableHashSet<uint>> TankDeathSentenceSnapshot => _tankDeathSentence.Snapshot;
    internal OnlineResourceSnapshot<ImmutableHashSet<uint>> InvincibleStatusSnapshot => _invincibleStatus.Snapshot;
    internal OnlineResourceSnapshot<ImmutableHashSet<uint>> NoCastingStatusSnapshot => _noCastingStatus.Snapshot;
    internal OnlineResourceSnapshot<ImmutableHashSet<string>> MultiHitSharedVfxSnapshot => _multiHitSharedVfx.Snapshot;
    internal OnlineResourceSnapshot<ImmutableHashSet<string>> SharedDamageVfxSnapshot => _sharedDamageVfx.Snapshot;
    internal OnlineResourceSnapshot<ImmutableHashSet<string>> SpreadDamageVfxSnapshot => _spreadDamageVfx.Snapshot;
    internal OnlineResourceSnapshot<ImmutableHashSet<string>> TankBusterVfxSnapshot => _tankBusterVfx.Snapshot;

    internal bool HasDamageVfx => _multiHitSharedVfx.Current is not null || _sharedDamageVfx.Current is not null
        || _spreadDamageVfx.Current is not null || _tankBusterVfx.Current is not null;

    internal DamageMarkerKind ClassifyDamageVfx(string path) => ClassifyDamageVfx(path,
        _multiHitSharedVfx.Current, _sharedDamageVfx.Current, _spreadDamageVfx.Current, _tankBusterVfx.Current);

    internal static DamageMarkerKind ClassifyDamageVfx(string path, IReadOnlySet<string>? multiHitShared,
        IReadOnlySet<string>? shared, IReadOnlySet<string>? spread, IReadOnlySet<string>? tankBuster)
    {
        // 连续分摊路径可能命中普通分摊前缀；分散名单也与普通分摊名单有重叠。
        if (MatchesPrefix(path, multiHitShared))
            return DamageMarkerKind.MultiHitStack;
        if (MatchesPrefix(path, tankBuster))
            return DamageMarkerKind.TankBuster;
        if (MatchesPrefix(path, spread))
            return DamageMarkerKind.Spread;
        return MatchesPrefix(path, shared) ? DamageMarkerKind.Stack : DamageMarkerKind.None;
    }

    private static bool MatchesPrefix(string path, IReadOnlySet<string>? prefixes)
    {
        if (prefixes is null)
            return false;
        foreach (var prefix in prefixes)
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    internal void Start()
    {
        if (_worker is not null || _disposed)
            return;

        var cancellationToken = _shutdown.Token;
        _worker = Task.Run(() => Task.WhenAll(
            _aoeActions.RunAsync(_client, cancellationToken).AsTask(),
            _tankDeathSentence.RunAsync(_client, cancellationToken).AsTask(),
            _invincibleStatus.RunAsync(_client, cancellationToken).AsTask(),
            _noCastingStatus.RunAsync(_client, cancellationToken).AsTask(),
            _multiHitSharedVfx.RunAsync(_client, cancellationToken).AsTask(),
            _sharedDamageVfx.RunAsync(_client, cancellationToken).AsTask(),
            _spreadDamageVfx.RunAsync(_client, cancellationToken).AsTask(),
            _tankBusterVfx.RunAsync(_client, cancellationToken).AsTask()));
    }

    private static OnlineJsonResource<ImmutableHashSet<uint>> CreateIdList(IDalamudPluginInterface pluginInterface, string fileName) =>
        new(new Uri(RawResourceRoot + fileName), Path.Combine(pluginInterface.GetPluginConfigDirectory(), "OnlineData", fileName),
            static ids => ids.Count > 0 && !ids.Contains(0));

    private static OnlineJsonResource<ImmutableHashSet<string>> CreateVfxList(IDalamudPluginInterface pluginInterface, string fileName) =>
        new(new Uri(DamageVfxResourceRoot + fileName), Path.Combine(pluginInterface.GetPluginConfigDirectory(), "OnlineData", fileName),
            IsValidVfxList);

    internal static bool IsValidVfxList(ImmutableHashSet<string> paths) => paths.Count is > 0 and <= 1024
        && paths.All(static path => path is { Length: > 4 and < 256 }
            && path.StartsWith("vfx/", StringComparison.OrdinalIgnoreCase)
            && !path.EndsWith('/') && !path.Contains("..", StringComparison.Ordinal)
            && path.All(static ch => char.IsAsciiLetterOrDigit(ch) || ch is '/' or '_' or '-' or '.'));

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _shutdown.Cancel();
        var workerStopped = true;
        try
        {
            // 卸载路径：在线资源的 HTTP 请求最长可能挂几十秒，这里最多等 2 秒就放手，
            // 让取消中的请求在后台自行收尾——不能在框架线程上无限期等。
            if (_worker is { } worker && !worker.Wait(TimeSpan.FromSeconds(2)))
            {
                workerStopped = false;
                CoreLogger.Warning("Online data worker did not stop within 2 s; deferring transport and cache disposal until worker completion");
                _ = worker.ContinueWith(
                    _ => DisposeCachesAndTransport(),
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }
        catch (Exception exception)
        {
            CoreLogger.Warning($"Online data worker stopped with an error: {exception.Message}");
        }

        if (workerStopped)
            DisposeCachesAndTransport();
    }

    private void DisposeCachesAndTransport()
    {
        try
        {
            var disposeCaches = Task.WhenAll(
                _aoeActions.DisposeAsync().AsTask(),
                _tankDeathSentence.DisposeAsync().AsTask(),
                _invincibleStatus.DisposeAsync().AsTask(),
                _noCastingStatus.DisposeAsync().AsTask(),
                _multiHitSharedVfx.DisposeAsync().AsTask(),
                _sharedDamageVfx.DisposeAsync().AsTask(),
                _spreadDamageVfx.DisposeAsync().AsTask(),
                _tankBusterVfx.DisposeAsync().AsTask());
            disposeCaches.Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception exception)
        {
            CoreLogger.Warning($"Online data cache disposal failed: {exception.Message}");
        }
        finally
        {
            try { _shutdown.Dispose(); }
            catch (ObjectDisposedException) { }
            try { _client.Dispose(); }
            catch (ObjectDisposedException) { }
        }
    }
}
