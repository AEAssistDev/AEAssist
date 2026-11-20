namespace AEAssist4.JobFacts.Codegen;

/// <summary>
/// 入口：从 `facts.json` 生成 `Facts.g.cs`，或逐字节校验已提交的生成物。
/// 只认 JSON schema，不引用业务程序集；只生成事实表，不生成手写的 `BardDefaults`。
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 0 || IsHelp(args[0]))
        {
            PrintHelp();
            return 0;
        }

        var generate = string.Equals(args[0], "--generate", StringComparison.Ordinal);
        var verify = string.Equals(args[0], "--verify", StringComparison.Ordinal);
        if (!generate && !verify)
        {
            Console.Error.WriteLine($"unknown command '{args[0]}' (expected --generate or --verify).");
            return 2;
        }

        var input = FactsCodegen.DefaultInput;
        var output = FactsCodegen.DefaultOutput;
        var inputSeen = false;
        var outputSeen = false;
        for (var index = 1; index < args.Length; index++)
        {
            var argument = args[index];
            if (IsHelp(argument))
            {
                PrintHelp();
                return 0;
            }

            if (argument.StartsWith("--in=", StringComparison.Ordinal))
            {
                if (inputSeen)
                {
                    Console.Error.WriteLine("--in was given twice.");
                    return 2;
                }

                input = argument["--in=".Length..];
                inputSeen = true;
                continue;
            }

            if (argument.StartsWith("--out=", StringComparison.Ordinal))
            {
                if (outputSeen)
                {
                    Console.Error.WriteLine("--out was given twice.");
                    return 2;
                }

                output = argument["--out=".Length..];
                outputSeen = true;
                continue;
            }

            Console.Error.WriteLine($"unknown option '{argument}' (expected --in=<facts.json> / --out=<Facts.g.cs>).");
            return 2;
        }

        if (Directory.Exists(input))
            input = Path.Combine(input, "facts.json");

        return generate
            ? FactsCodegen.Generate(input, output)
            : FactsCodegen.Verify(input, output);
    }

    private static bool IsHelp(string argument) =>
        string.Equals(argument, "--help", StringComparison.Ordinal)
        || string.Equals(argument, "-h", StringComparison.Ordinal)
        || string.Equals(argument, "help", StringComparison.Ordinal);

    private static void PrintHelp()
    {
        Console.WriteLine("""
            AEAssist4.JobFacts.Codegen

              --generate [--in=<acr>/artifacts/codegen/facts.json] [--out=<acr>/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs]
                                      Generate Facts.g.cs from a brd-facts-v1 JSON.
              --verify   [--in=<acr>/artifacts/codegen/facts.json] [--out=<acr>/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs]
                                      Regenerate in memory and compare byte-for-byte.
                                      Missing input -> "nothing to verify", exit 0;
                                      stale/missing generated file -> exit 1.

            Defaults are resolved against the directory holding AEAssist.ACR.sln (this half of the
            repository), so the tool works from any working directory and travels with acr/.
              --help                  This text.

            Boundary: BCL only (System.Text.Json is part of the runtime). No ProjectReference to
            AEAssist4 / Simulation / BardAI: the generator knows JSON schemas, not business types.
            B5 does not replace SimulatedActionSpecs.BardDefaults; that is X3.
            """);
    }
}
