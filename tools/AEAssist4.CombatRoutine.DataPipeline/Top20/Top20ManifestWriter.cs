using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AEAssist4.CombatRoutine.DataPipeline.Top20;

/// <summary>
/// 清单发布：先算 dataset hash，再写 `<out>.staging`，最后一步原子替换到目标路径。
/// 读者只会看到「上一版完整清单」或「这一版完整清单」，不会读到写了一半的混合代。
/// </summary>
public static class Top20ManifestWriter
{
    /// <summary>写出清单并返回带上 datasetHash 的副本；发布失败时目标文件保持原样。</summary>
    public static Top20Manifest Publish(Top20Manifest manifest, string outPath)
    {
        var fullPath = Path.GetFullPath(outPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var published = manifest with { DatasetHash = ComputeDatasetHash(manifest) };
        var json = JsonSerializer.Serialize(published, Options);

        var staging = fullPath + ".staging";
        File.WriteAllText(staging, json, Utf8NoBom);
        File.Move(staging, fullPath, overwrite: true);
        return published;
    }

    /// <summary>dataset hash 只覆盖「行 + 排除 + 声明 + 划分 + 源文件 hash」，不含时间戳与派生门禁。</summary>
    public static string ComputeDatasetHash(Top20Manifest manifest)
    {
        var digestInput = new ManifestDigestInput(
            manifest.Schema,
            manifest.Version,
            manifest.Source.Files,
            manifest.Sets,
            manifest.Rows,
            manifest.Exclusions,
            manifest.Splits);
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(digestInput, Options));
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    /// <summary>清单 JSON 的序列化选项：与其他 Data 命令一致（camelCase、缩进）。</summary>
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>参与 dataset hash 的字段集合。</summary>
    private sealed record ManifestDigestInput(
        string Schema,
        int Version,
        IReadOnlyList<Top20SourceFile> Files,
        IReadOnlyList<Top20SetSection> Sets,
        IReadOnlyList<Top20ManifestRow> Rows,
        IReadOnlyList<Top20Exclusion> Exclusions,
        Top20SplitSection Splits);
}
