using System.Diagnostics;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using HookBackend = Dalamud.Plugin.Services.IGameInteropProvider.HookBackend;

namespace AEAssist4.Simulator.DalamudMock;

// 模拟器没有游戏进程，任何安装原生挂钩的请求都明确拒绝。
internal sealed unsafe class MockGameInteropProvider : IGameInteropProvider
{
    public void InitializeFromAttributes(object instance) => throw new NotSupportedException();

    public Hook<T> HookFromFunctionPointerVariable<T>(nint address, T detour) where T : Delegate => throw new NotSupportedException();

    public Hook<T> HookFromImport<T>(ProcessModule? module, string moduleName, string functionName, uint hintOrOrdinal, T detour)
        where T : Delegate => throw new NotSupportedException();

    public Hook<T> HookFromSymbol<T>(string moduleName, string exportName, T detour, HookBackend backend)
        where T : Delegate => throw new NotSupportedException();

    public Hook<T> HookFromAddress<T>(nint address, T detour, HookBackend backend) where T : Delegate => throw new NotSupportedException();

    public Hook<T> HookFromAddress<T>(nuint address, T detour, HookBackend backend) where T : Delegate => throw new NotSupportedException();

    public Hook<T> HookFromAddress<T>(void* address, T detour, HookBackend backend) where T : Delegate => throw new NotSupportedException();

    public Hook<T> HookFromSignature<T>(string signature, T detour, HookBackend backend) where T : Delegate => throw new NotSupportedException();
}
