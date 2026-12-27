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
        for (var attempt = 0; Directory.Exists(Path); attempt++)
        {
            try
            {
                Directory.Delete(Path, recursive: true);
                return;
            }
            catch (IOException ex) when (OperatingSystem.IsWindows() && attempt < 8
                && (ex.HResult & 0xffff) is 32 or 33 or 145)
            {
                // 清理目录时，最后一次后台保存可能短暂占用或重命名文件。
                Thread.Sleep(10 << attempt);
            }
        }
    }
}
