using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using AEAssist4.ImGuiEx.Controls;

namespace AEAssist4.Framework.Windows;

// 页面的即时布局和原生控件命中。滚动、输入及编辑焦点均属于当前终端。
internal sealed partial class TerminalSurface
{
    private int _left, _right, _y, _bottom, _top, _page, _scroll, _maxScroll, _number, _disabled;
    internal int ScrollOffset => _scroll;
    private int _requested = 252;
    private bool _same, _editSeen, _edited;
    private string? _tip, _combo;
    private string _path = "";
    private Rect _last;
    private readonly Dictionary<string, int> _tabs = new();
    private readonly Dictionary<string, bool> _expanded = new();
    private readonly StringBuilder _buffer = new(1025);
    private long _hoverAt;
    private string? _hoverText;
    private int _sliderY = int.MinValue;
    internal bool Edited => _edited;
    internal int Available => _right - (_same ? _last.R + 8 : _left);
    internal int WidthOf(string s) => Measure(s).Width;
    internal int LastRight => _last.R;
    internal int Right => _right;
    private static string Display(string label)
    {
        var i = label.IndexOf("##", StringComparison.Ordinal);
        return i < 0 ? label : label[..i];
    }
    private bool Hover(int x, int y, int w, int h) => _mx >= x && _my >= y && _mx < x + w && _my < y + h;
    private bool Hit(int x, int y, int w, int h) => _click && Hover(x, y, w, h) && _pressX >= x && _pressY >= y && _pressX < x + w && _pressY < y + h;
    private bool Hot => _disabled == 0 && _my >= _top && _my < _bottom && Hover(_last.X, _last.Y, _last.R - _last.X, _last.B - _last.Y);
    private bool Pick()
    {
        if (!Hot) return false;
        _pointer = true;
        return Hit(_last.X, _last.Y, _last.R - _last.X, _last.B - _last.Y);
    }
    private Rect Place(int width, int height)
    {
        var x = _left; var y = _y;
        if (_same && _last.R + 8 + width <= _right) { x = _last.R + 8; y = _last.Y; }
        _same = false; _edited = false;
        _y = Math.Max(_y, y + height + 7);
        return _last = new Rect(x, y, Math.Min(_right, x + width), y + height);
    }
    internal void Same() => _same = true;
    internal void Space() => _y += 5;
    internal void Divider() { Fill(_left, _y, _right - _left, 1, Rule); _y += 10; }
    internal void Label(string s, int tone = 0)
    {
        var w = _right - _left;
        var m = Measure(s, Math.Max(10, w - 4), bold: tone >= 2);
        var h = Math.Max(22, m.Height);
        var r = Place(Math.Min(w, m.Width + 3), h);
        Text(r.X, r.Y, r.R - r.X, h, s, 15, tone switch { 1 => Muted, 2 => 0x146649, 3 => 0x9d4707, 4 => 0x9d271f, 5 => 0x245a6e, _ => Ink }, tone >= 2, false, h > 22);
    }
    internal void Section(string title)
    {
        _y += 3;
        var r = Place(_right - _left, 29);
        Fill(r.X, r.Y, 32, 24, Ink);
        Text(r.X, r.Y, 32, 24, (++_number).ToString("00"), 12, White, true, true);
        Text(r.X + 44, r.Y, r.R - r.X - 44, 24, title, 16, Ink, true);
        var x = r.X + 56 + Measure(title, 0, 17).Width;
        Fill(x, r.Y + 12, r.R - x, 1, Rule);
    }
    internal void Block(string id, string label, Action body)
    {
        using var path = Scope(id);
        _same = false;
        var begin = _y;
        Fill(_left, _y, _right - _left, 1, Rule);
        Fill(_left, _y, 36, 2, Ink);
        Fill(_right - 7, _y + 6, 5, 5, Orange);
        _y += 11;
        if (label.Length > 0)
        {
            Text(_left, _y, _right - _left, 23, label, 17, Ink, true);
            _y += 32;
        }
        body();
        if (id == "home-combat-status" && _right - _left >= 600)
            _y = Math.Max(_y, begin + Math.Clamp(H - 410, 207, 279));
        _y += 16;
    }
    internal bool Button(string label, int width = 0, int height = 32, bool active = false, bool check = false)
    {
        var text = Display(label);
        bool shortcut = label.Contains("##home-", StringComparison.Ordinal);
        if (shortcut) height = 44;
        var r = Place(width > 0 ? width : Measure(text).Width + (check ? 40 : 28), height);
        var w = r.R - r.X;
        var fg = _disabled > 0 ? 0x928d88u : active ? White : Ink;
        if (check)
        {
            var y = r.Y + (height - 18) / 2;
            Fill(r.X, y, 18, 18, _disabled > 0 ? Rule : active ? Ink : Hot ? Orange : Muted);
            if (!active) Fill(r.X + 1, y + 1, 16, 16, Paper);
            else Text(r.X, y - 2, 18, 21, "✓", 14, White, true, true);
            Text(r.X + 28, r.Y, w - 28, height, text, 15, _disabled > 0 ? Muted : Ink);
        }
        else
        {
            Fill(r.X, r.Y, w, height, active ? Ink : Hot ? 0xfad6b4u : White);
            Fill(r.X, r.B - 1, w, 1, active || Hot ? Orange : Rule);
            if (shortcut)
            {
                Text(r.X + 15, r.Y, w - 52, height, text, 15, fg);
                Text(r.R - 38, r.Y, 32, height, "↗", 20, Hot ? Orange : Muted, false, true);
            }
            else Text(r.X + 3, r.Y, w - 6, height, text, 15, fg, active, true);
        }
        return Pick();
    }
    internal bool Checkbox(string label, bool value, Action<bool> change)
    {
        if (!Button(label, 0, 26, value, true)) return false;
        change(!value); return true;
    }
    internal bool Slider(string label, ref float value, float min, float max, string fmt)
    {
        var w = Math.Min(_requested, Math.Max(100, _right - _left - Measure(label).Width - 28));
        var r = Place(w + 16 + Measure(label).Width, 29);
        if (Hot && _mx < r.X + w) _pointer = true;
        if (_start && Hot && _pressX < r.X + w) _sliderY = r.Y;
        var before = value;
        if (_sliderY == r.Y && _disabled == 0 && (_down || _end))
        {
            value = min + (max - min) * Math.Clamp((_mx - r.X) / (float)w, 0, 1);
            _edited = _end;
        }
        Fill(r.X, r.Y, w, 29, White);
        var fraction = Math.Clamp((value - min) / Math.Max(.0001f, max - min), 0, 1);
        Fill(r.X, r.Y, (int)(w * fraction), 29, 0xf1d2b3);
        Fill(r.X + (int)((w - 3) * fraction), r.Y, 3, 29, Orange);
        Text(r.X, r.Y, w, 29, value.ToString(fmt.Contains(".1") ? "0.0" : "0") + (fmt.Contains("%%") ? "%" : ""), 14, Ink, true, true);
        Text(r.X + w + 12, r.Y, r.R - r.X - w - 12, 29, label);
        return before != value;
    }
    internal void Combo(string id, string preview, Action options)
    {
        var key = _path + id;
        var text = Display(id);
        var w = Math.Min(_requested, Math.Max(110, _right - _left - Measure(text).Width - 18));
        if (Button(preview + "   ▾", w, 32, _combo == key)) _combo = _combo == key ? null : key;
        if (text.Length > 0) { Same(); Label(text); }
        if (_combo != key) return;
        using var inset = Indent();
        options();
    }
    internal bool Select(string label, bool active)
    {
        if (!Button(label, _right - _left, 29, active)) return false;
        _combo = null;
        return true;
    }
    internal void Tree(string key, Action body, bool initial)
    {
        var id = _path + key;
        var open = _expanded.GetValueOrDefault(id, initial);
        if (Button((open ? "−    " : "+    ") + key, _right - _left, 32, open)) _expanded[id] = open = !open;
        if (!open) return;
        using var path = Scope(key);
        using var inset = Indent();
        body();
    }
    internal int Tabs(string key, IReadOnlyList<string> tabs)
    {
        var selected = _tabs.GetValueOrDefault(key);
        for (var i = 0; i < tabs.Count; i++)
        {
            if (i != 0) Same();
            if (Button(tabs[i], 0, 33, selected == i))
            {
                _tabs[key] = selected = i;
                _combo = null;
                EndEdit();
            }
        }
        Space();
        return selected;
    }
    internal void Tip(string text) { if (Hot) _tip = text; }
    internal IDisposable Scope(object id)
    {
        var prev = _path; _path += id + "/";
        return new Exit(() => _path = prev);
    }
    internal IDisposable Disable(bool value)
    {
        if (value) _disabled++;
        return new Exit(() => { if (value) _disabled--; });
    }
    internal IDisposable Indent()
    {
        _left += 16;
        return new Exit(() => _left -= 16);
    }
    internal IDisposable Width(float value)
    {
        var old = _requested; _requested = (int)value;
        return new Exit(() => _requested = old);
    }
    internal sealed class Exit(Action end) : IDisposable { public void Dispose() => end(); }

    private void EndEdit()
    {
        if (_edit != 0) DestroyWindow(_edit);
        _editing = null; _edit = 0;
    }
    internal bool Input(string id, string hint, ref string value, int limit, int width = 0)
    {
        var key = _path + id;
        var w = Math.Min(width > 0 ? width : _requested, _right - _left);
        var r = Place(w, 32);
        Fill(r.X, r.Y, w, 32, White);
        Fill(r.X, r.B - 1, w, 1, Hot ? Orange : Rule);
        if (Pick() && _editing != key)
        {
            EndEdit();
            _edit = CreateWindowExW(0, "EDIT", value, 0x50800080, Px(r.X), Px(r.Y), Px(w), Px(32), _window, 0, 0, 0);
            if (_edit != 0)
            {
                _editing = key;
                SendMessageW(_edit, 0x30, Font(16), 1);
                SendMessageW(_edit, 0xc5, limit, 0);
                SetFocus(_edit);
                SendMessageW(_edit, 0xb1, 0, -1);
            }
        }
        bool changed = false;
        if (_editing == key)
        {
            _buffer.Clear();
            GetWindowTextW(_edit, _buffer, Math.Min(limit + 1, _buffer.Capacity));
            var v = _buffer.ToString();
            changed = value != v; value = v;
            _editSeen = GetFocus() == _edit && r.Y >= _top && r.B <= _bottom;
            if (_editSeen) SetWindowPos(_edit, 0, Px(r.X), Px(r.Y), Px(w), Px(32), 0x14);
        }
        Text(r.X + 9, r.Y, w - 18, 32, value.Length == 0 ? hint : value, 15, value.Length == 0 ? Muted : Ink);
        if (Display(id).Length > 0) { Same(); Label(Display(id)); }
        return changed;
    }

    private Grid? _grid;
    internal sealed class Grid(TerminalSurface ui, int count) : IDisposable
    {
        private readonly int _x = ui._left, _end = ui._right;
        private int _y = ui._y, _max = ui._y, _col = -1;
        private readonly Grid? _parent = ui._grid;
        private readonly List<string> _headers = new();
        internal void Header(string s) => _headers.Add(s);
        internal void Headers() { foreach (var s in _headers) { Column(); ui.Label(s, 1); } }
        internal void Row() { _max = Math.Max(_max, ui._y); _y = _max; _col = -1; }
        internal void Column()
        {
            _max = Math.Max(_max, ui._y);
            if (_col + 1 == count) Row();
            _col++;
            var width = (_end - _x + 16) / count;
            ui._left = _x + width * _col; ui._right = ui._left + width - 16; ui._y = _y; ui._same = false;
        }
        public void Dispose() { ui._left = _x; ui._right = _end; ui._y = Math.Max(_max, ui._y); ui._grid = _parent; }
    }
    internal Grid BeginGrid(int n) => _grid = new Grid(this, n);
    internal Grid Table => _grid!;
}
