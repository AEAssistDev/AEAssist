using AEAssist4.CombatRoutine.Training;
using AEAssist4.JobPack;
using AEAssist4.JobPack.Warrior;
using AEAssist4.JobPack.WhiteMage;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>测试进程预装生产职业包，重复调用按职业覆盖。</summary>
internal static class JobPackRegistration
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Register()
    {
        JobPacks.RegisterAll();
        JobPackRegistry.Register(new WhiteMageJobPack());
        JobPackRegistry.Register(new WarriorJobPack());
    }
}
