using System.Collections.Immutable;
using System.Net.Http;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;
using Dalamud.Plugin;

namespace AEAssist4.Framework.OnlineData;

// 宿主的后台在线数据中心。集中声明资源，消费者只读取已验证的不可变快照。
[Service]
public sealed class OnlineDataCenter(IDalamudPluginInterface pluginInterface) : IDisposable
{
    private const string RawResourceRoot = "https://raw.githubusercontent.com/aeassist-acr/Resource/main/";
    internal const string AoeActionsFile = "AoeActions.json";
    internal const string TankDeathSentenceFile = "TankDeathSentence.json";
    private readonly OnlineJsonResource<ImmutableHashSet<uint>> _aoeActions = CreateActionList(pluginInterface, AoeActionsFile);
    private readonly OnlineJsonResource<ImmutableHashSet<uint>> _tankDeathSentence = CreateActionList(pluginInterface, TankDeathSentenceFile);
    private readonly HttpClient _client = new()
    {
        Timeout = TimeSpan.FromSeconds(10),
        MaxResponseContentBufferSize = 256 * 1024
    };
    private readonly CancellationTokenSource _shutdown = new();
    private Task? _worker;
    private bool _disposed;

    /// <summary>来自在线资源或其有效缓存的群攻动作 ID。尚无有效名单时为 null。</summary>
    public IReadOnlySet<uint>? AoeActions => _aoeActions.Current;

    /// <summary>来自在线资源或其有效缓存的坦克死刑动作 ID。尚无有效名单时为 null。</summary>
    public IReadOnlySet<uint>? TankDeathSentence => _tankDeathSentence.Current;

    internal OnlineResourceSnapshot<ImmutableHashSet<uint>> AoeActionsSnapshot => _aoeActions.Snapshot;
    internal OnlineResourceSnapshot<ImmutableHashSet<uint>> TankDeathSentenceSnapshot => _tankDeathSentence.Snapshot;

    internal void Start()
    {
        if (_worker is not null || _disposed)
            return;

        var cancellationToken = _shutdown.Token;
        _worker = Task.Run(() => Task.WhenAll(
            _aoeActions.RunAsync(_client, cancellationToken).AsTask(),
            _tankDeathSentence.RunAsync(_client, cancellationToken).AsTask()));
    }

    private static OnlineJsonResource<ImmutableHashSet<uint>> CreateActionList(IDalamudPluginInterface pluginInterface, string fileName) =>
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
            _worker?.GetAwaiter().GetResult();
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
