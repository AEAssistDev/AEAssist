namespace AEAssist4.CombatRoutine.Ui;

// 热键冲突的判据：哪些热键与别人**完全同一个 chord**。
//
// 这里只回答"撞了"，不回答"该怎么办"：界面上两条都标出来，但仍然允许保存。
// 硬拒绝会让"先把 A 改成 B、再把 B 改成 C"这种换键顺序变得不可能——中间那一步永远撞车。
internal static class HotkeyConflicts
{
    // 键 → 键位 的输入，返回"与别人完全同 chord"的那些键（两条都进结果，不是挑一条）。
    public static IReadOnlySet<string> Find(IReadOnlyDictionary<string, Contracts.HotkeyChord> chords)
    {
        // 两遍：先数每个 chord 有几条，再把落在重复 chord 上的键全收进来。O(n)，n 是热键条数（个位数）。
        var counts = new Dictionary<Contracts.HotkeyChord, int>(chords.Count);
        foreach (var chord in chords.Values)
            counts[chord] = counts.TryGetValue(chord, out var count) ? count + 1 : 1;

        var conflicts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in chords)
        {
            // 没设主键的两条不是"共用一个和弦"，而是"都还没设"。把它们标成冲突等于给出一条永远消不掉的警告。
            if (pair.Value.KeyCode <= 0)
                continue;
            if (counts[pair.Value] > 1)
                conflicts.Add(pair.Key);
        }

        return conflicts;
    }

    // 面板用的入口：从会话读**当前生效**的键位（不是声明里的默认值），再把判据交给上面那个纯函数。
    //
    // 刻意只取 `.Chord`、不取 `.Enabled`：判据里不该有"启用与否"这一维。按启用过滤会把冲突藏起来——
    // 同一个键位上真正派发哪一条由优先级与声明序决定，用户看到的却是"某天某个热键突然没反应"。
    public static IReadOnlySet<string> Find(IReadOnlyList<Contracts.RotationHotkey> hotkeys, IRotationUiSession session)
    {
        var chords = new Dictionary<string, Contracts.HotkeyChord>(hotkeys.Count, StringComparer.Ordinal);
        foreach (var hotkey in hotkeys)
            chords[hotkey.Key] = session.ReadHotkey(hotkey.Key).Chord;
        return Find(chords);
    }

    // 返回每条冲突热键与它共享同一键位的其他热键键列表，供 UI 在提示中展示冲突对象名称。
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> FindPeers(IReadOnlyDictionary<string, Contracts.HotkeyChord> chords)
    {
        var byChord = new Dictionary<Contracts.HotkeyChord, List<string>>();
        foreach (var pair in chords)
        {
            if (pair.Value.KeyCode <= 0)
                continue;
            if (!byChord.TryGetValue(pair.Value, out var keys))
                byChord[pair.Value] = keys = [];
            keys.Add(pair.Key);
        }

        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var keys in byChord.Values)
        {
            if (keys.Count <= 1)
                continue;
            foreach (var key in keys)
            {
                var peers = new List<string>(keys.Count - 1);
                foreach (var other in keys)
                {
                    if (!string.Equals(other, key, StringComparison.Ordinal))
                        peers.Add(other);
                }
                result[key] = peers;
            }
        }

        return result;
    }

    // 会话入口：读取当前生效键位后返回每条冲突热键的对端列表。
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> FindPeers(IReadOnlyList<Contracts.RotationHotkey> hotkeys, IRotationUiSession session)
    {
        var chords = new Dictionary<string, Contracts.HotkeyChord>(hotkeys.Count, StringComparer.Ordinal);
        foreach (var hotkey in hotkeys)
            chords[hotkey.Key] = session.ReadHotkey(hotkey.Key).Chord;
        return FindPeers(chords);
    }
}
