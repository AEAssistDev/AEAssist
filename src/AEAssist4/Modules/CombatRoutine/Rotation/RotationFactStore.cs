using AEAssist4.CombatRoutine.Contracts;


namespace AEAssist4.CombatRoutine;

/// <summary>
/// 一个包会话的命名事实表：ACR 每帧往里写（经 <see cref="INamedValueSink"/>），时间轴条件按名字读。
/// 顺带把时间轴变量也接上读取面，于是 ACR 与时间轴之间两个方向都通了。
///
/// **没写过的事实是"没有这个值"，不是 false/0。** 作者静态初始化时漏写一条时，时间轴那边会判成
/// Unknown 而不是静默当成假——三值纪律在这一层也要守住。
///
/// **一条事实的寿命是一次 run，不是一次包加载。** 本类型的实例每个包加载只建一次
/// （<c>RotationManager.cs:320</c>），跨过每一场战斗与每一次 wipe；而事实描述的是"这一次 run 里
/// ACR 报了什么"。所以每条写入都记下写入时的 run generation（<see cref="TimelineInterpreter.RunGeneration"/>），
/// 读取时只认等于当前 generation 的那些——run 一结束，上一场报过的整批事实一起作废，
/// 而不是把值留在那里等着被读成"确凿的 true"。
/// </summary>
public sealed class RotationFactStore : INamedValueSink, ITimelineFactSource
{
    private readonly Dictionary<string, int> _slots = new(StringComparer.Ordinal);
    private readonly RotationFactKind[] _kinds;
    private readonly SettingValue[] _values;
    private readonly bool[] _written;
    // 三个问题各占一份状态，**不能合并**：报过没有（_written）、报的是什么（_values）、
    // 哪一次 run 报的（_writeGeneration）。把作废实现成"清值不清标记"会让上一场的 true 变成
    // 一个确凿的 false（"已知假"与"从没报过"就此混为一谈），那只是把同一个 bug 换了个更隐蔽的形状。
    private readonly long[] _writeGeneration;
    // 时间轴变量住在解释器里（它随 run 复位），所以读的时候要转一手。
    // run generation 也从同一个解释器读——两边必须是同一份，生产里 RotationManager 收到的就是
    // 容器里那个 TimelineInterpreter 单例。
    private readonly TimelineInterpreter _timeline;

    public RotationFactStore(IReadOnlyList<RotationFactDeclaration> declarations, TimelineInterpreter timeline)
    {
        _timeline = timeline;
        Declarations = Array.AsReadOnly(declarations.ToArray());
        _kinds = new RotationFactKind[declarations.Count];
        _values = new SettingValue[declarations.Count];
        _written = new bool[declarations.Count];
        _writeGeneration = new long[declarations.Count];
        for (var index = 0; index < declarations.Count; index++)
        {
            _slots[declarations[index].Name] = index;
            _kinds[index] = declarations[index].Kind;
        }
    }

    /// <summary>声明的命名事实；时间轴加载期用它做引用白名单。</summary>
    public IReadOnlyList<RotationFactDeclaration> Declarations { get; }

    /// <summary>按名字取事实值；名字没声明过、或本次 run 还没报过它，返回 false（时间轴那边是 Unknown）。</summary>
    public bool TryGetFact(string name, out TimelineValue value)
    {
        if (!_slots.TryGetValue(name, out var slot) || !IsReportedThisRun(slot))
        {
            value = default;
            return false;
        }

        var stored = _values[slot];
        value = _kinds[slot] switch
        {
            RotationFactKind.Bool => TimelineValue.FromBool(stored.Bool),
            RotationFactKind.Int64 => TimelineValue.FromInt64(stored.Integer),
            RotationFactKind.Text => TimelineValue.FromUtf8String(stored.Text ?? string.Empty),
            _ => TimelineValue.FromFiniteDouble(stored.Number)
        };
        return true;
    }

    /// <summary>写入一条事实。名字没声明过或种类与声明不符时抛设置读取异常——和读设置同一种错误口径，作者写错要立刻可见。</summary>
    public void SetFact(string name, SettingValue value)
    {
        if (!_slots.TryGetValue(name, out var slot))
            throw new SettingAccessException(name, SettingValueKind.Bool, null);
        var expected = _kinds[slot] switch
        {
            RotationFactKind.Bool => SettingValueKind.Bool,
            RotationFactKind.Int64 => SettingValueKind.Int64,
            RotationFactKind.Text => SettingValueKind.Text,
            _ => SettingValueKind.FiniteDouble
        };
        if (value.Kind != expected)
            throw new SettingAccessException(name, expected, value.Kind);
        _values[slot] = value;
        _written[slot] = true;
        _writeGeneration[slot] = _timeline.RunGeneration;
    }

    /// <summary>读命名值：先找本 rotation 本次 run 报过的事实，再找时间轴变量。都没有返回 false。</summary>
    public bool TryGet(string name, out SettingValue value)
    {
        if (_slots.TryGetValue(name, out var slot) && IsReportedThisRun(slot))
        {
            value = _values[slot];
            return true;
        }

        if (_timeline.Variables.TryGetValue(name, out var timelineValue))
        {
            value = ToSettingValue(timelineValue);
            return true;
        }

        value = default;
        return false;
    }

    // 一条事实只有在**本次 run** 里报过才算"有值"。`_written` 单独不够：存储跨包加载活着，
    // 而事实的寿命是一次 run（脱战 / 换运行时会话 / 重新发布都由解释器的 ResetRun 收口）。
    private bool IsReportedThisRun(int slot) => _written[slot] && _writeGeneration[slot] == _timeline.RunGeneration;

    private static SettingValue ToSettingValue(TimelineValue value) => value.Kind switch
    {
        TimelineValueKind.Bool => SettingValue.FromBool(value.Bool),
        TimelineValueKind.Int64 or TimelineValueKind.DurationMs => SettingValue.FromInt64(value.Int64),
        TimelineValueKind.FiniteDouble => SettingValue.FromFiniteDouble(value.FiniteDouble),
        _ => SettingValue.FromOptionKey(value.Utf8String ?? string.Empty)
    };
}
