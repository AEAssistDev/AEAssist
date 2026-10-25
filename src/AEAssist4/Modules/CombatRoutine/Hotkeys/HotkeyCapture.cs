using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 按键边沿的唯一采集点 + 热键录制状态。
/// </summary>
///
/// <remarks>
/// 键盘只有一个读入口（<see cref="DalamudKeyStateHotkeyInput"/>）：每帧的 `Process` 把这一帧按住的
/// 虚键码集合交给这里的 <see cref="Observe"/>，由它算出"上一帧没按住、这一帧按住"的键（边沿）。
/// 面板不自己读键：它有"读取时刻"与"玩家按下时刻"两个时基，而且 `IKeyState` 读两次就是两个真相。
///
/// 四条语义各自对应一类事故：
/// 1. **边沿只出一次**（按住不放不是新边沿）：否则按住一个键会把"改键"变成连续改好几次。
/// 2. **修饰键不是主键**（通用码 0x10/0x11/0x12 与左右分体的 0xA0-0xA5）：录制"只按修饰键"不算
///    一次成功的录制，要等主键；真机按下 Ctrl 时通用码与分体码通常同时置位，只排通用码的话
///    录下来的是 `0xA2` 这种按不出来的键位。
/// 3. **`Observe` 每帧都跑**，即使当前没在录制：`Process` 里那次调用在 `IsRecording` 判断之前，
///    所以录制期间"上一帧集合"照样推进，退出录制的那一帧算出来的边沿是**真的新按下**，
///    而不是把录制时按着的那个键再算一遍。
/// 4. **主键与修饰键在同一帧一起记下来**：它们都来自这一帧的 `PressedKeys`，所以不存在"录制时识别 Ctrl+J、
///    派发时认为是 J"这种错位；面板取的是这一帧快照，不会拿到取值那一刻的键盘状态。
///
/// 同一时刻只录一个热键：待录制的目标只存在 <see cref="RecordingFor"/> 这一个字段里，
/// 面板不另存一份（两份状态迟早对不齐，而对不齐的表现是"改了另一个热键"）。
/// </remarks>
[Service]
public sealed class HotkeyCapture
{
    // 上一帧按住的键。复用同一个集合：这条路径每帧都跑，不能每帧新建 HashSet。
    private readonly HashSet<int> _previous = [];

    // 本帧算出来的边沿：主键 + **边沿那一帧**的修饰键。取走即清空。
    //
    // 修饰键必须和主键一起在这一帧记下来，不能等到面板取值时再问一次键盘：绘制与采集不在同一帧的同一个函数里，
    // 而玩家松手是毫秒级的——取值那一刻 Ctrl 可能已经松开，录到的就是"J"而不是他按的"Ctrl+J"。这也正是
    // spec §6.8④ 要的"同源"：主键与修饰键都来自同一份 `HostInputState.PressedKeys`。
    private HotkeyChord? _captured;

    /// <summary>正在录制的热键 key；没有在录制时为 null。</summary>
    public string? RecordingFor { get; private set; }

    /// <summary>是否正在录制。派生自 <see cref="RecordingFor"/>：两者不可能是两个答案。</summary>
    public bool IsRecording => RecordingFor is not null;

    /// <summary>开始录制某个热键；已有边沿一并清掉。</summary>
    public void Begin(string key)
    {
        RecordingFor = key;
        // 上一个录制会话留下的边沿不许漏进来：它发生在用户点按钮之前。
        _captured = null;
    }

    /// <summary>结束录制（取消或已写入都一样）。</summary>
    public void Cancel()
    {
        RecordingFor = null;
        _captured = null;
    }

    /// <summary>取走最近一次按下边沿的完整键位（主键 + 那一刻的修饰键），并清空。</summary>
    public HotkeyChord? TakeCapturedChord()
    {
        var chord = _captured;
        _captured = null;
        return chord;
    }

    /// <summary>采一帧"当前按住的键"，算出本帧的新按下键。每帧调一次（框架线程）。</summary>
    internal void Observe(IReadOnlySet<int> pressed)
    {
        // 只有录制中才留边沿：录制外的键留在字段里没有读者，而 `Begin` 之后第一次取
        // 会把它当成用户刚按下的键——那不是"录制"，是拿一个旧值覆盖用户原来的键位。
        if (RecordingFor is not null)
        {
            // 同一帧里有多个新键时取最后一个：面板下一帧只写一次，犹豫不如确定。
            int? edge = null;
            foreach (var key in pressed)
            {
                // 上一帧就按住了：不是边沿。
                if (_previous.Contains(key))
                    continue;
                // 修饰键只是键位的一部分，不是主键。
                if (IsModifier(key))
                    continue;
                edge = key;
            }

            if (edge is { } keyCode)
                // 修饰键取**这一帧**的集合：与主键同一个来源、同一帧，所以不可能对不上。
                _captured = new HotkeyChord(keyCode, ControlHeld(pressed), ShiftHeld(pressed), AltHeld(pressed));
        }

        // 上一帧集合无条件更新（连清空一起，不分配）：这是上面第 3 条语义的落点。
        _previous.Clear();
        _previous.UnionWith(pressed);
    }

    // 修饰键整族：通用码 VK_SHIFT/VK_CONTROL/VK_MENU（0x10-0x12）与左右分体的 0xA0-0xA5。
    private static bool IsModifier(int keyCode) => keyCode is (>= 0x10 and <= 0x12) or (>= 0xA0 and <= 0xA5);

    // 三个修饰键的判据与 `DalamudKeyStateHotkeyInput.CtrlHeld`/`ShiftHeld`/`AltHeld` 是同一套码
    // （通用码 + 左右两侧分体码，任一置位即为按住）。那三个是输入服务的私有方法，这里按同一份规则自己判一次：
    // 暴露输入服务的内部实现比重复三行判断更糟，而"修饰键有哪些码"是 Win32 的事实，不是那个服务的私有约定。
    private static bool ControlHeld(IReadOnlySet<int> pressed) => pressed.Contains(0x11) || pressed.Contains(0xA2) || pressed.Contains(0xA3);

    // 0x10 = VK_SHIFT，0xA0/0xA1 = 左/右 Shift。
    private static bool ShiftHeld(IReadOnlySet<int> pressed) => pressed.Contains(0x10) || pressed.Contains(0xA0) || pressed.Contains(0xA1);

    // 0x12 = VK_MENU，0xA4/0xA5 = 左/右 Alt（Win32 的命名里 Alt 叫 MENU）。
    private static bool AltHeld(IReadOnlySet<int> pressed) => pressed.Contains(0x12) || pressed.Contains(0xA4) || pressed.Contains(0xA5);
}
