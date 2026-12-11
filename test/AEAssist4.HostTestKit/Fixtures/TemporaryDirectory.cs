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
        if (Directory.Exists(Path))
            Directory.Delete(Path, true);
    }
}
