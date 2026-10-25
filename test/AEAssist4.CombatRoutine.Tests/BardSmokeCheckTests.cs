using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulator;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// `--bard-smoke` 的起手前置：**一个 ACR 包都没加载时必须非零退出**。
//
// 这条命令以前在这里是无声的：缺包时 `BardScenarioController.Attach` 只写一句 `LastOperation`、不抛，
// 十个场景于是退回"当前选中的 rotation"（`<none>`）全部安静跑完——退出码 0、stdout 与 stderr 都是空的。
// 它就在发布门禁里（`docs/combat-routine-release-baseline.md` 第 3 步），而那个绿灯不证明包在：
// 把 `Output/ACR/` 清空逐条实跑时，另外两条模拟器命令都非零退出并点名缺哪个包，只有它照样 exit 0。
//
// **判据是加载状态，不是动作数**。所以这里钉的是"`LoadedRotations` 为空 → 抛"以及它的反面
// "有包在 → 不抛"：包在、某个场景本来就无事可做是**合法结果**，正是这条命令要覆盖的形状，
// 按"提交了几个动作"判会把它一起变成红的。判定逻辑在 `BardSmokeCheck.RequireLoadedPackages`，
// 窗口那条路每帧调的就是它（`SimulatorWindow.OnRenderFrame` 的 `--bard-smoke` 分支）。
public class BardSmokeCheckTests
{
    private const string AcrRoot = @"C:\fake\Output\ACR";

    // 缺包：当场抛，消息照 `CombatSmokeCheck.RequireRotation` 的口径把话说全——点名"什么都没有"、
    // 给出 ACR 根目录、给出下一步要 build 哪个包。只说"没有 rotation"在 CI 里等于要人再读一遍源码。
    [Fact]
    public void NoLoadedPackageFailsTheCommand()
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => BardSmokeCheck.RequireLoadedPackages(Snapshot([])));

        // 前缀与另外两条模拟器命令同形：一眼看出是哪条命令在报。
        Assert.StartsWith("--bard-smoke: ", error.Message, StringComparison.Ordinal);
        // 观测到的实际值一起报（ACR 根目录 + 两个来源），与 `--combat-smoke` 的失败消息同口径。
        Assert.Contains(AcrRoot, error.Message, StringComparison.Ordinal);
        Assert.Contains("Loaded: <none>", error.Message, StringComparison.Ordinal);
        Assert.Contains("Records: <none>", error.Message, StringComparison.Ordinal);
        // 下一步。
        Assert.Contains("AEAssist.ACR.BardAI", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("AEAssist.ACR.Demo", error.Message, StringComparison.Ordinal);
    }

    // 目录在、DLL 缺失这一类：加载记录是缺包时唯一的第一手材料（面板在缺包时完全无声），必须带出来。
    [Fact]
    public void FailureMessageCarriesTheLoadRecords()
    {
        RotationLoadRecord[] records =
        [
            new("AEAssist.ACR.BardAI", $@"{AcrRoot}\AEAssist.ACR.BardAI", null,
                RotationLoadState.Failed, "entry assembly missing")
        ];

        var error = Assert.Throws<InvalidOperationException>(
            () => BardSmokeCheck.RequireLoadedPackages(Snapshot([], records)));

        Assert.Contains("AEAssist.ACR.BardAI=Failed/entry assembly missing", error.Message, StringComparison.Ordinal);
    }

    // 反面：**有包在就不许抛**。这一半不是陪衬——把前置写成"永远抛"能让上面两条全绿，而那样
    // `--bard-smoke` 就再也跑不了了。合法的那种形状（包在、某个场景无事可做）也落在这一半里：
    // 判据只看加载状态，不看场景跑出什么。
    [Fact]
    public void LoadedPackagePassesThePrecondition()
        => BardSmokeCheck.RequireLoadedPackages(Snapshot([LoadedRotation("AEAssist.ACR.BardAI")]));

    // 快照读不到（`RotationManager` 没有快照）同样是"判不出来"，不许静默放行。
    [Fact]
    public void MissingSnapshotIsAlsoAFailure()
    {
        var error = Assert.Throws<InvalidOperationException>(() => BardSmokeCheck.RequireLoadedPackages(null));
        Assert.StartsWith("--bard-smoke: ", error.Message, StringComparison.Ordinal);
    }

    // 一个已加载的 rotation 实例。这一族断言只读 `FolderName` / 集合条数，所以回调宿主给最小假即可
    // （`IRotationCallbackHost` 的 identity 之外的成员都有默认实现，`SingleShotRotation` 也是这么做的）；
    // `IRotationUiSession` 连读都不读，无头环境里没有作者会话来给。
    private static LoadedRotation LoadedRotation(string folderName)
        => new(folderName,
            assemblyPath: $@"{AcrRoot}\{folderName}\{folderName}.dll",
            rotation: new StubRotationHost(),
            ui: null!,
            identity: new RotationIdentity(new PackageId(folderName), new RotationId("ai.bard")),
            sessionKey: PackageSessionKey.Create(folderName));

    private static RotationManagerSnapshot Snapshot(
        IReadOnlyList<LoadedRotation> rotations,
        IReadOnlyList<RotationLoadRecord>? records = null)
        => new()
        {
            AcrRootDirectory = AcrRoot,
            LoadedFolderCount = rotations.Count,
            LoadedRotationCount = rotations.Count,
            CurrentRotation = rotations.Count == 0 ? null : rotations[0],
            LoadedRotations = rotations,
            Records = records ?? []
        };

    private sealed class StubRotationHost : IRotationCallbackHost
    {
        public string Name => "stub";
        public string Author => "test";
        // 本类不派发 resolver；给 `NoDecision` 而不是抛，免得将来有人顺手拿它跑一帧。
        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) => ResolverResult.NoDecision;
        public void Dispose() { }
    }
}
