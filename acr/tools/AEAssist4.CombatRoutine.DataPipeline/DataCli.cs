namespace AEAssist4.CombatRoutine.DataPipeline;

/// <summary>
/// 数据管道命令行的共用取值原语。两种写法都收：`--name=value` 与 `--name value`。
/// <para>
/// 存在的理由：`ingest` 与 `reference` 各有六七个参数，两处各抄一遍 <c>TryValue</c> 就会出现
/// "一个命令收 `--corpus x`、另一个只收 `--corpus=x`"这种没有理由的差异（`FactsDotClockCommand`
/// 与 `Top20AuditCommand` 各自带一份。新命令一律走这里，避免同一参数出现两种写法。
/// </para>
/// </summary>
public static class DataCli
{
    /// <summary>读一个带值选项；不匹配返回 false 且不动 <paramref name="index"/>。</summary>
    public static bool TryValue(string argument, string name, string[] args, ref int index, out string value)
    {
        ArgumentNullException.ThrowIfNull(argument);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(args);

        if (argument.StartsWith(name + "=", StringComparison.Ordinal))
        {
            value = argument[(name.Length + 1)..];
            return true;
        }

        if (string.Equals(argument, name, StringComparison.Ordinal))
        {
            if (index + 1 >= args.Length)
            {
                // 值缺失仍算"这个选项出现了"：让调用方按"给了空值"报错，而不是当成未知选项。
                value = string.Empty;
                return true;
            }

            value = args[++index];
            return true;
        }

        value = string.Empty;
        return false;
    }

    /// <summary>把一条错误写到 stderr 并返回退出码 2（参数或数据形状错误）。</summary>
    public static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }
}
