using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Timeline.Validator;

/// <summary>
/// 时间轴与副本轴 JSON 的离线合法性校验：委托共享 <see cref="TimelineDocumentValidator"/>
/// 统一执行 schema v3 结构、字段取值与 schedule 语义校验。
/// </summary>
internal static class Program
{
    private const string Usage =
        "usage: AEAssist4.Timeline.Validator --file <timeline.json> [--file ...] [--dir <folder>]";

    private static int Main(string[] args)
    {
        List<string> files;
        try
        {
            if (!TryCollectFiles(args, out files, out var argumentError))
            {
                Console.Error.WriteLine(argumentError);
                Console.Error.WriteLine(Usage);
                return 2;
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"error: {exception.Message}");
            return 2;
        }

        var failed = 0;
        foreach (var file in files)
        {
            try
            {
                ValidateFile(file);
                Console.WriteLine($"OK   {file}");
            }
            catch (Exception exception) when (exception is JsonException or FormatException or InvalidDataException or IOException or UnauthorizedAccessException)
            {
                failed++;
                Console.WriteLine($"FAIL {file}: {exception.Message}");
            }
        }

        Console.WriteLine($"{files.Count - failed}/{files.Count} valid");
        return failed == 0 ? 0 : 1;
    }

    private static bool TryCollectFiles(string[] args, out List<string> files, out string error)
    {
        files = [];
        error = string.Empty;

        if (args.Length == 0)
        {
            error = "error: no input files or directories specified.";
            return false;
        }

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            string option;
            string value;

            if (argument is "--file" or "--dir")
            {
                if (index + 1 >= args.Length)
                {
                    error = $"error: missing value for option '{argument}'.";
                    return false;
                }

                option = argument;
                value = args[++index];
            }
            else if (argument.StartsWith("--file=", StringComparison.Ordinal))
            {
                option = "--file";
                value = argument["--file=".Length..];
            }
            else if (argument.StartsWith("--dir=", StringComparison.Ordinal))
            {
                option = "--dir";
                value = argument["--dir=".Length..];
            }
            else
            {
                error = $"error: unknown option '{argument}'.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                error = $"error: empty value for option '{option}'.";
                return false;
            }

            if (option == "--file")
            {
                files.Add(value);
                continue;
            }

            if (!Directory.Exists(value))
                throw new InvalidDataException($"directory not found: {value}");

            var discovered = new List<string>();
            CollectDirectoryJsonFiles(value, discovered);
            discovered.Sort(StringComparer.Ordinal);
            files.AddRange(discovered);
        }

        if (files.Count == 0)
        {
            error = "error: no timeline JSON files matched the given inputs.";
            return false;
        }

        return true;
    }

    // 递归枚举目录下的 *.json，同时跳过同目录的 `responses/` 子目录：
    // `responses/<fight-id>.json` 是应对轴信封（schema v1），不是副本轴/时间轴文档（schema v3）。
    private static void CollectDirectoryJsonFiles(string directory, List<string> target)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly))
            target.Add(file);

        foreach (var subDirectory in Directory.EnumerateDirectories(directory, "*", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(subDirectory);
            if (string.Equals(name, "responses", StringComparison.OrdinalIgnoreCase))
                continue;
            CollectDirectoryJsonFiles(subDirectory, target);
        }
    }

    private static void ValidateFile(string path)
    {
        if (!File.Exists(path))
            throw new InvalidDataException($"file not found: {path}");

        var json = File.ReadAllText(path);
        TimelineDocumentValidator.Validate(json, path, requireAcrId: false);
    }
}
