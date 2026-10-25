using AEAssist4.CombatRoutine;
using AEAssist4.Simulator.DalamudMock;

namespace AEAssist4.Simulator;

// `--bard-smoke` 的场景遍历，外加它的起手前置检查。
//
// 遍历本身以前写在 `SimulatorWindow.OnRenderFrame` 里；搬出来只为了一件事：**前置检查要能离开窗口被钉住**。
// 窗口那条路要 OpenGL context、要 ImGui，而"没有包时必须失败"这句话的核心（读加载状态、报什么消息）
// 跟窗口没有任何关系——`--combat-run` 的断言就是这么拆的（`CombatRunCheck` 的 `Seed`/`Verify` 无头可跑）。
//
// **判据是加载状态，不是动作数**：这里读的是 `RotationManagerSnapshot.LoadedRotations`——与
// `CombatSmokeCheck.RequireRotation` 读的是同一份事实（那一条负责点名某个 folder，它现在先由本类负责
// "一个包都没有"）。不能改成"提交了几个动作""日志里有没有那一行"：**包在、但某个场景本来就无事可做**
// 是合法结果，正是这条命令要覆盖的形状，按动作数判会把它一起变成红的。
internal sealed class BardSmokeCheck
{
    private int _scenario;

    /// <summary>
    /// 起手前置检查：**一个 ACR 包都没加载时当场抛**（退出码非零），点名缺什么、并给出下一步。
    ///
    /// 为什么必须有：缺包时 `BardScenarioController.Attach` 只把 `LastOperation` 写成一句提示、不抛，
    /// 于是十个场景会退回"当前选中的 rotation"（`<none>`）**全部安静跑完**——退出码 0、日志干净、
    /// stdout 与 stderr 都是空的。它就在发布门禁里，而那个绿灯不证明包在（Task 0.5 清空 `Output/ACR/`
    /// 逐条实测时发现的：另外两条模拟器命令都非零退出并点名缺哪个包，只有它照样 exit 0）。
    ///
    /// "一个都没有"是判据的全部：包加载了几个、有没有 `AEAssist.ACR.BardAI` 不在这里判——那两件事由
    /// `CombatSmokeCheck.RequireRotation` 负责（它按 folder 点名）。这里只堵"整条命令什么都没加载"。
    /// </summary>
    public static void RequireLoadedPackages(RotationManagerSnapshot? snapshot)
    {
        // 判据只有这一条：`LoadedRotations` 为空 = 这一个包都没加载。**别在这里加动作数、日志行之类的判据**，
        // 见类注释里那段理由。
        if (snapshot is not null && snapshot.LoadedRotations.Count > 0)
            return;

        throw new InvalidOperationException(BuildMissingPackagesMessage(snapshot));
    }

    /// <summary>
    /// 每帧调一次（在画完这一帧之后）。返回 true 表示全部场景都过了一遍，可以关窗口了。
    ///
    /// 每个场景走两步：切换场景（给世界做一次 setup）→ 把模拟时间往前推一格（`Select` 里的 `Advance`）。
    /// 不推的话跑过的就是十张冻结的快照，"跑过一遍"不代表跑过任何一条会随时间分叉的路径。
    /// 场景集合本身取 `Enum.GetValues`——加一个场景不用改这里，遍历自动跟上（`SimulatorBardScenarioTests`
    /// 钉着那个枚举，别让"UI 上能选、CI 不执行"出现）。
    /// </summary>
    public bool Advance(BardScenarioController scenarios)
    {
        var all = Enum.GetValues<BardSimulatorScenario>();
        if (_scenario >= all.Length)
            return true;

        scenarios.Select(all[_scenario++]);
        scenarios.Advance();
        return _scenario >= all.Length;
    }

    private static string BuildMissingPackagesMessage(RotationManagerSnapshot? snapshot)
    {
        if (snapshot is null)
            return "--bard-smoke: rotation 的加载状态读不到（RotationManager 没有快照）。";

        // 加载记录一起报出来，与 `CombatSmokeCheck.RequireRotation` 同一个理由：`Records` 说清"为什么没上"
        // （目录在、DLL 缺失之类），它是缺包时唯一的第一手材料——面板在缺包时是完全无声的。
        var loaded = snapshot.LoadedRotations.Count == 0
            ? "<none>"
            : string.Join(", ", snapshot.LoadedRotations.Select(rotation => rotation.FolderName));
        var records = snapshot.Records.Count == 0
            ? "<none>"
            : string.Join("; ", snapshot.Records.Select(record => $"{record.FolderName}={record.State}/{record.Message}"));
        return $"--bard-smoke: 一个 ACR 包都没有从 '{snapshot.AcrRootDirectory}' 加载到，" +
               "十个 Bard 场景会全部退回当前选中的 rotation（<none>）安静跑完——这条命令的绿灯不证明包在。" +
               "先把 ACR 包 build 出来（`AEAssist.ACR.BardAI`，落点是 Output/ACR/）。" +
               $"Loaded: {loaded}. Records: {records}";
    }
}
