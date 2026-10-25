using AEAssist4.CombatRoutine;
using AEAssist4.Framework.Modules;

namespace AEAssist4.Simulator;

// --combat-smoke 的步骤表：把"在 UI 上切换 ACR"这条流程在模拟器里无人值守地走一遍。
//
// 模拟器本来就把生产 CombatRoutineModule 挂在左栏模块列表上（右栏调 SelectedModule.DrawContent()），
// 但启动默认选中 Home 模块，所以这块面板从来没被渲染过。这个类负责把流程推起来。
//
// 它不碰 ImGui：断言全在 ModuleManager / RotationManager 的读数上，"画得出来"那一半由
// SimulatorWindow 的渲染循环负责（面板抛异常时右栏的 catch 会重抛，见 SimulatorWindow）。
//
// 它**不模拟鼠标事件**：没有人点的时候 ImGui 的 Selectable 恒返回 false，"真的点一下"不在
// 这个 smoke 的能力范围内。换 rotation 调的是下拉框点击时调的同一个方法，不是另开一条旁路。
internal sealed class CombatSmokeCheck
{
    // 面板要能画出下拉框，前提是 ACR 包被 build 过。断言写"这个文件夹在"，
    // 不是"恰好一个"——将来加第二个 ACR 包时后者会误红。
    private const string BardFolder = "AEAssist.ACR.BardAI";

    private int _step;

    // 切过去的目标 key，第 2 帧拿它对账。
    private string? _switchTargetKey;

    /// <summary>每帧调一次（在画完这一帧之后）。返回 true 表示流程跑完，可以关窗口了。</summary>
    public bool Advance(ModuleManager modules, RotationManager rotations)
    {
        switch (_step++)
        {
            // 第 0 帧：选中战斗模块。走的是模拟器左栏 Selectable 点下去调的同一条路。
            // 下一帧画的就是它。
            case 0:
                SelectCombatModule(modules);
                return false;

            // 到这里战斗模块已经被画过一帧了（画不过去的话 SimulatorWindow 的右栏 catch
            // 已经把它重抛出来），检查它画出来的那份数据。
            case 1:
                // 面板那半边断言的前提是"画的真是战斗模块"。不钉这一句的话，选择一旦静默失效
                // （SelectModule 的早返回，或按类型找不到），面板继续画 Home —— 什么都不抛、
                // 退出码 0，而这条 smoke 对 ACR 面板什么都没验。
                Require(modules.SelectedModule is CombatRoutineModule,
                    "the combat module was never selected, so the ACR panel was never drawn");

                var snapshot = rotations.Snapshot;
                var bard = RequireRotation(snapshot, BardFolder);
                Require(string.Equals(snapshot.CurrentRotationKey, bard.Key, StringComparison.OrdinalIgnoreCase),
                    $"expected the panel to start on '{bard.Key}', got '{snapshot.CurrentRotationKey ?? "<none>"}'");

                // 全仓只剩一个 ACR 包，没有第二个 rotation 可切；但仍然走一次下拉框点击时调的那个
                // 方法（`SelectRotationByKey`）。返回 false 表示 RotationManager 的守卫拒了它
                // （职业不匹配 / 设置读取出错 / OnEnter 抛），那种情况下必须红——静默不切最容易被漏掉。
                _switchTargetKey = bard.Key;
                Require(rotations.SelectRotationByKey(bard.Key),
                    $"re-selecting the rotation '{bard.Key}' was rejected by RotationManager");
                return false;

            // 这一帧画的是切换之后的面板：当前项必须已经跟着变了。
            case 2:
                Require(string.Equals(rotations.Snapshot.CurrentRotationKey, _switchTargetKey, StringComparison.OrdinalIgnoreCase),
                    $"expected the panel to follow the switch to '{_switchTargetKey}', got '{rotations.Snapshot.CurrentRotationKey ?? "<none>"}'");
                return true;

            default:
                return true;
        }
    }

    // 按类型找，不按 Info.Id 字符串找：以后有人改了模块 id，这里不该悄悄指错。
    private static void SelectCombatModule(ModuleManager modules)
    {
        for (var i = 0; i < modules.Modules.Count; i++)
        {
            if (modules.Modules[i] is not CombatRoutineModule)
                continue;
            modules.SelectModule(i);
            return;
        }
        throw new InvalidOperationException("--combat-smoke: ModuleManager has no CombatRoutineModule registered.");
    }

    // 缺包时把加载记录一起报出来：窗口面板在缺包时是完全无声的（见 Simulator/AGENTS.md 的坑），
    // smoke 不能跟着无声。
    // 两个来源都要报：Records 是加载*事件*的环形表（上限 200，旧条目会被挤掉；失败也在这里，
    // 例如目录在、DLL 缺失），LoadedRotations 是当前活着的那些。两者互不涵盖——前者说清
    // "为什么没上"，后者说清"现在有什么"。
    private static LoadedRotation RequireRotation(RotationManagerSnapshot snapshot, string folderName)
    {
        foreach (var rotation in snapshot.LoadedRotations)
            if (string.Equals(rotation.FolderName, folderName, StringComparison.OrdinalIgnoreCase))
                return rotation;

        var loaded = string.Join(", ", snapshot.LoadedRotations.Select(rotation => rotation.FolderName));
        var records = string.Join("; ", snapshot.Records.Select(record => $"{record.FolderName}={record.State}/{record.Message}"));
        throw new InvalidOperationException(
            $"--combat-smoke: package '{folderName}' is not loaded from '{snapshot.AcrRootDirectory}'. Build it first. " +
            $"Loaded: {(loaded.Length == 0 ? "<none>" : loaded)}. Records: {(records.Length == 0 ? "<none>" : records)}");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException($"--combat-smoke: {message}");
    }
}
