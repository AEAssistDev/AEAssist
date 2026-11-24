using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulator;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// `--bard-smoke` 的起手前置：一个 ACR 包都没加载时必须非零退出。
// 缺包时 `BardScenarioController.Attach` 只写一句 `LastOperation`、不抛，十个场景会退回
// `<none>` 安静跑完（退出码 0、stdout/stderr 全空），所以判据只能是加载状态，不是动作数。
// 判定逻辑在 `BardSmokeCheck.RequireLoadedPackages`，窗口那条路每帧调的就是它。
public class BardSmokeCheckTests
{
    private const string AcrRoot = @"C:\fake\Output\Release\ACR";

    // 缺包当场抛，消息点名「什么都没有」+ ACR 根目录 + 要 build 哪个包（照 `CombatSmokeCheck.RequireRotation` 的口径）。
    [Fact]
    public void NoLoadedPackageFailsTheCommand()
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => BardSmokeCheck.RequireLoadedPackages(Snapshot([])));

        // 前缀与另外两条模拟器命令同形：一眼看出是哪条命令在报。
        Assert.StartsWith("--bard-smoke: ", error.Message, StringComparison.Ordinal);
        // 实际值一起报（ACR 根目录 + 两个来源），与 `--combat-smoke` 同口径。
        Assert.Contains(AcrRoot, error.Message, StringComparison.Ordinal);
        Assert.Contains("Loaded: <none>", error.Message, StringComparison.Ordinal);
        Assert.Contains("Records: <none>", error.Message, StringComparison.Ordinal);
        // 下一步：给出落点，指明要 build 的那个包目录与入口程序集。
        Assert.Contains("Output/<配置>/ACR/BardAI/BardAI.dll", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("MachinistAI", error.Message, StringComparison.Ordinal);
    }

    // 目录在、DLL 缺失这一类：加载记录是缺包时唯一的第一手材料（面板在缺包时完全无声），必须带出来。
    [Fact]
    public void FailureMessageCarriesTheLoadRecords()
    {
        RotationLoadRecord[] records =
        [
            new("BardAI", $@"{AcrRoot}\BardAI", null,
                RotationLoadState.Failed, "entry assembly missing")
        ];

        var error = Assert.Throws<InvalidOperationException>(
            () => BardSmokeCheck.RequireLoadedPackages(Snapshot([], records)));

        Assert.Contains("BardAI=Failed/entry assembly missing", error.Message, StringComparison.Ordinal);
    }

    // 反面：有包在就不许抛——把前置写成「永远抛」能让上面两条全绿，命令就再也跑不了了。
    [Fact]
    public void LoadedPackagePassesThePrecondition()
        => BardSmokeCheck.RequireLoadedPackages(Snapshot([LoadedRotation("BardAI")]));

    // 快照读不到（`RotationManager` 没有快照）同样是"判不出来"，不许静默放行。
    [Fact]
    public void MissingSnapshotIsAlsoAFailure()
    {
        var error = Assert.Throws<InvalidOperationException>(() => BardSmokeCheck.RequireLoadedPackages(null));
        Assert.StartsWith("--bard-smoke: ", error.Message, StringComparison.Ordinal);
    }

    // 这一族断言只读 `FolderName` / 集合条数，所以回调宿主给最小假即可；`IRotationUiSession` 不读，无头环境没有作者会话。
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
        // 本类不派发 resolver；给 `NoDecision` 而不是抛，免得有人顺手拿它跑一帧。
        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) => ResolverResult.NoDecision;
        public void Dispose() { }
    }
}
