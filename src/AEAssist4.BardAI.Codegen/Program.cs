namespace AEAssist4.BardAI.Codegen;

/// <summary>
/// `AEAssist4.BardAI.Codegen` 的入口（B0.5 工程脚手架）：构建期把 `facts` / `prices` / `thresholds`
/// 的 JSON 生成 `*.g.cs` 并核对哈希。**不引用业务程序集**——它只认 JSON schema；schema 变了它该编译失败
/// （见 `docs/ai-acr/target-architecture.md` 的「两条边界」）。
///
/// 这一轮只有 `--verify` 的两态：默认输入目录 `artifacts/codegen` 不存在或没有三份输入
/// （`facts.json` / `prices.json` / `thresholds-*.json`）时打 `nothing to verify` 并退出 0（B0.5 的门）；
/// 有输入时**还没实现生成**，打原因并退出 2——不静默绿。生成逻辑与 `*.g.cs` 落点等 B5 再定。
/// </summary>
public static class Program
{
    /// <summary>`--verify` 没给 `--in` 时的默认输入目录（相对当前工作目录，CI 在仓库根跑）。</summary>
    public const string DefaultInputDirectory = "artifacts/codegen";

    /// <summary>输入文件名：固定两份 + 任意 `thresholds-*.json`。</summary>
    private static readonly string[] FixedInputNames = ["facts.json", "prices.json"];

    /// <summary>入口：`--verify [--in=&lt;dir&gt;]` / `--help`。</summary>
    public static int Main(string[] args)
    {
        if (args.Length == 0 || IsHelp(args[0]))
        {
            PrintHelp();
            return 0;
        }

        if (string.Equals(args[0], "--verify", StringComparison.Ordinal))
            return Verify(args);

        Console.Error.WriteLine($"unknown command '{args[0]}' (expected --verify).");
        return 2;
    }

    /// <summary>
    /// `--verify`：空输入 = 0（B0.5 的门）；有输入但生成器还没落地 = 2。
    /// 参数坏（未知开关 / 重复 `--in`）= 2。
    /// </summary>
    private static int Verify(string[] args)
    {
        var inputDirectory = DefaultInputDirectory;
        var inputSpecified = false;
        for (var index = 1; index < args.Length; index++)
        {
            var argument = args[index];
            if (IsHelp(argument))
            {
                PrintHelp();
                return 0;
            }

            if (!argument.StartsWith("--in=", StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"unknown --verify option '{argument}' (expected --in=<dir>).");
                return 2;
            }

            if (inputSpecified)
            {
                Console.Error.WriteLine("--in was given twice.");
                return 2;
            }

            inputDirectory = argument["--in=".Length..];
            inputSpecified = true;
            if (string.IsNullOrWhiteSpace(inputDirectory))
            {
                Console.Error.WriteLine("--in needs a directory.");
                return 2;
            }
        }

        var fullPath = Path.GetFullPath(inputDirectory);
        var inputs = FindInputs(fullPath);
        if (inputs.Count == 0)
        {
            Console.WriteLine("nothing to verify");
            return 0;
        }

        Console.Error.WriteLine(
            $"codegen --verify: found {inputs.Count} input file(s) under {inputDirectory}; "
            + "generation lands with B5 (not implemented in the B0.5 scaffold).");
        return 2;
    }

    // 输入只扫顶层：`facts.json` / `prices.json` / `thresholds-*.json`。目录不存在 = 空输入。
    private static IReadOnlyList<string> FindInputs(string directory)
    {
        if (!Directory.Exists(directory))
            return [];
        var inputs = new List<string>(4);
        for (var index = 0; index < FixedInputNames.Length; index++)
        {
            var path = Path.Combine(directory, FixedInputNames[index]);
            if (File.Exists(path))
                inputs.Add(path);
        }

        inputs.AddRange(Directory.GetFiles(directory, "thresholds-*.json", SearchOption.TopDirectoryOnly));
        inputs.Sort(StringComparer.Ordinal);
        return inputs;
    }

    private static bool IsHelp(string argument) =>
        string.Equals(argument, "--help", StringComparison.Ordinal)
        || string.Equals(argument, "-h", StringComparison.Ordinal)
        || string.Equals(argument, "help", StringComparison.Ordinal);

    private static void PrintHelp()
    {
        Console.WriteLine("""
            AEAssist4.BardAI.Codegen

              --verify [--in=<dir>]   Check that generated sources match the JSON inputs.
                                      Default --in=artifacts/codegen.
                                      No inputs found  -> print "nothing to verify", exit 0 (B0.5 gate).
                                      Inputs found     -> exit 2 until B5 implements generation.
              --help                  This text.

            Boundary: BCL only (System.Text.Json is part of the runtime). No ProjectReference to
            AEAssist4 / Simulation / BardAI: the generator knows JSON schemas, not business types.
            """);
    }
}
