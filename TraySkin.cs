using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// A renderer only: WinForms keeps ownership of commands, accessibility,
// check state, keyboard selection, shortcuts and all click handlers.
internal sealed class TraySkin : ToolStripRenderer
{
    Color Base, Hover, Line, Ink, Dim, Off, Mint, Orange;
    bool? day;
    const TextFormatFlags TextFlags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
        TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
        TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform;
    float scale;
    int U(float value) { return (int)Math.Round(value * scale); }

    public static void Apply(ContextMenuStrip menu)
    {
        if (menu == null) throw new ArgumentNullException("menu");
        var skin = menu.Renderer as TraySkin;
        if (skin != null) { skin.Palette(menu); return; }
        skin = new TraySkin();
        skin.Palette(menu);
        menu.ShowImageMargin = false;
        menu.ShowCheckMargin = false;
        menu.Renderer = skin;
        skin.Measure(menu);
        // Attach after the application's Opening handler so text and hotkeys
        // are measured again when their values change.
        menu.Opening += delegate { skin.Palette(menu); skin.Measure(menu); };
    }

    // The tray menu outlives the WPF windows. Refresh GDI colors at the
    // existing opening event, never on a timer or during per-item painting.
    void Palette(ContextMenuStrip menu)
    {
        if (day == Art.Day) return;
        Base = ColorTranslator.FromHtml(Art.Surface);
        Hover = ColorTranslator.FromHtml(Art.Selected);
        Line = ColorTranslator.FromHtml(Art.Line);
        Ink = ColorTranslator.FromHtml(Art.Ink);
        Dim = ColorTranslator.FromHtml(Art.Muted);
        Mint = ColorTranslator.FromHtml(Art.Mint);
        Orange = ColorTranslator.FromHtml(Lab.Orange);
        Off = Art.Day ? Color.FromArgb(118,136,134) : Color.FromArgb(121,142,141);
        day = Art.Day;
        menu.BackColor = Base;
        menu.ForeColor = Ink;
    }

    static string Hotkey(ToolStripMenuItem item)
    {
        if (!item.ShowShortcutKeys) return "";
        if (!String.IsNullOrEmpty(item.ShortcutKeyDisplayString)) return item.ShortcutKeyDisplayString;
        return item.ShortcutKeys == Keys.None ? "" : new KeysConverter().ConvertToString(item.ShortcutKeys);
    }

    static int WidthOf(Graphics g,string text,Font font)
    {
        return String.IsNullOrEmpty(text) ? 0 : TextRenderer.MeasureText(g,text,font,
            new Size(32767,32767),TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
    }

    void Measure(ContextMenuStrip menu)
    {
        using (var g = menu.CreateGraphics())
        {
            scale = Math.Max(1f,g.DpiX/96f);
            int width = U(253), count = 0, separators = 0;
            int fontHeight = (int)Math.Ceiling(menu.Font.GetHeight(g));
            foreach (ToolStripItem entry in menu.Items)
            {
                var item = entry as ToolStripMenuItem;
                if (item == null) { separators++; continue; }
                int required = WidthOf(g,item.Text,item.Font) + U(57);
                var shortcut = Hotkey(item);
                if (shortcut.Length > 0) required += WidthOf(g,shortcut,item.Font)+U(22);
                if (count == 0) required += U(26);
                width = Math.Max(width,required);
                count++;
            }
            int free = Screen.FromPoint(Control.MousePosition).WorkingArea.Height - U(32+separators*9);
            int row = Math.Max(fontHeight+U(5),Math.Min(U(30),free/Math.Max(1,count)));
            menu.SuspendLayout();
            try
            {
                menu.AutoSize = true;
                menu.Padding = new Padding(1,2,1,3);
                menu.MinimumSize = new Size(width + 2,0);
                foreach (ToolStripItem item in menu.Items)
                {
                    item.AutoSize = false;
                    item.Padding = Padding.Empty;
                    item.Margin = Padding.Empty;
                    item.Size = new Size(width,item is ToolStripSeparator ? U(9) :
                        item == menu.Items[0] ? row + U(13) : row);
                }
            }
            finally { menu.ResumeLayout(true); }
        }
    }

    static void Fill(Graphics g,Color color,int x,int y,int w,int h)
    {
        using (var brush = new SolidBrush(color)) g.FillRectangle(brush,x,y,w,h);
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        e.Graphics.Clear(Base);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        var g = e.Graphics;
        using (var edge = new Pen(Line)) g.DrawRectangle(edge,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        Fill(e.Graphics,Line,U(12),e.Item.Height/2,e.Item.Width-U(24),1);
    }

    // The leading column is drawn together with the row to keep icons and
    // checkmarks aligned even when native menu margins change with DPI.
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) {}
    protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e) {}
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {}

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var item = e.Item as ToolStripMenuItem;
        if (item == null) return;
        var g = e.Graphics;
        bool main = item == e.ToolStrip.Items[0];
        bool quit = item.Text.StartsWith("退出",StringComparison.Ordinal);
        bool hot = item.Enabled && (item.Selected || item.Pressed);
        int w = item.Width, h = item.Height;
        bool active = item.CheckState != CheckState.Unchecked;
        Color color = !item.Enabled ? Off : main || active ? Mint : quit && hot ? Orange : Ink;
        Color glyph = !item.Enabled ? Off : quit ? Orange : main || active || hot ? Mint : Dim;
        Fill(g,Base,1,0,w-1,h);
        if (hot)
        {
            Fill(g,Hover,U(5),0,w-U(10),h);
            Fill(g,quit ? Orange : Mint,U(5),U(5),Math.Max(2,U(2)),h-U(10));
        }
        if (main)
        {
            Fill(g,Line,U(13),h-1,w-U(26),1);
            var state = g.Save();
            g.TranslateTransform(w-U(31),h/2f-U(6)); g.ScaleTransform(scale,scale);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(hot ? Mint : Dim,1.4f))
            {
                g.DrawLine(pen,1,10,10,1);
                g.DrawLines(pen,new[]{new PointF(3,1),new PointF(10,1),new PointF(10,8)});
            }
            g.Restore(state);
        }
        int icon = main ? U(21) : U(16);
        var save = g.Save();
        g.TranslateTransform(U(21)-icon/2f,(h-icon)/2f);
        g.ScaleTransform(icon/16f,icon/16f);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        DrawGlyph(g,item.Text,glyph,main,active);
        g.Restore(save);

        int end = w-U(main ? 40 : 16);
        var hint = Hotkey(item);
        if (hint.Length > 0)
        {
            int size = WidthOf(g,hint,item.Font) + U(2);
            TextRenderer.DrawText(g,hint,item.Font,new Rectangle(end-size,0,size,h),
                item.Enabled ? Dim : Off,TextFlags | TextFormatFlags.Right);
            end -= size+U(14);
        }
        TextRenderer.DrawText(g,item.Text,item.Font,new Rectangle(U(40),0,end-U(40),h),color,TextFlags);
    }

    // Local 16-unit line glyphs, aligned to the same centerline as the text.
    static void Stroke(Graphics g, Pen pen, params float[] coords)
    {
        var points = new PointF[coords.Length/2];
        for (int i=0; i<points.Length; i++) points[i] = new PointF(coords[2*i],coords[2*i+1]);
        g.DrawLines(pen,points);
    }
    void DrawGlyph(Graphics g,string text,Color c,bool main,bool active)
    {
        using (var p = new Pen(c,1.35f))
        using (var b = new SolidBrush(c))
        {
            p.StartCap = p.EndCap = LineCap.Round;
            p.LineJoin = LineJoin.Round;
            if (main)
            {
                g.FillPolygon(b,new[]{new PointF(0.8f,2.2f),new PointF(4.9f,3.7f),new PointF(7.6f,13.8f)});
                g.FillPolygon(b,new[]{new PointF(6.7f,8.2f),new PointF(15.4f,1.7f),new PointF(8.7f,13.8f)});
                using(var signal = new SolidBrush(Orange)) g.FillRectangle(signal,6.6f,1.6f,2.25f,2.25f);
            }
            else if (active)
            {
                g.FillRectangle(b,1.6f,1.6f,12.8f,12.8f);
                p.Color = Base; p.Width = 1.7f; Stroke(g,p,4,8,7,11,12,5.5f);
            }
            else if (text.StartsWith("一键"))
            {
                Stroke(g,p,2,12,10,4); Stroke(g,p,8,2,12,6); Stroke(g,p,2,6,2,2,6,2);
                Stroke(g,p,9,14,14,14,14,9);
            }
            else if (text.StartsWith("搜索"))
            {
                g.DrawEllipse(p,1.6f,1.6f,9.4f,9.4f); Stroke(g,p,10,10,14,14);
            }
            else if (text.StartsWith("新建"))
            {
                Stroke(g,p,2,6,2,2,6,2); Stroke(g,p,10,2,14,2,14,6);
                Stroke(g,p,2,10,2,14,6,14); Stroke(g,p,10,14,14,14,14,10);
                Stroke(g,p,5,8,11,8); Stroke(g,p,8,5,8,11);
            }
            else if (text.StartsWith("映射"))
            {
                Stroke(g,p,1.5f,3,6,3,8,5,14.5f,5,14.5f,13,1.5f,13,1.5f,3);
                Stroke(g,p,2,7.5f,14,7.5f);
            }
            else if (text.StartsWith("常用"))
                Stroke(g,p,4,14,4,2,12,2,12,14,8,11,4,14);
            else if (text.StartsWith("最近"))
            {
                g.DrawEllipse(p,1.8f,1.8f,12.4f,12.4f); Stroke(g,p,8,4,8,8,11,10);
            }
            else if (text.StartsWith("系统监控"))
            {
                g.DrawRectangle(p,1,2,14,10);Stroke(g,p,3,8,5,8,7,5,9,9,11,7,13,7);
                Stroke(g,p,8,12,8,14);Stroke(g,p,5,14,11,14);
            }
            else if (text.StartsWith("刷新"))
            {
                g.DrawArc(p,2,2,12,12,-144,286); Stroke(g,p,2,1.5f,2,5.5f,6,5.5f);
            }
            else if (text.StartsWith("全部"))
            {
                int delta = text.Contains("收起") ? 1 : -1;
                Stroke(g,p,3,4-1.8f*delta,8,4+1.8f*delta,13,4-1.8f*delta);
                Stroke(g,p,3,12+1.8f*delta,8,12-1.8f*delta,13,12+1.8f*delta);
            }
            else if (text.Contains("壁纸"))
            {
                g.DrawRectangle(p,1.5f,2.5f,13,11);
                Stroke(g,p,2,12,6,8,9,11,11.5f,8.5f,14,11);
                g.FillEllipse(b,9,4.5f,2,2);
            }
            else if (text.StartsWith("显示") || text.StartsWith("隐藏"))
            {
                g.DrawBezier(p,1,8,5,1,11,1,15,8); g.DrawBezier(p,1,8,5,15,11,15,15,8);
                g.DrawEllipse(p,6,6,4,4);
            }
            else if (text.StartsWith("撤销"))
            {
                Stroke(g,p,6,2,2,6,6,10); Stroke(g,p,2,6,10,6);
                g.DrawArc(p,6,6,8,8,-90,180); Stroke(g,p,10,14,7,14);
            }
            else if (text.StartsWith("备份"))
            {
                Stroke(g,p,8,2,8,10); Stroke(g,p,4.5f,6.5f,8,10,11.5f,6.5f);
                Stroke(g,p,2,10,2,14,14,14,14,10);
            }
            else if (text.StartsWith("设置"))
            {
                Stroke(g,p,2,5,5,5); Stroke(g,p,8,5,14,5); g.DrawEllipse(p,5,3.5f,3,3);
                Stroke(g,p,2,11,9,11); Stroke(g,p,12,11,14,11); g.DrawEllipse(p,9,9.5f,3,3);
            }
            else if (text.StartsWith("退出"))
            {
                g.DrawArc(p,2,2.5f,12,12,-55,290); Stroke(g,p,8,1,8,7);
            }
            else g.DrawRectangle(p,3,3,10,10);
        }
    }
}
