namespace AEAssist4.CombatRoutine.Tests;

// 测试用的临时目录：`%TEMP%\<category>\<guid>`，`using` 结束即递归删除。
//
// 删之前先判存在：`Directory.Delete` 对不存在的目录抛 `DirectoryNotFoundException`，
// 那是一个与用例无关的拆卸失败。
//
// 隔离靠叶子那层 GUID，不靠前缀；`category` 只是让人在 `%TEMP%` 里认得出这是哪一套测试留下的。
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
