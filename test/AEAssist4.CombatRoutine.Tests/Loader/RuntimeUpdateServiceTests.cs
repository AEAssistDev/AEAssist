using System.Threading.Channels;
using AEAssist4.Loader.Updater;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Loader;

// 本地启动不应在等待框架线程加载 Core 时显示在线更新窗口。
public sealed class RuntimeUpdateServiceTests
{
    [Theory]
    [InlineData("{\"autoUpdate\":false}")]
#if DEBUG
    [InlineData(null)]
    [InlineData("{\"autoUpdate\":true,\"indexUrl\":\"invalid\"}")]
    [InlineData("{\"indexUrl\":\"invalid\"}")]
#endif
    public async Task LocalStartupNeverActivatesUpdateWindow(string? config)
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "loader.config.json");
        if (config is not null)
            File.WriteAllText(path, config);

        var core = Path.Combine(temp.Path, "Core", "AEAssist4.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(core)!);
        File.WriteAllText(core, "installed");
        Assert.True(FileHashing.TryComputeSha256(core, out var size, out var sha));
        new UpdateStateStore(temp.Path).Save(new UpdateState
        {
            RuntimeRoot = temp.Path,
            ReleaseVersion = "1.2.3",
            LocalFiles = { ["Core/AEAssist4.dll"] = new LocalFileStamp { Size = size, Sha256 = sha } },
        });

        var callbacks = Channel.CreateUnbounded<Action>();
        using var service = CreateService(temp.Path, callbacks.Writer);
        UpdateOutcome? outcome = null;
        service.Completed += result => outcome = result;

        service.Start();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (outcome is null)
        {
            var callback = await callbacks.Reader.ReadAsync(timeout.Token);
            Assert.False(service.Snapshot.IsActive);
            callback();
            Assert.False(service.Snapshot.IsActive);
        }

        Assert.False(outcome.Applied);
#if DEBUG
        Assert.Null(outcome.ReleaseVersion);
#else
        Assert.Equal("1.2.3", outcome.ReleaseVersion);
#endif
        Assert.Equal(temp.Path, outcome.RuntimeRoot);
        Assert.Equal(UpdateStage.Completed, service.Snapshot.Stage);
        Assert.Equal(config, File.Exists(path) ? File.ReadAllText(path) : null);

        // 不能通过一律隐藏更新窗口来掩盖本地 Core 加载失败。
        service.ReportCoreLoadFailure("Core load failed");
        Assert.True(service.Snapshot.IsActive);
        Assert.Equal(UpdateStage.Failed, service.Snapshot.Stage);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task QueuedCompletionIsIgnoredAfterRetryOrDispose(bool retry)
    {
        using var temp = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "loader.config.json"), """{"autoUpdate":false}""",
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        var callbacks = Channel.CreateUnbounded<Action>();
        using var service = CreateService(temp.Path, callbacks.Writer);
        var completions = 0;
        service.Completed += _ => completions++;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        service.Start();
        var old = await callbacks.Reader.ReadAsync(timeout.Token);
        if (retry) service.Retry();
        else service.Dispose();
        old();
        Assert.Equal(0, completions);
        if (retry)
        {
            var current = await callbacks.Reader.ReadAsync(timeout.Token);
            current();
            Assert.Equal(1, completions);
        }
    }

    private static RuntimeUpdateService CreateService(string directory, ChannelWriter<Action> callbacks)
    {
        var plugin = DispatchProxyStub.Create<IDalamudPluginInterface>((method, _) => method.Name switch
        {
            "GetPluginConfigDirectory" => directory,
            "get_AssemblyLocation" => new FileInfo(Path.Combine(directory, "AEAssist4.Loader.dll")),
            "get_UiLanguage" => "en",
            _ => DispatchProxyStub.Default(method.ReturnType),
        });
        var framework = DispatchProxyStub.Create<IFramework>((method, args) =>
        {
            if (method.Name != nameof(IFramework.RunOnFrameworkThread) || args?[0] is not Action callback)
                return DispatchProxyStub.Default(method.ReturnType);

            callbacks.TryWrite(callback);
            return Task.CompletedTask;
        });
        var log = DispatchProxyStub.Create<IPluginLog>((method, _) => DispatchProxyStub.Default(method.ReturnType));
        return new RuntimeUpdateService(plugin, framework, log);
    }
}
