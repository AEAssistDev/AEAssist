using System.Net;
using System.Security.Cryptography;
using System.Text;
using AEAssist4.Loader.Updater;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Loader;

// 文件应用器：下载校验、原子替换、待恢复日志、回滚与旧受管文件清理。
public sealed class UpdateInstallerTests
{
    [Fact]
    public async Task ManifestReadsAreBoundedAndReleaseTheTransport()
    {
        var payload = Encoding.UTF8.GetBytes("{}");
        using var handler = new MapHandler(new()
        {
            ["manifest.json"] = payload,
            ["oversize.json"] = new byte[UpdateManifestParser.MaxManifestBytes + 1],
        });
        using (var client = new HttpContentClient("AEAssist4.Loader.Tests", handler))
        {
            var token = TestContext.Current.CancellationToken;
            await Assert.ThrowsAsync<HttpRequestException>(() =>
                client.GetManifestAsync(new Uri("https://updates.test/oversize.json"), null, token));
            var result = await client.GetManifestAsync(new Uri("https://updates.test/manifest.json"), null, token);
            Assert.Equal(payload, result.Body);
            Assert.False(handler.Disposed);
        }
        Assert.True(handler.Disposed);
    }

    [Fact]
    public void InvalidUserAgentReleasesTheTransport()
    {
        using var handler = new MapHandler([]);
        Assert.Throws<FormatException>(() => new HttpContentClient("bad\r\nheader", handler));
        Assert.True(handler.Disposed);
    }

    [Fact]
    public async Task DownloadsVerifiesAndAppliesManifestFiles()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(Path.Combine(temp.Path, "runtime"));
        var content = Encoding.UTF8.GetBytes("core-payload");
        var handler = new MapHandler(new Dictionary<string, byte[]> { ["Core/AEAssist4.dll"] = content });
        var installer = CreateInstaller(temp.Path, handler);
        var state = new UpdateState();
        var manifest = Manifest(Entry("Core/AEAssist4.dll", "core", content));
        var plan = UpdatePlanner.Create(manifest, layout, state);

        var result = await installer.ApplyAsync(
            plan,
            state,
            new LoaderConfig(),
            new Uri("https://updates.test/"),
            null,
            TestContext.Current.CancellationToken);

        var target = Path.Combine(layout.CoreDirectory, "AEAssist4.dll");
        Assert.True(File.Exists(target));
        Assert.Equal(content, File.ReadAllBytes(target));
        Assert.Equal(1, result.DownloadedFiles);
        Assert.NotNull(state.PendingApply);
        Assert.Contains("Core/AEAssist4.dll", state.ManagedFiles);

        installer.ConfirmCoreLoaded(state, 7);

        Assert.Null(state.PendingApply);
    }

    [Fact]
    public async Task HashMismatchLeavesTargetUntouchedAndClearsPendingApply()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(Path.Combine(temp.Path, "runtime"));
        var expected = Encoding.UTF8.GetBytes("expected-payload");
        var handler = new MapHandler(new Dictionary<string, byte[]> { ["Core/AEAssist4.dll"] = Encoding.UTF8.GetBytes("tampered") });
        var installer = CreateInstaller(temp.Path, handler);
        var state = new UpdateState();
        var manifest = Manifest(Entry("Core/AEAssist4.dll", "core", expected));
        var plan = UpdatePlanner.Create(manifest, layout, state);

        await Assert.ThrowsAsync<UpdateException>(() => installer.ApplyAsync(
            plan,
            state,
            new LoaderConfig(),
            new Uri("https://updates.test/"),
            null,
            TestContext.Current.CancellationToken));

        var target = Path.Combine(layout.CoreDirectory, "AEAssist4.dll");
        Assert.False(File.Exists(target));
        Assert.Null(state.PendingApply);
        Assert.Empty(Directory.EnumerateFiles(layout.CoreDirectory, "*.tmp-*", SearchOption.AllDirectories));
    }

    [Fact]
    public void RollbackRestoresBackedUpFileAndDeletesNewFile()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(Path.Combine(temp.Path, "runtime"));
        var installer = CreateInstaller(temp.Path, new MapHandler(new Dictionary<string, byte[]>()));
        var backupRoot = Path.Combine(temp.Path, "config", "RuntimeBackup", "r1", "files", "Core");
        Directory.CreateDirectory(backupRoot);
        var backupPath = Path.Combine(backupRoot, "AEAssist4.dll");
        File.WriteAllText(backupPath, "old");

        var target = Path.Combine(layout.CoreDirectory, "AEAssist4.dll");
        var added = Path.Combine(layout.CoreDirectory, "Added.dll");
        Directory.CreateDirectory(layout.CoreDirectory);
        File.WriteAllText(target, "new");
        File.WriteAllText(added, "new");

        Assert.True(FileHashing.TryComputeSha256(backupPath, out var size, out var sha));
        var state = new UpdateState
        {
            RuntimeRoot = layout.RuntimeRoot,
            ReleaseVersion = "1.0.3",
            PendingApply = new PendingApply
            {
                HasPreviousSnapshot = true,
                PreviousReleaseVersion = "1.0.2",
                PreviousLocalFiles = { ["Core/AEAssist4.dll"] = new LocalFileStamp { Size = size, Sha256 = sha } },
                BackupDirectory = Path.Combine(temp.Path, "config", "RuntimeBackup", "r1"),
                Entries =
                [
                    new PendingApplyEntry { Path = "Core/AEAssist4.dll", Existed = true, BackupPath = backupPath },
                    new PendingApplyEntry { Path = "Core/Added.dll", Existed = false },
                ],
            },
        };

        var ok = installer.Rollback(state, layout);

        Assert.True(ok);
        Assert.Equal("old", File.ReadAllText(target));
        Assert.False(File.Exists(added));
        Assert.Null(state.PendingApply);
        Assert.Equal("1.0.2", RuntimeUpdateService.ResolveInstalledVersion(state, layout));
        File.WriteAllText(target, "zip");
        Assert.Null(RuntimeUpdateService.ResolveInstalledVersion(state, layout));
    }

    [Fact]
    public async Task DeletesOnlyPreviouslyManagedFilesMissingFromManifest()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(Path.Combine(temp.Path, "runtime"));
        Directory.CreateDirectory(layout.CoreDirectory);
        var stale = Path.Combine(layout.CoreDirectory, "Old.dll");
        File.WriteAllText(stale, "old");

        var installer = CreateInstaller(temp.Path, new MapHandler(new Dictionary<string, byte[]>()));
        var state = new UpdateState { ManagedFiles = ["Core/Old.dll"] };
        var plan = UpdatePlanner.Create(Manifest(), layout, state);

        var result = await installer.ApplyAsync(
            plan,
            state,
            new LoaderConfig(),
            new Uri("https://updates.test/"),
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal(1, result.DeletedFiles);
        Assert.False(File.Exists(stale));
    }

    [Fact]
    public async Task MigratesLegacyFlatCoreFilesIntoCoreDirectory()
    {
        using var temp = new TemporaryDirectory();
        var root = Path.Combine(temp.Path, "AEAssist4");
        var layout = RuntimeLayout.ResolveForRoot(root);
        Directory.CreateDirectory(root);
        var legacyCore = Path.Combine(root, "AEAssist4.dll");
        var legacyDependency = Path.Combine(root, "AEAssist4.Jobs.dll");
        File.WriteAllText(legacyCore, "old-core");
        File.WriteAllText(legacyDependency, "old-jobs");

        var content = Encoding.UTF8.GetBytes("new-core");
        var installer = CreateInstaller(
            temp.Path,
            new MapHandler(new Dictionary<string, byte[]> { ["Core/AEAssist4.dll"] = content }));
        var state = new UpdateState
        {
            ManagedFiles = ["Core/AEAssist4.dll", "Core/AEAssist4.Jobs.dll"],
        };
        var plan = UpdatePlanner.Create(Manifest(Entry("Core/AEAssist4.dll", "core", content)), layout, state);

        var result = await installer.ApplyAsync(
            plan,
            state,
            new LoaderConfig(),
            new Uri("https://updates.test/"),
            null,
            TestContext.Current.CancellationToken);

        var migrated = Path.Combine(root, "Core", "AEAssist4.dll");
        Assert.True(File.Exists(migrated));
        Assert.Equal(content, File.ReadAllBytes(migrated));
        Assert.False(File.Exists(legacyCore));
        Assert.False(File.Exists(legacyDependency));
        Assert.Equal(2, result.DeletedFiles);
    }

    [Fact]
    public async Task VersionSwitchRollbackRestoresDeletedStaleFileAndPreviousRelease()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(Path.Combine(temp.Path, "runtime"));
        Directory.CreateDirectory(layout.CoreDirectory);
        var stale = Path.Combine(layout.CoreDirectory, "Old.dll");
        File.WriteAllText(stale, "old");

        var content = Encoding.UTF8.GetBytes("new-core");
        var installer = CreateInstaller(
            temp.Path,
            new MapHandler(new Dictionary<string, byte[]> { ["Core/New.dll"] = content }));
        var state = new UpdateState
        {
            ReleaseVersion = "1.0.0",
            ReleaseId = "r1",
            ManagedFiles = ["Core/Old.dll"],
        };
        var manifest = new UpdateManifest
        {
            SchemaVersion = 1,
            ReleaseId = "r2",
            ReleaseVersion = "1.0.1",
            Files = [Entry("Core/New.dll", "core", content)],
        };
        var plan = UpdatePlanner.Create(manifest, layout, state);

        await installer.ApplyAsync(
            plan,
            state,
            new LoaderConfig(),
            new Uri("https://updates.test/"),
            null,
            TestContext.Current.CancellationToken);

        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(Path.Combine(layout.CoreDirectory, "New.dll")));
        Assert.Equal("1.0.1", state.ReleaseVersion);

        Assert.True(installer.Rollback(state, layout));

        Assert.Equal("old", File.ReadAllText(stale));
        Assert.False(File.Exists(Path.Combine(layout.CoreDirectory, "New.dll")));
        Assert.Equal("1.0.0", state.ReleaseVersion);
        Assert.Equal("r1", state.ReleaseId);
        Assert.Contains("Core/Old.dll", state.ManagedFiles);
        Assert.Null(state.PendingApply);
    }

    private static UpdateInstaller CreateInstaller(string root, HttpMessageHandler handler)
    {
        var configDir = Path.Combine(root, "config");
        Directory.CreateDirectory(configDir);
        return new UpdateInstaller(
            new HttpContentClient("AEAssist4.Loader.Tests", handler),
            new UpdateStateStore(configDir),
            new UpdateLog(configDir));
    }

    private static UpdateManifest Manifest(params UpdateFileEntry[] files) => new()
    {
        SchemaVersion = 1,
        ReleaseId = "r1",
        Files = [.. files],
    };

    private static UpdateFileEntry Entry(string path, string module, byte[] content) => new()
    {
        Path = path,
        Module = module,
        Size = content.Length,
        Sha256 = Convert.ToHexStringLower(SHA256.HashData(content)),
    };

    private sealed class MapHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> _files;

        public bool Disposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }

        public MapHandler(Dictionary<string, byte[]> files)
        {
            _files = files;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var key = request.RequestUri?.AbsolutePath.TrimStart('/') ?? string.Empty;
            if (!_files.TryGetValue(key, out var bytes))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
                {
                    RequestMessage = request,
                });
            }

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new ByteArrayContent(bytes),
            };
            response.Content.Headers.ContentLength = bytes.Length;
            return Task.FromResult(response);
        }
    }
}
