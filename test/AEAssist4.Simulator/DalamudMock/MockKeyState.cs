using Dalamud.Game.ClientState.Keys;
using Dalamud.Plugin.Services;

namespace AEAssist4.Simulator.DalamudMock;

// 键盘按键状态的模拟实现：它代表**输入设备**，进程之外没有真键盘可读，所以整个服务替换掉。
//
// 它是 `MockFramework` / `MockUiBuilder` 同一类东西——一个可以被模拟器驱动的替身，由 `MockDalamudHost`
// 随宿主袋交出去（Dalamud 接口 Mock 走宿主袋，MemApi 适配器才走 `SimulatorEnvironment.Apply`）。
// 按键状态是**实例状态**，不是 static：xUnit 并行跑测试类，一份进程级的键盘会让"A 用例按下的键"
// 出现在 B 用例的采样里，而这种串味只会表现为偶发假红。
//
// 状态的唯一来源是 `_rawValues`（虚键码 → 原始值），`this[...]` 是它的派生读数。
// 反过来（集合 + 原始值各自存一份）不行：`IKeyState` 有 `this[VirtualKey]` 与 `GetRawValue`
// 两条读法，两份存储迟早给出两个答案。
public class MockKeyState : IKeyState
{
    // 真实现回报的是"这台机器上认得的键"；模拟环境里没有键盘，枚举全量是最接近的形状。
    private static readonly HashSet<int> VirtualKeys =
        Enum.GetValues<VirtualKey>().Select(key => (int)key).ToHashSet();

    private readonly Dictionary<int, int> _rawValues = [];

    // 供测试与模拟器面板驱动：按下/抬起某一个虚键。
    // 驱动的入口只有这一个——真键盘的状态由游戏写，替身的状态由调用方写，中间不许有第三条路。
    public void Set(VirtualKey key, bool down) => SetRawValue((int)key, down ? 1 : 0);

    // 原始值按"按下 = 非零 / 抬起 = 0"报：真实现报的是 Win32 的按键计数，调用方判的也只是非零。
    public int GetRawValue(VirtualKey key) => GetRawValue((int)key);

    public int GetRawValue(int key) => _rawValues.TryGetValue(key, out var value) ? value : 0;

    public void SetRawValue(VirtualKey key, int value) => SetRawValue((int)key, value);

    public void SetRawValue(int key, int value)
    {
        if (value <= 0)
            _rawValues.Remove(key);
        else
            _rawValues[key] = value;
    }

    // 两个索引器（虚键域与 int 域）共用同一份原始值：它们是同一个键盘的两种问法，
    // 分开存就会让 `this[VirtualKey.J]` 与 `this[(int)VirtualKey.J]` 说不同的话。
    public bool this[VirtualKey key]
    {
        get => GetRawValue(key) > 0;
        set => SetRawValue((int)key, value ? 1 : 0);
    }

    public bool this[int key]
    {
        get => GetRawValue(key) > 0;
        set => SetRawValue(key, value ? 1 : 0);
    }

    public IEnumerable<VirtualKey> GetValidVirtualKeys() => Enum.GetValues<VirtualKey>();

    // 本环境里没有扩展键（鼠标侧键、媒体键那类）：它们由 OS 的扩展键表供给，模拟进程里没有这份数据。
    // 报空集合而不是编一份，`IsExtendedVirtualKeyValid` 也据此报 false——"没有"要说得出来。
    public IEnumerable<VirtualKey> GetExtendedVirtualKeys() => [];

    public bool IsVirtualKeyValid(VirtualKey key) => IsVirtualKeyValid((int)key);

    public bool IsVirtualKeyValid(int key) => VirtualKeys.Contains(key);

    public bool IsExtendedVirtualKeyValid(VirtualKey key) => IsExtendedVirtualKeyValid((int)key);

    public bool IsExtendedVirtualKeyValid(int key) => false;

    // SE 虚键（同一物理键的另一套编号）要靠客户端/OS 的映射表翻译，模拟环境里没有这张表。
    // 报"翻译不出来"而不是把 key 原样回填：原样回填会让调用方以为两边编号一致，而它们不是同一个域。
    public bool TryGetSeVirtualKey(VirtualKey key, out int seVirtualKey)
    {
        seVirtualKey = 0;
        return false;
    }

    public bool TryGetSeVirtualKey(int key, out int seVirtualKey)
    {
        seVirtualKey = 0;
        return false;
    }

    public void ClearAll() => _rawValues.Clear();
}
