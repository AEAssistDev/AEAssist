using System.Numerics;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Effects;
using AEAssist4.ImGuiEx.Primitives;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.ImGuiEx.Layout;

/// <summary>档案终端的固定页眉、轨道和折射片。与屏幕上的状态胶囊分开绘制。</summary>
public static class TerminalLayout
{
    private static readonly string[] Numbers = ["01", "02", "03", "04", "05", "06", "07", "08", "09", "10", "11", "12"];
    private static readonly string[] Sections = ["CONTROL", "ROUTINE", "ACTIONS", "AUTOMATION", "TARGET", "DATABASE", "HISTORY", "SETTINGS"];
    internal static string Number(int index) => (uint)index < Numbers.Length ? Numbers[index] : "·";
    private static uint Color(Vector4 value) => ImGui.GetColorU32(value);

    private static void Print(Vector2 p, string label, float size, uint color, bool bold = false)
    {
        var d = ImGui.GetWindowDrawList();
        var font = ImGui.GetFont();
        p = UiFont.Snap(p);
        d.AddText(font, size, p, color, label);
        if (bold) d.AddText(font, size, p + Vector2.UnitX, color, label);
    }

    /// <summary>可拖动标题栏。切换页面时编号、轨道及折射片一起移动。</summary>
    public static bool Header(int section, string title, string version, float rail, string close)
    {
        var s = ImGuiHelpers.GlobalScale;
        var p = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var d = ImGui.GetWindowDrawList();
        var h = (ImGui.GetWindowSize().Y < 510 * s ? 58 : 78) * s;
        var ink = Color(UiColors.Ink);
        var t = UiAnim.Spring(ImGui.GetID("##page-index"), section);
        var divider = rail * s + NavRailLayout.PaneGap * s;
        var center = p + new Vector2(w - 106*s, h*.43f);
        var mark = h*.34f;
        var right = p.X + w - 42*s;
        var left = MathF.Max(p.X + divider + 140*s, right - 342*s);
        d.PushClipRect(p, p + new Vector2(w,h), true);
        Fins(d, new(left, p.Y), new(right, p.Y+h-4*s), t);
        Orbit(d, center, mark, t*.84f, false);
        Print(p + new Vector2(6*s,0), "AE ASSIST", h*.405f, ink, true);
        Print(p + new Vector2(7*s,h*.46f), "ANALYSIS   OS", h*.233f, ink);
        UiFont.Draw(d,p + new Vector2(8*s,h*.72f), Color(UiColors.IslandGrip), version, UiFont.TinySize);
        var x = p.X + divider;
        d.PushClipRect(new(x,p.Y), new(center.X-mark-8*s,p.Y+h),true);
        d.AddRectFilled(new(x,p.Y+h*.07f), new(x+6*s,p.Y+h*.07f+6*s),Color(UiColors.Amber));
        Print(new(x+13*s,p.Y+h*.022f),Number(section),14*s,ink,true);
        Print(new(x+41*s,p.Y+h*.022f), (uint)section < Sections.Length ? Sections[section] : "AE ASSIST",14*s,ink);
        Print(new(x,p.Y+h*.32f),title,h*.39f,ink,true);
        d.PopClipRect();
        d.AddLine(new(p.X,p.Y+h-1),new(p.X+w,p.Y+h-1),ink);
        d.PopClipRect();
        if (ImGui.InvisibleButton("##terminal-drag",new Vector2(w-36*s,h)) || ImGui.IsItemActive())
        {
            if (ImGui.IsMouseDragging(ImGuiMouseButton.Left))
                ImGui.SetWindowPos(ImGui.GetWindowPos()+ImGui.GetIO().MouseDelta);
        }
        ImGui.SameLine(0,4*s);
        var clicked = IslandButton.Icon("##terminal-close",IslandGlyph.Close,false,close);
        ImGui.SetCursorScreenPos(p+new Vector2(0,h+12*s));
        return clicked;
    }

    private static void Fins(ImDrawListPtr d, Vector2 a, Vector2 b, float phase)
    {
        var height = b.Y-a.Y;
        var width = b.X-a.X;
        if (width <= 0) return;
        var step = width/30;
        var white = Vector4.One;
        var shadow = new Vector4(.49f,.35f,.23f,1);
        for (var i=0; i<30; i++)
        {
            float u=i/30f;
            var opacity=MathF.Sin(MathF.PI*u);
            var y=a.Y+height*(.31f+.27f*MathF.Cos(6*u+phase*.68f));
            var x=a.X+i*step;
            var lo=Color(shadow with {W=opacity*.39f});
            var hi=Color(white with {W=opacity*.93f});
            d.AddRectFilledMultiColor(new(x,y), new(x+step,b.Y), hi,lo,0,0);
            d.AddLine(new(x,y),new(x+step,y),hi);
            d.AddLine(new(x,y),new(x+height*.21f,a.Y),Color(white with {W=opacity*.62f}),step*.65f);
        }
    }

    /// <summary>独立的档案入口，指针经过时档案片依次上浮。</summary>
    public static bool ArchiveKey(string label)
    {
        var s = ImGuiHelpers.GlobalScale;
        var p = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var size = new Vector2(w, 60*s);
        var d = ImGui.GetWindowDrawList();
        const string id = "##home-archive";
        var clicked = ImGui.InvisibleButton(id, size);
        var hover = ImGui.IsItemHovered();
        if (hover) UiMouse.Hand();
        var t = UiAnim.Toggle(ImGui.GetID(id),hover);
        d.AddRectFilled(p,p+size,Color(UiColors.Mix(UiColors.Ink,UiColors.IslandGrip,t*.5f)));
        d.PushClipRect(p,p+size,true);
        Fins(d,p+new Vector2(w*.46f,-5*s*t),p+size+new Vector2(0,25*s),2*t);
        Print(p+new Vector2(13*s,9*s),"A R C H I V E    /    04",12*s,Color(UiColors.Amber));
        UiFont.Text(d,p+new Vector2(13*s,29*s),Color(Vector4.One),label);
        d.PopClipRect();
        if (Automation.UiAutomationProbe.Enabled)
            Automation.UiAutomationProbe.RecordLastItem(Automation.UiWidgetRole.Button, label+id);
        return clicked;
    }

    private static Vector2 Direction(float a) => new(MathF.Cos(a), MathF.Sin(a));

    private static void Orbit(ImDrawListPtr d, Vector2 c, float r, float phase, bool detailed)
    {
        var ink = Color(UiColors.Ink);
        var gold = Color(UiColors.Amber);
        var white = Color(Vector4.One);
        float a = phase + (float)(ImGui.GetTime() % 30) * (MathF.Tau/30);
        d.AddCircle(c,r,ink,96);
        d.AddCircle(c,r*.81f,white,96,2);
        if (detailed)
        {
            for (var i=0;i<60;i++)
            {
                var v=Direction(i*MathF.Tau/60);
                d.AddLine(c+v*r*1.065f,c+v*r*(i%5==0?1.15f:1.095f),Color(UiColors.IslandLine));
            }
            d.AddCircle(c,r*.51f,Color(UiColors.IslandBorder),72);
        }
        else
        {
            d.AddCircleFilled(c,r*.09f,ink);
            d.AddCircle(c,r*.39f,ink,36);
        }
        d.AddCircleFilled(c+Direction(a)*r,r*.076f,ink);
        d.AddCircleFilled(c+Direction(-2*a)*r*.81f,r*.064f,gold);
        d.AddCircleFilled(c-Direction(-2*a)*r*.81f,r*.044f,gold);
    }

    /// <summary>在战斗状态的空白处展示当前职业。</summary>
    public static void JobDial(string job)
    {
        var s = ImGuiHelpers.GlobalScale;
        var p = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        if (w < 485*s) return;
        var d = ImGui.GetWindowDrawList();
        var c = p + new Vector2(w-103*s,64*s);
        Fins(d,new(p.X+w-245*s,p.Y),new(p.X+w,p.Y+130*s),1);
        Orbit(d,c,53*s,0,true);
        var font = MathF.Min(18*s,48*s*ImGui.GetFontSize()/MathF.Max(1,ImGui.CalcTextSize(job).X));
        Print(c-ImGui.CalcTextSize(job)*(font/ImGui.GetFontSize()*.5f),job,font,Color(UiColors.Ink),true);
    }

    /// <summary>带编号的横向分区标题。</summary>
    public static void Section(int index, string label)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var p = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var d = ImGui.GetWindowDrawList();
        var h = ImGui.GetTextLineHeight()+4*scale;
        var size = ImGui.CalcTextSize(label);
        d.AddRectFilled(p,p+new Vector2(30*scale,h),Color(UiColors.Ink));
        UiFont.Draw(d,p+new Vector2(7*scale,(h-UiFont.SmallSize)*.5f),Color(Vector4.One),Number(index),UiFont.SmallSize);
        UiFont.Text(d,p+new Vector2(39*scale,2*scale),Color(UiColors.Ink),label);
        var x=42*scale+size.X;
        if (w>x) d.AddLine(p+new Vector2(x,h*.5f),p+new Vector2(w,h*.5f),Color(UiColors.IslandBorder));
        ImGui.Dummy(new Vector2(w,h));
    }
}
