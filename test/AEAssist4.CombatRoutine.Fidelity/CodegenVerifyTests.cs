using AEAssist4.BardAI.Codegen;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>B5 的 Codegen 门：空输入绿；有输入但生成物缺失/被改 → 1；生成后 → 0。</summary>
public sealed class CodegenVerifyTests
{
    private const string MinimalFacts = """
        {
          "schema": "brd-facts-v1",
          "version": 1,
          "gameVersion": "7.5",
          "factsHash": "test",
          "actions": [],
          "statuses": [],
          "gauge": {
            "songDurationMs": 45000,
            "songCycleMs": 120000,
            "dotTickMs": 3000,
            "dotDurationMs": 45000,
            "soulVoiceMax": 100,
            "repertoireMax": { "magesBallad": 0, "armysPaeon": 4, "wanderersMinuet": 3 },
            "songProcPerTick": 0.8
          }
        }
        """;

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

    [Fact]
    public void AMissingGeneratedFileIsNotGreen()
    {
        var directory = NewTempDirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory, "facts.json"), MinimalFacts);
            Assert.Equal(1, Program.Main([
                "--verify", $"--in={directory}",
                $"--out={Path.Combine(directory, "Facts.g.cs")}"]));
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }

    [Fact]
    public void AGeneratedFileThatWasHandEditedIsRejected()
    {
        var directory = NewTempDirectory();
        try
        {
            var input = Path.Combine(directory, "facts.json");
            var output = Path.Combine(directory, "Facts.g.cs");
            File.WriteAllText(input, MinimalFacts);
            Assert.Equal(0, Program.Main(["--generate", $"--in={input}", $"--out={output}"]));
            Assert.Equal(0, Program.Main(["--verify", $"--in={input}", $"--out={output}"]));
            File.AppendAllText(output, "\n// hand edit\n");
            Assert.Equal(1, Program.Main(["--verify", $"--in={input}", $"--out={output}"]));
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }

    private static string NewTempDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(), "AEAssist4.CombatRoutine.Fidelity", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void DeleteDirectory(string directory)
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}
