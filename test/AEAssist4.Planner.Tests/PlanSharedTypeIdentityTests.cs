using System.Reflection;
using AEAssist.ACR.Shared.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// 共享规划内核的**类型身份**门（<c>docs/plans/2026-10-30-bard-top20-refactor-review.md</c> §4.1）。
///
/// <para>
/// 共享源码以 <c>&lt;Compile Include&gt;</c> 链接进 ACR 包、本工程与 Planner.Cli，于是同一份源码在不同程序集里
/// 是两个不同的类型身份。这不影响编译，但会让"同一个名字指两个类型"变成只有人读文档时才发现的坑：
/// 两边都公开、都会被测试与桥接代码引用，而编译器只在"同一文件里同时用到"时才报错。
/// </para>
/// <para>
/// 所以这里查两件事，都不靠命名习惯：
/// </para>
/// <list type="bullet">
/// <item><description><b>全限定名不得重合</b>。这是真正会炸的那一种：两个同全限定名的类型进同一编译单元就是 CS0436，
/// 而链接进来的源码恰恰是这样被复用的。</description></item>
/// <item><description><b>短名不得与契约里那个已被占用的名字撞</b>。这一条是具体裁定，不是通用规则：
/// <c>PlanTransition</c> 已经在宿主契约里描述投递历史，共享侧叫同一个短名会让
/// `using` 顺序决定它指谁。仓库里已经存在 <c>PlanStep</c> 这样两侧同名不同义的前例，
/// 所以判据只钉这一次裁定，不做全局禁令——全局禁令会立刻红在一片既存代码上。
/// </description></item>
/// </list>
/// </summary>
public sealed class PlanSharedTypeIdentityTests
{
    private const string PlanningNamespace = "AEAssist.ACR.Shared.Planning";

    /// <summary>
    /// 共享规划内核与宿主契约不得有**全限定名**重合的公开类型。
    ///
    /// <para>
    /// 这条比"短名不同"重要得多：链接式复用带来的真实事故是两个程序集各有一份
    /// <c>Same.Namespace.PlanX</c>，然后某个测试工程同时引用两者，报 CS0436 而看不出来源。
    /// </para>
    /// </summary>
    [Fact]
    public void PlanningTypesDoNotShareAFullyQualifiedNameWithContractTypes()
    {
        var hostAssembly = typeof(PlanTransition).Assembly;
        var hostNames = FullyQualifiedNames(hostAssembly, "AEAssist4.CombatRoutine.Contracts");
        var planningNames = FullyQualifiedNames(typeof(PlanTransitionResult).Assembly, PlanningNamespace);

        Assert.NotEmpty(planningNames);
        Assert.NotEmpty(hostNames);

        var collisions = planningNames.Intersect(hostNames, StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        Assert.True(
            collisions.Length == 0,
            "planning and contract types share a fully-qualified name: " + string.Join(", ", collisions));
    }

    /// <summary>
    /// 转移结果用**自己**的类型名，不借宿主契约里那个 <c>PlanTransition</c>。
    ///
    /// <para>
    /// 判据是"共享侧没有这个短名"，而不是"两者不相等"——后者在两个程序集里天然成立，
    /// 断言它等于什么也没说。契约侧必须仍然有这个名字，否则这条门会变成空转。
    /// </para>
    /// </summary>
    [Fact]
    public void ThePlanningSideDoesNotReuseTheContractTransitionName()
    {
        // 契约侧必须仍然占用这个名字，否则这条门会变成空转。
        Assert.Equal("AEAssist4.CombatRoutine.Contracts", typeof(PlanTransition).Namespace);
        Assert.Equal("PlanTransition", typeof(PlanTransition).Name);

        var planning = typeof(PlanTransitionResult).Assembly;
        Assert.DoesNotContain(
            planning.GetExportedTypes(),
            type => type.Name == "PlanTransition");
    }

    private static HashSet<string> FullyQualifiedNames(Assembly assembly, string? namespacePrefix)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in assembly.GetExportedTypes())
        {
            if (namespacePrefix is not null
                && (type.Namespace is null || !type.Namespace.StartsWith(namespacePrefix, StringComparison.Ordinal)))
            {
                continue;
            }

            names.Add(type.FullName ?? type.Name);
        }

        return names;
    }
}
