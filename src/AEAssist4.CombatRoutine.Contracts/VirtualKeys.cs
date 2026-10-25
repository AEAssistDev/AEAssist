namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 命名虚键常量，避免 ACR 作者在 RotationHotkey.DefaultChord 里写裸整数 VK 码。
/// 值为 Win32 虚键码；与宿主热键输入源采到的 KeyCode 一致（源是 Dalamud 的 IKeyState，
/// 它报出来的 `VirtualKey` 本来就是虚键码，所以作者写的常量与采样值同一个域，不需要翻译）。
/// </summary>
public static class VirtualKeys
{
    public const int VK_0 = 0x30; public const int VK_1 = 0x31; public const int VK_2 = 0x32; public const int VK_3 = 0x33; public const int VK_4 = 0x34;
    public const int VK_5 = 0x35; public const int VK_6 = 0x36; public const int VK_7 = 0x37; public const int VK_8 = 0x38; public const int VK_9 = 0x39;
    public const int VK_A = 0x41; public const int VK_B = 0x42; public const int VK_C = 0x43; public const int VK_D = 0x44; public const int VK_E = 0x45;
    public const int VK_F = 0x46; public const int VK_G = 0x47; public const int VK_H = 0x48; public const int VK_I = 0x49; public const int VK_J = 0x4A;
    public const int VK_K = 0x4B; public const int VK_L = 0x4C; public const int VK_M = 0x4D; public const int VK_N = 0x4E; public const int VK_O = 0x4F;
    public const int VK_P = 0x50; public const int VK_Q = 0x51; public const int VK_R = 0x52; public const int VK_S = 0x53; public const int VK_T = 0x54;
    public const int VK_U = 0x55; public const int VK_V = 0x56; public const int VK_W = 0x57; public const int VK_X = 0x58; public const int VK_Y = 0x59; public const int VK_Z = 0x5A;
}
