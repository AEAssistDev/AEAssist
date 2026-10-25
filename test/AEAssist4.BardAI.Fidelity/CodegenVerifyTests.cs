using AEAssist4.BardAI.Codegen;
using Xunit;

namespace AEAssist4.BardAI.Fidelity;

/// <summary>
/// B0.5 的门：`Codegen --verify` 在**空输入**上必须打 `nothing to verify` 并退出 0；
/// 一旦有输入而生成器还没落地（B5），必须退出 2——不静默绿。
/// </summary>
public sealed class CodegenVerifyTests
{
    /// <summary>空目录（或没有三份输入）→ 0。</summary>
    [Fact]
    public void AnEmptyInputDirectoryVerifiesGreen()
    {
        var directory = NewTempDirectory();
        try
        {
            Assert.Equal(0, Program.Main(["--verify", $"--in={directory}"]));
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }

    /// <summary>有 `facts.json` 但生成器未实现 → 2（不许假绿）。</summary>
    [Fact]
    public void AnyInputIsNotGreenUntilB5()
    {
        var directory = NewTempDirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory, "facts.json"), "{}");
            Assert.Equal(2, Program.Main(["--verify", $"--in={directory}"]));
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }

    private static string NewTempDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(), "AEAssist4.BardAI.Fidelity", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void DeleteDirectory(string directory)
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}
