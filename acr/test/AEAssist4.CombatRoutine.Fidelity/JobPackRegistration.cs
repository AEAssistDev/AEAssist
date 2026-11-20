using AEAssist4.CombatRoutine.Training;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>把诗人/机工包装进 `JobPackRegistry`：测试进程启动即注册，重复调用按职业覆盖。</summary>
internal static class JobPackRegistration
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Register() => JobPacks.RegisterAll();
}
