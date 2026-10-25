using System.Runtime.InteropServices;
using AEAssist4.Framework.Di;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace AEAssist4.Framework.MemApi;

// 倒计时 MemApi 适配器。
[Service(typeof(IMemApiCountdown))]
internal sealed class MemApiCountdown : IMemApiCountdown
{
    public unsafe bool IsActive()
    {
        var ptr = (CountdownData*)GetAgentPtr();
        return ptr != null && ptr->Active != 0;
    }

    public unsafe float TimeRemaining()
    {
        var ptr = (CountdownData*)GetAgentPtr();
        if (ptr == null) return 0f;
        return ptr->Active != 0 ? ptr->Timer : 0f;
    }

    public unsafe float Timer()
    {
        var ptr = (CountdownData*)GetAgentPtr();
        return ptr != null ? ptr->Timer : 0f;
    }

    private static unsafe nint GetAgentPtr()
    {
        var module = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance()->UIModule;
        if (module == null) return 0;
        return (nint)module->GetAgentModule()->GetAgentByInternalId(AgentId.CountDownSettingDialog);
    }

    // 倒计时对话框的 FFXIVClientStructs 内存布局（只取 Timer/Active/Initiator 字段）。
// 内部结构：倒计时对话框内存布局（字段偏移固定）。。
    [StructLayout(LayoutKind.Explicit)]
    internal struct CountdownData
    {
        [FieldOffset(0x00)] public nint VTable;
        [FieldOffset(0x28)] public float Timer;
        [FieldOffset(0x38)] public byte Active;
        [FieldOffset(0x3C)] public uint Initiator;
    }
}
