using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>策略参数 JSON 写出（UTF-8 无 BOM，缩进，数值用 System.Text.Json 的往返格式）。</summary>
public static class LearnedDaggerModelWriter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>把模型与词表写成文档。<paramref name="name"/> 为 "p2c-baseline" 或 "round1" 之类的标识。</summary>
    public static void Write(string path, string name, LearnedPolicyModel model, LearnedPolicyCandidateVocabulary vocabulary, ulong seed)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(vocabulary);
        var document = new LearnedDaggerModelDocument(
            LearnedDaggerConstants.ModelSchema,
            name,
            model.CandidateCount,
            model.Features,
            $"0x{seed:X}",
            vocabulary.Keys,
            model.Weights,
            model.Bias);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(document, Options), new UTF8Encoding(false));
    }
}
