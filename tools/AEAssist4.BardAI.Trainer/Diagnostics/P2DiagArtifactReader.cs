using System.Text.Json;

namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>只读读取既有 P2 产物的两个字段：P2-d 模型的词表键、P2-c 报告的闭环中位。</summary>
public static class P2DiagArtifactReader
{
    /// <summary>读取 round1-model.json 的 VocabularyKeys（按存储顺序）。</summary>
    public static IReadOnlyList<string> ReadVocabularyKeys(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!File.Exists(path))
            throw new FileNotFoundException("round1 model not found", path);
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement
            .GetProperty("VocabularyKeys")
            .EnumerateArray()
            .Select(element => element.GetString() ?? throw new InvalidDataException("null vocabulary key"))
            .ToList();
    }

    /// <summary>读取 p2c-report.json 的 ClosedLoopRatio.Median（P2-c 闭环中位，复现基准）。</summary>
    public static double ReadP2cClosedLoopMedian(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!File.Exists(path))
            throw new FileNotFoundException("p2-c report not found", path);
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.GetProperty("ClosedLoopRatio").GetProperty("Median").GetDouble();
    }
}
