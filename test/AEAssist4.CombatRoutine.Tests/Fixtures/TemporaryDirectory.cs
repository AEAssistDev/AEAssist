namespace AEAssist4.CombatRoutine.Tests;

// 测试用的临时目录（S16）：`%TEMP%\<category>\<guid>`，`using` 结束即递归删除。
//
// 以前这里有 15 份手写副本（`TemporaryDirectory` × 14 + `TempDir` × 1），差别只有子目录名前缀与
// "删之前判不判存在"两处。**保留判存在**是有意的：`Directory.Delete` 对已删除的目录抛
// `DirectoryNotFoundException`，那是一个与用例无关的拆卸失败——共用一份就不该让它冒出来。
//
// 隔离靠叶子那层 GUID，不靠前缀；`category` 只是让人在 `%TEMP%` 里认得出这是哪一套测试留下的。
internal sealed class TemporaryDirectory : IDisposable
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
