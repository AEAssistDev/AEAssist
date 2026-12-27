using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 验证后台保存尚未结束时的临时目录清理。
public sealed class TemporaryDirectoryTests
{
    [Fact]
    public void DisposeRemovesTheDirectoryWhenAnExclusiveWriterFinishes()
    {
        using var directory = new TemporaryDirectory();
        using var file = File.Open(Path.Combine(directory.Path, "settings.tmp"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var release = new System.Threading.Timer(_ => file.Dispose(), null, 100, Timeout.Infinite);

        directory.Dispose();

        Assert.False(Directory.Exists(directory.Path));
    }
}
