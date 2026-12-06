using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;

namespace AEAssist4.Simulator;

/// <summary>
/// 职业无关的无头健康验证：装配 <see cref="CoreEntry"/>、<see cref="SimulatorEnvironment"/> 与 <see cref="SimulatedCombatWorld"/>，
/// 可选从指定 ACR 目录加载包并推进若干虚拟帧，确认宿主生命周期与帧管线无异常。
/// </summary>
internal static class HeadlessSmokeCheck
{
    private const int SmokeSteps = 10;
    private const long StepMs = 100;

    /// <summary>执行职业无关的无头健康检查；失败时抛出异常。</summary>
    public static void Run(
        string? acrDirectory,
        byte? level,
        uint? skillSpeed,
        uint? spellSpeed,
        uint? criticalHit,
        uint? directHit,
        uint? determination,
        FightSchedule? schedule)
    {
        var world = new SimulatedCombatWorld();
        if (level is { } lvl) world.SetPlayerLevel(lvl);
        world.SetSkillSpeed(skillSpeed);
        world.SetSpellSpeed(spellSpeed);
        var baseStats = SimulatedCombatStats.Level100Base;
        world.SetCombatStats(new SimulatedCombatStats(
            criticalHit ?? baseStats.CriticalHit,
            directHit ?? baseStats.DirectHit,
            determination ?? baseStats.Determination));
        if (schedule is not null) world.SetSchedule(schedule);

        var host = new MockDalamudHost(world);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        using var core = CoreEntry.Initialize(services, overrides =>
        {
            overrides.AddSingleton(world);
            SimulatorEnvironment.Apply(overrides, world);
            overrides.AddSingleton<ICombatHotkeyInput>(new HeadlessHotkeyInput());
        });

        var manager = App.Resolve<RotationManager>();
        if (!string.IsNullOrWhiteSpace(acrDirectory))
        {
            if (!Directory.Exists(acrDirectory))
                throw new DirectoryNotFoundException($"--headless-smoke: ACR directory not found: {acrDirectory}");
            manager.SetAcrRootDirectory(acrDirectory);
        }

        manager.ReloadAll();

        for (var step = 0; step < SmokeSteps; step++)
        {
            world.Advance(StepMs);
            host.MockFramework.TriggerFrame();
        }

        Console.WriteLine(
            $"headless-smoke ok: frames={host.MockFramework.FrameCount} simMs={world.MonotonicTimeMs} " +
            $"loadedRotations={manager.Snapshot.LoadedRotationCount}");
    }

    private sealed class HeadlessHotkeyInput : ICombatHotkeyInput
    {
        private static readonly HashSet<int> EmptyKeys = [];

        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(IsFocused: true, IsTyping: false, IsPaused: isPaused, InCombat: inCombat,
                PressedKeys: EmptyKeys, Control: false, Shift: false, Alt: false);
    }
}
