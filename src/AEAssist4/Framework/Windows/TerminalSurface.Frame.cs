using System.Numerics;
using AEAssist4.Framework.Modules;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.Framework.Services;
using Dalamud.Interface;

namespace AEAssist4.Framework.Windows;

// 固定导航与内容分开裁剪，切换模块只重置当前页面的滚动与交互状态。
internal sealed partial class TerminalSurface
{
    private static readonly string[] Names = ["CONTROL", "ROUTINE", "ACTIONS", "AUTOMATION", "TARGET", "DATABASE", "HISTORY", "SETTINGS"];
    private float _phase;
    private long _changed;
    private int _railScroll;
    private bool _thumb;

    internal int Frame(int page, string title, string version, IReadOnlyList<IModule> modules, string state, string detail, string settings, Action draw)
    {
        var selection = -1;
        if (_page != page)
        {
            _scroll = _maxScroll = 0;
            _combo = null;
            _page = page;
            _changed = _time;
            EndEdit();
        }
        _phase += (page - _phase) * .16f;
        int rail = W >= 780 ? 196 : 164;
        const int top = 113;
        int x = rail + 34;
        if (page == 0 && W - x >= 558)
        {
            Text(W - 306, 27, 214, 22, "COMBAT   INFORMATION", 13, Ink, true);
            Text(W - 305, 49, 170, 19, "A E    /    0 4", 12, Muted);
            for (int j = 0; j < 28; j++)
                Fill(W - 171 + j * 3, 51, (j % 5 == 0 || j % 3 == 0) ? 2 : 1, 16, j == 19 ? Orange : Ink);
        }
        else if (W - x >= 558) Fins(W - 417, 12, 360, 80, 0);
        Text(24, 13, rail, 36, "AE ASSIST", rail < 180 ? 26 : 30, Ink, true);
        Text(26, 47, rail, 22, "ANALYSIS   OS", 17, Ink, true);
        Text(26, 70, rail, 23, version, 12, Muted);
        Fill(x, 26, 7, 7, Orange);
        Text(x + 18, 18, 215, 22, $"{page + 1:00}    /    {Names[Math.Clamp(page, 0, 7)]}", 13, Ink, true);
        Text(x, 42, W - x - 74, 45, title, 28, Ink, true);
        Text(W - 54, 14, 36, 36, "×", 26, Hover(W - 54, 14, 36, 36) ? Orange : Ink, false, true);
        _pointer = Hover(W - 54, 14, 36, 36) || Hover(22, H - 56, rail - 18, 36);
        if (Hit(W - 54, 14, 36, 36)) CloseRequested = true;
        if (_escape)
        {
            if (_combo != null) _combo = null;
            else CloseRequested = true;
        }
        Fill(22, 99, W - 44, 1, Ink);
        Fill(rail + 16, top, 1, H - top - 18, Rule);
        Text(25, top, rail - 30, 21, "M O D U L E S", 12, Muted, true);
        var railHeight = Math.Max(80, H - top - 150);
        var count = modules.Count + 1;
        _railScroll = Math.Clamp(_railScroll - (_mx <= rail + 16 ? _wheel / 3 : 0), 0, Math.Max(0, count * 43 - railHeight));
        var save = SaveDC(_dc);
        IntersectClipRect(_dc, 0, Px(top + 28), Px(rail + 16), Px(top + 28 + railHeight));
        for (int i = 0; i < count; i++)
        {
            var label = i < modules.Count ? App.Loc(modules[i].Info.LocKey) : App.Loc("main.release_notes"); // 更新日志
            int y = top + 28 + i * 43 - _railScroll;
            bool hot = Hover(22, y, rail - 18, 42) && _my >= top + 28 && _my < top + 28 + railHeight;
            if (hot) _pointer = true;
            if (page == i || hot) Fill(22, y, rail - 18, 42, page == i ? Ink : White);
            if (page == i) Fill(22, y, 3, 42, Orange);
            Text(34, y, 25, 42, (i + 1).ToString("00"), 13, page == i ? Orange : Muted, true);
            var space = rail - 85;
            var fontSize = Math.Clamp(15 * space / Math.Max(1, Measure(label, bold: page == i).Width), 12, 15);
            Text(62, y, space, 42, label, fontSize, page == i ? White : Ink, page == i, wrap: Measure(label, 0, fontSize, page == i).Width > space);
            if (page == i) Fill(rail - 12, y + 19, 5, 5, Orange);
            Fill(22, y + 42, rail - 18, 1, Rule);
            if (hot && Hit(22, y, rail - 18, 42)) selection = i;
        }
        RestoreDC(_dc, save);
        Fill(24, H - 121, rail - 20, 1, Rule);
        Fill(27, H - 103, 7, 7, Orange);
        Text(42, H - 114, rail - 44, 27, state, 15, Ink, true);
        Text(26, H - 88, rail - 24, 23, detail, 14, Muted);
        var active = page == 7 || Hover(22, H - 56, rail - 18, 36);
        Fill(22, H - 56, rail - 18, 36, active ? Ink : White);
        Text(22, H - 56, rail - 18, 36, settings, 15, active ? White : Ink, true, true);
        if (Hit(22, H - 56, rail - 18, 36)) selection = 7;
        _top = top; _bottom = H - 20;
        int view = _bottom - _top;
        if (_mx > rail + 16) _scroll = Math.Clamp(_scroll - _wheel / 2, 0, _maxScroll);
        if (_start && _pressX >= W - 20 && _pressY > _top && _pressY < _bottom) _thumb = true;
        if (!_down) _thumb = false;
        if (_thumb && _maxScroll > 0) _scroll = Math.Clamp((_my - top) * (_maxScroll + view) / view - view / 2, 0, _maxScroll);
        _left = x; _right = W - 28;
        var start = top - _scroll + (int)(9 * Math.Clamp(1 - (_time - _changed) / 180f, 0, 1));
        _y = start; _same = false; _path = ""; _disabled = _number = 0; _grid = null;
        save = SaveDC(_dc);
        IntersectClipRect(_dc, Px(_left), Px(top), Px(_right), Px(_bottom));
        PageUi.Native = this;
        try { draw(); }
        finally { PageUi.Native = null; RestoreDC(_dc, save); }
        _maxScroll = Math.Max(0, _y - start - view);
        _scroll = Math.Min(_scroll, _maxScroll);
        if (_maxScroll > 0)
        {
            var height = Math.Max(28, view * view / (_maxScroll + view));
            Fill(W - 13, top, 2, view, Rule);
            Fill(W - 14, top + _scroll * (view - height) / _maxScroll, 4, height, Muted);
        }
        for (int i = 0; i < 3; i++) Fill(W - 6 - i * 4, H - 6, 2, 3, Muted);
        if (_tip != _hoverText) { _hoverAt = _time; _hoverText = _tip; }
        if (_tip != null && _time - _hoverAt > 360)
        {
            var m = Measure(_tip, 320);
            int tx = Math.Clamp(_mx, 10, W - 368), ty = Math.Max(8, Math.Min(_my + 21, H - m.Height - 30));
            Fill(tx, ty, 348, m.Height + 20, Ink);
            Text(tx + 14, ty + 10, 320, m.Height, _tip, 15, White, false, true);
        }
        return selection;
    }
}
