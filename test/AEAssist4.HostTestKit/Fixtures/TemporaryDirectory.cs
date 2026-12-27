namespace AEAssist4.CombatRoutine.Tests;

// 测试临时目录：`%TEMP%\<category>\<guid>`，释放时递归清理；删除前先判存在以免拆卸误抛。
public sealed class TemporaryDirectory : IDisposable
{
    public TemporaryDirectory(string category = "AEAssist4.Tests")
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), category, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        var deadline = Environment.TickCount64 + 10_000;
        for (var delayMs = 10; Directory.Exists(Path); delayMs = Math.Min(250, delayMs * 2))
        {
            try
            {
                Directory.Delete(Path, recursive: true);
                return;
            }
            catch (IOException ex) when (OperatingSystem.IsWindows()
                && (ex.HResult & 0xffff) is 32 or 33 or 145)
            {
                // 清理目录时，最后一次后台保存可能短暂占用或重命名文件。
                var remainingMs = deadline - Environment.TickCount64;
                if (remainingMs <= 0)
                    throw;
                Thread.Sleep((int)Math.Min(delayMs, remainingMs));
            }
        }
    }
}
