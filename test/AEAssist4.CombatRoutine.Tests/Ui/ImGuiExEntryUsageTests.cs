using System.Reflection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// **每个 ImGuiEx primitives 入口都必须在 Core 里有真实调用点。**
//
// 这条网兑的是铺开计划 R2 那条硬规矩（"每个入口先有调用点再写"）：本库已经吃过一次
// "写了没人用"的亏——`StackAudit` 的 8 个 `Push*/Pop*` 全仓零调用，于是"DEBUG 检测栈不平衡"
// 这份能力恒真，S17 才把它整个删掉。S18 补原语时用同一条规矩筛掉了计划里的 4 个入口
// （理由写在 `src/AEAssist4.ImGuiEx/AGENTS.md` 的「故意没写的入口」表里）。
//
// 判据是**反射 + 扫源码文本**：反射拿到 `Primitives` 命名空间下所有公开静态方法，
// 再到 `src/AEAssist4` 里找 `TypeName.MethodName(`。不扫测试/模拟器——入口是给产品代码用的，
// 只有测试调它等于没有调用点（那种情况应该连入口一起删）。
//
// 已知松弛：文本里出现一次 `UiText.Label(` 就算命中，注释里写一遍也算。这与
// `HostLocalizationCoverageTests` 的口径一致（那边把理由写在 `SourceTexts` 的注释里）。
public sealed class ImGuiExEntryUsageTests
{
    [Fact]
    public void EveryPrimitiveEntryHasAProductionCallSite()
    {
        var entries = PrimitiveEntries();
        // 门槛本身要被盯住：反射一旦什么都没找到（改了命名空间、类型写成非 public），
        // 这条断言会退化成"零个入口全部通过"。
        Assert.True(entries.Count >= 20, $"Primitives entries discovered: {entries.Count} — expected at least 20.");

        var sources = SourceTexts(RepositoryRoot());
        var unused = entries
            .Where(entry => !sources.Any(text => text.Contains(entry, StringComparison.Ordinal)))
            .ToArray();

        Assert.True(unused.Length == 0,
            "Primitives entries with no production call site in src/AEAssist4: "
            + string.Join(", ", unused)
            + ". Either wire it up or delete it (see src/AEAssist4.ImGuiEx/AGENTS.md).");
    }

    // `Primitives` 命名空间下的公开静态方法，渲染成 `TypeName.MethodName(` 的形状
    // ——与源码里的调用写法一致，因此可以直接 `Contains`。
    private static List<string> PrimitiveEntries()
    {
        var entries = new List<string>();
        var library = typeof(AEAssist4.ImGuiEx.Primitives.UiText).Assembly;
        foreach (var type in library.GetExportedTypes())
        {
            if (type.Namespace != "AEAssist4.ImGuiEx.Primitives")
                continue;

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                entries.Add($"{type.Name}.{method.Name}(");
        }

        return entries;
    }

    private static string[] SourceTexts(string root)
        => Directory.GetFiles(Path.Combine(root, "src", "AEAssist4"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                           && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(File.ReadAllText)
            .ToArray();

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AEAssist4.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
