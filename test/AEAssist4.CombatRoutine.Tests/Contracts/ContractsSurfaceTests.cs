using System.Reflection;
using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 契约面的反射快照。它守的不是"好不好看"，而是"按旧契约编译的 ACR DLL 还能不能跑"：
// 契约由宿主 ALC 按 simple name 共享唯一类型身份，所以旧包坏的形态只有两种——IL 引用了一个
// 已经不存在的成员签名，或它实现的接口多了个抽象成员。删成员、改签名、把只读形状的新字段
// 挪成主构造参数都会改到下面渲染出来的行，于是"破坏旧包"这件事会当场变成测试失败。
// 规则与两张清单见 src/AEAssist4.CombatRoutine.Contracts/AGENTS.md 第 15 条。
//
// 纯加法同样会让它失败：那是故意的——基线的 diff 就是"这次扩大了 ABI 面"的可见证据。
// 门禁的两半在这里分家：`PublicSurfaceMatchesTheBaseline` 只读、永不写文件、也不读任何环境变量；
// 会写文件的重生成是另一条 `Explicit = true` 的路径，常规 `dotnet test` 跑不到它（只列一行 Skipped、不计入总数）。
// 这两半若是同一条：一个 `AEASSIST4_REGENERATE_CONTRACTS_SURFACE=1` 就能让它重写被跟踪的基线
// 然后零断言返回——泄漏进 CI 的环境变量因此能让整条门禁空转。
public sealed class ContractsSurfaceTests
{
    // 断言路径：永不写文件。基线不存在就是失败，不给"顺手生成一份"的余地。
    [Fact]
    public void PublicSurfaceMatchesTheBaseline()
    {
        var actual = ContractSurface.Render(typeof(IRoutinePackage).Assembly);
        var path = ContractSurface.BaselinePath();
        Assert.True(File.Exists(path), $"契约面基线不存在：{path}。用下面这条命令重生成：\n{ContractSurface.RegenerationCommand}");
        var expected = ContractSurface.Normalize(File.ReadAllText(path));
        Assert.True(expected == actual, ContractSurface.DescribeDifference(expected, actual, path));
    }

    // 门禁的第一条性质是"常规 `dotnet test` 不可能改动被跟踪的文件"。这条测试把断言路径整段跑一遍，
    // 再要求基线一字未动。mtime 那一半是承重的：`File.WriteAllText` 写回同样的内容时字节不变、
    // hash 看不见这次写，只有最后写入时间会动——而"写了、但内容碰巧一样"正是那个环境变量让门禁
    // 空转的形态（把基线重写成与渲染结果一致的内容，所以 git 与 hash 都看不出发生过什么）。
    [Fact]
    public void TheBaselineIsNotTouchedByANormalRun()
    {
        var path = ContractSurface.BaselinePath();
        Assert.True(File.Exists(path), $"契约面基线不存在：{path}。");
        var bytes = File.ReadAllBytes(path);
        var written = File.GetLastWriteTimeUtc(path);

        PublicSurfaceMatchesTheBaseline();

        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
    }

    // 重生成路径：只在显式点名时跑。`Explicit = true` 之后常规 `dotnet test` 跑不到它——
    // VSTest 那边 `--filter` 选也选不动（实测 `Total: 0`、Not Run），任何环境变量更与它无关；
    // 要跑必须经 xUnit 的 in-proc console runner 并显式带上 `-explicit only`，命令见
    // test/AEAssist4.CombatRoutine.Tests/AGENTS.md 的"重生成契约面基线"一节。
    // 它写完立刻自证"落盘的就是刚渲染的那份"，并且写出来的内容与已有基线一字不差时才算通过：
    // 基线真的变了时它照样把新基线写下来，但当场变红——写下去的那份只是证据，得人 review 之后
    // 连同测试改动一起提交。少了这条自检，一条能被误触的重生成路径就能把破坏性演化悄悄咽下去。
    [Fact(Explicit = true)]
    public void RegeneratingTheBaselineWritesTheSameContent()
    {
        var actual = ContractSurface.Render(typeof(IRoutinePackage).Assembly);
        var path = ContractSurface.BaselinePath();
        var previous = File.Exists(path) ? ContractSurface.Normalize(File.ReadAllText(path)) : null;

        File.WriteAllText(path, actual);

        // 防半截写入：落盘的内容必须就是刚才渲染的那份。
        Assert.Equal(actual, ContractSurface.Normalize(File.ReadAllText(path)));

        // 基线原本不存在时没有"变了"可言，这一趟只是补一份；存在时就必须与渲染结果一致。
        if (previous is not null)
        {
            Assert.True(previous == actual,
                $"基线已按当前契约面重写：{path}\n"
                + "下面是这次重生成改掉的形状，确认无误后连同测试改动一起提交，再跑一遍就绿了。\n"
                + ContractSurface.DescribeDifference(previous, actual, path));
        }
    }
}

// 渲染规则：每个公开类型一行头 + 每个公开成员一行，全部按序数排序，保证同一份契约永远渲染成同一段文本。
// 成员里包含 record struct 生成的 `Deconstruct` / `Equals` / `op_Equality` 与构造函数——它们正是旧 IL 会碰的部分。
internal static class ContractSurface
{
    private const string BaselineFileName = "ContractsSurface.txt";

    // 重生成命令：它必须真的能跑（实测过），所以不能写成 `dotnet test --filter`。
    // 那条路走不通：VSTest 下 `--filter` 既选不中 `[Fact(Skip = …)]`（照样 Skipped），
    // 也选不中 `[Fact(Explicit = true)]`（Total: 0）——只有 in-proc console runner 的
    // `-explicit only` 能把显式测试真正执行起来。
    internal const string RegenerationCommand =
        "dotnet run --project test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 -- "
        + "-explicit only -method '*RegeneratingTheBaselineWritesTheSameContent*'";

    // 职业包 ABI（`src/AEAssist4.JobPack.Contracts`）那一份的重生成入口：同一套渲染规则，
    // 同一个测试工程与同一种命令风格，只是断言的程序集与基线文件不同。
    internal const string JobPackRegenerationCommand =
        "dotnet run --project test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 -- "
        + "-explicit only -method '*RegeneratingTheJobPackBaselineWritesTheSameContent*'";

    public static string Render(Assembly assembly)
    {
        var builder = new StringBuilder();
        foreach (var type in assembly.GetExportedTypes().OrderBy(x => x.FullName, StringComparer.Ordinal))
        {
            builder.Append(KindOf(type)).Append(' ').Append(type.FullName).Append('\n');
            if (type.IsEnum)
                foreach (var value in type.GetFields(BindingFlags.Public | BindingFlags.Static).OrderBy(x => x.GetRawConstantValue()))
                    builder.Append("  enum ").Append(value.Name).Append(" = ").Append(value.GetRawConstantValue()).Append('\n');
            foreach (var member in Members(type).OrderBy(x => x, StringComparer.Ordinal))
                builder.Append("  ").Append(member).Append('\n');
        }
        return builder.ToString();
    }

    // 基线放在源码树里（不是输出目录），这样它随仓库入库、能被 review。
    // 从输出目录往上找到仓库根（含 AEAssist4.sln 的那一级）。
    public static string BaselinePath(string fileName = BaselineFileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AEAssist4.sln")))
                return Path.Combine(directory.FullName, "test", "AEAssist4.CombatRoutine.Tests", fileName);
            directory = directory.Parent;
        }
        return Path.Combine(AppContext.BaseDirectory, fileName);
    }

    // git 的换行转换不该让这条测试红：两边都归一成 \n 再比。
    public static string Normalize(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    public static string DescribeDifference(string expected, string actual, string path, string regenerationCommand = RegenerationCommand)
    {
        var expectedLines = expected.Split('\n').ToHashSet(StringComparer.Ordinal);
        var actualLines = actual.Split('\n').ToHashSet(StringComparer.Ordinal);
        var missing = actualLines.Where(x => !expectedLines.Contains(x) && x.Length > 0).OrderBy(x => x, StringComparer.Ordinal).Take(20);
        var removed = expectedLines.Where(x => !actualLines.Contains(x) && x.Length > 0).OrderBy(x => x, StringComparer.Ordinal).Take(20);

        var builder = new StringBuilder();
        builder.AppendLine($"契约面与基线不一致：{path}");
        builder.AppendLine("—— 基线里有、现在没有了（旧 ACR 很可能就在这里炸，属于破坏性演化）：");
        builder.AppendLine(string.Join('\n', removed));
        builder.AppendLine("—— 现在有、基线里没有（纯加法也要把基线一起更新）：");
        builder.AppendLine(string.Join('\n', missing));
        builder.AppendLine("确认无误后用下面这条命令重生成基线，让它进同一个提交：");
        builder.AppendLine(regenerationCommand);
        return builder.ToString();
    }

    private static IEnumerable<string> Members(Type type)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var member in type.GetMembers(flags))
        {
            var line = member switch
            {
                ConstructorInfo constructor => $"ctor({Parameters(constructor.GetParameters())})",
                // 属性/事件访问器（get_X、add_X）是 special name，跳过；运算符（op_Equality…）也是，但必须留着。
                MethodInfo method when !method.IsSpecialName || method.Name.StartsWith("op_", StringComparison.Ordinal)
                    => $"method {Format(method.ReturnType)} {method.Name}{GenericArguments(method)}({Parameters(method.GetParameters())})",
                PropertyInfo property
                    => $"property {Format(property.PropertyType)} {property.Name} {{ {(property.GetMethod is null ? "" : "get; ")}{(property.SetMethod is null ? "" : "set; ")}}}",
                EventInfo @event => $"event {Format(@event.EventHandlerType!)} {@event.Name}",
                // 枚举成员上一段专门渲染过（带值），这里跳过；嵌套类型会有自己的类型块。
                FieldInfo field when !type.IsEnum => $"field {Format(field.FieldType)} {field.Name}",
                _ => null
            };
            if (line is not null)
                yield return line;
        }
    }

    // 参数类型各自的形参名也进快照：改名字对二进制兼容没影响，但它会让 diff 变吵，
    // 所以这里反过来利用它——同一次改动里名字变了，说明签名确实被人碰过，值得看一眼。
    private static string Parameters(ParameterInfo[] parameters) => string.Join(", ", parameters.Select(parameter =>
    {
        var modifier = parameter.ParameterType.IsByRef ? parameter.IsOut ? "out " : parameter.IsIn ? "in " : "ref " : "";
        return $"{modifier}{Format(parameter.ParameterType)} {parameter.Name}";
    }));

    private static string GenericArguments(MethodInfo method) => method.IsGenericMethod
        ? $"<{string.Join(", ", method.GetGenericArguments().Select(x => x.Name))}>"
        : "";

    private static string Format(Type type)
    {
        if (type.IsByRef) return Format(type.GetElementType()!);
        if (type.IsArray) return $"{Format(type.GetElementType()!)}[]";
        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Nullable<>)) return $"{Format(type.GetGenericArguments()[0])}?";
            var name = definition.FullName ?? definition.Name;
            return $"{name[..name.IndexOf('`')]}<{string.Join(", ", type.GetGenericArguments().Select(Format))}>";
        }
        return type.FullName ?? type.Name;
    }

    private static string KindOf(Type type) => type.IsInterface ? "interface" : type.IsEnum ? "enum" : type.IsValueType ? "struct" : "class";
}
