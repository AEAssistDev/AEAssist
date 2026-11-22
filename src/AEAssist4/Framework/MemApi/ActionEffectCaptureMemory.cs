using System.Runtime.InteropServices;

namespace AEAssist4.Framework.MemApi;

// 原生动作效果回调的进程内有界复制；无效地址交给系统拒绝。
internal static unsafe class ActionEffectCaptureMemory
{
    private const uint Committed = 0x1000;
    private const uint Guarded = 0x100;
    private static readonly nint Process = GetCurrentProcess();

    public static bool IsExecutable(nint address) => address != 0
        && VirtualQuery(address, out var region, (nuint)sizeof(MemoryRegion)) != 0
        && region.State == Committed && (region.Protect & Guarded) == 0
        && (region.Protect & 0xFF) is 0x20 or 0x40 or 0x80;

    public static bool TryCopy<T>(T* source, Span<T> destination) where T : unmanaged
    {
        var size = (nuint)(destination.Length * sizeof(T));
        fixed (T* buffer = destination)
            return source != null && ReadProcessMemory(Process, source, buffer, size, out var read) && read == size;
    }

    // Windows x64 的 MEMORY_BASIC_INFORMATION；连续布局由系统填充。
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryRegion
    {
        public nint BaseAddress;
        public nint AllocationBase;
        public uint AllocationProtect;
        public nuint RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern nuint VirtualQuery(nint address, out MemoryRegion region, nuint length);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(nint process, void* address, void* buffer, nuint length, out nuint bytesRead);
}
