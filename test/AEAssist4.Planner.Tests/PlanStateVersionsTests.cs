using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// 状态版本的四个分量（<c>docs/contracts/planner-v1.md</c> "状态"）与**约束版本的派生**。
///
/// <para>
/// 契约要求"约束集的版本要能直接导出状态里的约束版本分量——这个联结必须是代码而不是约定"。
/// 约定式实现的失效方式很安静：某个调用点忘了在改约束之后递增状态版本，缓存就拿着对得上的键
/// 复用一个不该复用的方案。那类 bug 不会抛、不会报错，只会偶尔给出一份过期计划。
/// </para>
/// <para>
/// 所以这里的断言不看"版本号是多少"，只看**改约束之后 <c>CanReusePlanWith</c> 必须变成假**，
/// 且三条改动路径（加、整批替换、紧急覆盖）都得如此。
/// </para>
/// </summary>
public sealed class PlanStateVersionsTests
{
    // 造一个能放进集合的合法约束。
    private static PlanConstraint Ban(int subject, string source) =>
        PlanConstraint.Create(
            PlanConstraintKind.ActionBan,
            PlanHardness.Hard,
            PlanConstraintOwnership.Automatic,
            subject,
            startMs: 0,
            endMs: 10_000,
            source);

    /// <summary>零值版本互等，且能互相复用（同一个空世界）。</summary>
    [Fact]
    public void InitialVersionsReuseEachOther()
    {
        Assert.True(PlanStateVersions.Initial.CanReusePlanWith(PlanStateVersions.Initial));
        Assert.Equal(0, PlanStateVersions.Initial.StateVersion);
        Assert.Equal(0, PlanStateVersions.Initial.ConstraintVersion);
    }

    /// <summary>**加一条约束**必须让缓存不可复用：状态版本未变，约束版本已变。</summary>
    [Fact]
    public void AddingAConstraintInvalidatesReuse()
    {
        var set = new PlanConstraintSet();
        var versions = PlanStateVersions.Initial.WithConstraints(set);
        var before = versions;

        set.Add(Ban(1, "ban-1"));
        versions = versions.WithConstraints(set);

        Assert.False(versions.CanReusePlanWith(before));
        Assert.NotEqual(before.ConstraintVersion, versions.ConstraintVersion);
    }

    /// <summary>
    /// **整批替换**必须让缓存不可复用，即使新一批的条数与旧的相同。
    ///
    /// <para>
    /// 这是"只看 Version"最典型的漏法：替换把 Version 归 0，一条约束都没加就替换，
    /// 版本号会与"空集"一样。派生里编进了 Epoch，于是这种情况仍然不同。
    /// </para>
    /// </summary>
    [Fact]
    public void ReplacingTheWholeBatchInvalidatesReuseEvenWithSameCount()
    {
        var set = new PlanConstraintSet();
        set.Add(Ban(1, "ban-1"));
        var before = PlanStateVersions.Initial.WithConstraints(set);

        // 换一批同样只有一条约束，但 Epoch 已经不同。
        set.ReplaceAll([Ban(2, "ban-2")]);
        var after = PlanStateVersions.Initial.WithConstraints(set);

        Assert.False(after.CanReusePlanWith(before));
        Assert.NotEqual(before.ConstraintVersion, after.ConstraintVersion);
    }

    /// <summary>**紧急覆盖**也必须让缓存不可复用：放宽了一条约束，旧方案可能是基于"更严"的世界算的。</summary>
    [Fact]
    public void EmergencyOverrideInvalidatesReuse()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
            subject: 7, startMs: 0, endMs: 10_000, source: "player-ban"));
        var before = PlanStateVersions.Initial.WithConstraints(set);

        set.OverrideWithEmergencyPolicy(0, "boss-dying-burst");
        var after = PlanStateVersions.Initial.WithConstraints(set);

        Assert.False(after.CanReusePlanWith(before));
        Assert.NotEqual(before.ConstraintVersion, after.ConstraintVersion);
    }

    /// <summary>没改约束时派生两次结果相同：派生本身不能凭空让缓存失效（否则缓存永远不命中）。</summary>
    [Fact]
    public void UnchangedConstraintsKeepReuse()
    {
        var set = new PlanConstraintSet();
        set.Add(Ban(1, "ban-1"));

        var first = PlanStateVersions.Initial.WithConstraints(set);
        var second = PlanStateVersions.Initial.WithConstraints(set);

        Assert.True(second.CanReusePlanWith(first));
        Assert.Equal(first.ConstraintVersion, second.ConstraintVersion);
    }

    /// <summary>四个分量各自独立：任意一个不同都让缓存不可复用（不能只比其中一两个）。</summary>
    [Fact]
    public void AnyComponentDifferenceBreaksReuse()
    {
        var basis = new PlanStateVersions(StateVersion: 1, ConstraintVersion: 2, EnvironmentVersion: 3, ModelVersion: 4);

        Assert.False(basis.CanReusePlanWith(basis with { StateVersion = 9 }));
        Assert.False(basis.CanReusePlanWith(basis with { ConstraintVersion = 9 }));
        Assert.False(basis.CanReusePlanWith(basis with { EnvironmentVersion = 9 }));
        Assert.False(basis.CanReusePlanWith(basis with { ModelVersion = 9 }));
        Assert.True(basis.CanReusePlanWith(basis with { }));
    }

    /// <summary>递增单个分量只动那一个：状态推进不该顺手把约束版本也改了（那会让缓存白失效）。</summary>
    [Fact]
    public void ComponentIncrementsAreIsolated()
    {
        var basis = PlanStateVersions.Initial;

        var afterState = basis.WithNextState();
        Assert.Equal(1, afterState.StateVersion);
        Assert.Equal(basis.ConstraintVersion, afterState.ConstraintVersion);
        Assert.Equal(basis.EnvironmentVersion, afterState.EnvironmentVersion);
        Assert.Equal(basis.ModelVersion, afterState.ModelVersion);

        var afterConstraints = basis.WithNextConstraints();
        Assert.Equal(1, afterConstraints.ConstraintVersion);
        Assert.Equal(basis.StateVersion, afterConstraints.StateVersion);

        var afterEnvironment = basis.WithNextEnvironment();
        Assert.Equal(1, afterEnvironment.EnvironmentVersion);
        Assert.Equal(basis.StateVersion, afterEnvironment.StateVersion);
    }

    /// <summary>派生入口对 null 抛：静默当"版本 0"会让缓存键失去约束那一维。</summary>
    [Fact]
    public void DerivationRejectsNullConstraintSet()
    {
        Assert.Throws<ArgumentNullException>(() => PlanStateVersions.Initial.WithConstraints(null!));
    }
}
