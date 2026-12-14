using Microsoft.CodeAnalysis;

namespace AEAssist4.Analyzers;

/// <summary>
/// 类型符号的轻量值标识（完全限定名、最外层命名空间与嵌套可见显示名），供源生成器增量缓存与代码生成复用。
/// </summary>
internal readonly record struct TypeName(string Fqn, string Namespace, string Name)
{
    private static readonly SymbolDisplayFormat FqnFormat = SymbolDisplayFormat.FullyQualifiedFormat;

    private static readonly SymbolDisplayFormat NestedDisplayFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    public static TypeName From(INamedTypeSymbol symbol) => new(
        symbol.ToDisplayString(FqnFormat),
        ContainingNamespaceOf(symbol),
        DisplayNameOf(symbol));

    // 嵌套类型（`Outer.Inner`）的命名空间走"取最外层那个类型"的写法。
    // `symbol.ContainingNamespace` 对嵌套类型本来返回的就是最外层类型的命名空间
    // （`Sample.Deep.Outer+Middle+Inner` → `Sample.Deep`），这里保留防御性写法，
    // 保证命名空间与 DisplayNameOf 的层级口径一致。
    private static string ContainingNamespaceOf(INamedTypeSymbol symbol)
    {
        var outermost = symbol;
        while (outermost.ContainingType is { } outer)
            outermost = outer;

        return outermost.ContainingNamespace.IsGlobalNamespace
            ? string.Empty
            : outermost.ContainingNamespace.ToDisplayString();
    }

    // 不带 `global::` 的可用名：非嵌套就是简单名（生成的 `using` 靠它），
    // 嵌套类型则必须是 `Outer.Inner` —— 若恒用 symbol.Name，嵌套的 [Service]/[Module]
    // 会生成裸 `Inner`，在命名空间层根本不存在 → CS0246。
    private static string DisplayNameOf(INamedTypeSymbol symbol) =>
        symbol.ToDisplayString(NestedDisplayFormat);
}
