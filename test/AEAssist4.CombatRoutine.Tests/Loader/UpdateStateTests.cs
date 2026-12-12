using AEAssist4.Loader.Updater;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Loader;

// 更新状态持久化：跨重启保留受管文件与哈希缓存，损坏时隔离并从空状态开始。
public sealed class UpdateStateTests
{
    [Fact]
    public void SaveAndLoadRoundTripsManagedFilesAndStamps()
    {
        using var temp = new TemporaryDirectory();
        var store = new UpdateStateStore(temp.Path);
        var state = new UpdateState
        {
            ReleaseVersion = "2026.12.12.1425",
            ReleaseId = "abc123",
            RuntimeRoot = temp.Path,
            ManagedFiles = ["Core/AEAssist4.dll"],
        };
        state.LocalFiles["Core/AEAssist4.dll"] = new LocalFileStamp
        {
            Size = 10,
            MtimeUtcTicks = 123456,
            Sha256 = "ABCDEF",
        };

        store.Save(state);
        var loaded = store.Load();

        Assert.Equal("2026.12.12.1425", loaded.ReleaseVersion);
        Assert.Equal(new[] { "Core/AEAssist4.dll" }, loaded.ManagedFiles);
        var stamp = Assert.Single(loaded.LocalFiles);
        Assert.Equal("Core/AEAssist4.dll", stamp.Key);
        Assert.Equal(123456, stamp.Value.MtimeUtcTicks);
    }

    [Fact]
    public void CorruptStateIsQuarantinedAndLoadsEmpty()
    {
        using var temp = new TemporaryDirectory();
        var store = new UpdateStateStore(temp.Path);
        File.WriteAllText(store.StatePath, "{ not json");

        var loaded = store.Load();

        Assert.Empty(loaded.ManagedFiles);
        Assert.Empty(loaded.LocalFiles);
        Assert.NotEmpty(Directory.EnumerateFiles(temp.Path, "runtime-state.json.corrupt-*"));
    }

    [Fact]
    public void PendingApplyRoundTrips()
    {
        using var temp = new TemporaryDirectory();
        var store = new UpdateStateStore(temp.Path);
        var state = new UpdateState();
        var pending = new PendingApply
        {
            BackupDirectory = Path.Combine(temp.Path, "RuntimeBackup", "r1"),
            Entries =
            [
                new PendingApplyEntry { Path = "Core/AEAssist4.dll", Existed = true, BackupPath = "backup/AEAssist4.dll" },
            ],
        };

        store.SavePendingApply(pending, state);
        var loaded = store.Load();

        var entry = Assert.Single(loaded.PendingApply!.Entries);
        Assert.Equal("Core/AEAssist4.dll", entry.Path);
        Assert.True(entry.Existed);
    }
}
