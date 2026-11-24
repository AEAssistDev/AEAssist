using System.Collections.Immutable;
using System.Net.Http;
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
    internal const string AoeActionsFile = "AoeActions.json";
    internal const string TankDeathSentenceFile = "TankDeathSentence.json";
    internal const string InvincibleStatusFile = "InvincibleStatus.json";
    internal const string NoCastingStatusFile = "NoCastingStatus.json";
    private readonly OnlineJsonResource<ImmutableHashSet<uint>> _aoeActions = CreateIdList(pluginInterface, AoeActionsFile);
    private readonly OnlineJsonResource<ImmutableHashSet<uint>> _tankDeathSentence = CreateIdList(pluginInterface, TankDeathSentenceFile);
    private readonly OnlineJsonResource<ImmutableHashSet<uint>> _invincibleStatus = CreateIdList(pluginInterface, InvincibleStatusFile);
    private readonly OnlineJsonResource<ImmutableHashSet<uint>> _noCastingStatus = CreateIdList(pluginInterface, NoCastingStatusFile);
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

    internal void Start()
    {
        if (_worker is not null || _disposed)
            return;

        var cancellationToken = _shutdown.Token;
        _worker = Task.Run(() => Task.WhenAll(
            _aoeActions.RunAsync(_client, cancellationToken).AsTask(),
            _tankDeathSentence.RunAsync(_client, cancellationToken).AsTask(),
            _invincibleStatus.RunAsync(_client, cancellationToken).AsTask(),
            _noCastingStatus.RunAsync(_client, cancellationToken).AsTask()));
    }

    private static OnlineJsonResource<ImmutableHashSet<uint>> CreateIdList(IDalamudPluginInterface pluginInterface, string fileName) =>
        new(new Uri(RawResourceRoot + fileName), Path.Combine(pluginInterface.GetPluginConfigDirectory(), "OnlineData", fileName),
            static ids => ids.Count > 0 && !ids.Contains(0));

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _shutdown.Cancel();
        try
        {
            // 卸载路径：在线资源的 HTTP 请求最长可能挂几十秒，这里最多等 2 秒就放手，
            // 让取消中的请求在后台自行收尾——不能在框架线程上无限期等。
            if (_worker is { } worker && !worker.Wait(TimeSpan.FromSeconds(2)))
                CoreLogger.Warning("Online data worker did not stop within 2 s; abandoning it");
        }
        catch (Exception exception)
        {
            CoreLogger.Warning($"Online data worker stopped with an error: {exception.Message}");
        }
        finally
        {
            _shutdown.Dispose();
            _client.Dispose();
        }
    }
}
