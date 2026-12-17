using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Reflection;
using System.Windows.Forms;

namespace QuickSnap
{
    internal enum IconKind
    {
        Select, Rect, Ellipse, Emoji, Arrow, Pen, Highlight, Mosaic, Text, Step,
        Translate, Ocr, ScrollCapture,
        Undo, Redo, Save, Pin, Share, Cancel, Confirm, More,
        ColorDot, WidthChip, FontText, FontSizeChip, Palette,
        Blur, Solid, Beautify, Window, TopMost, Record, Magnifier, Pdf, Stitch, Batch, Gap
    }

    // 深色工具条容器：圆角背景 + 细边框
    internal class ToolbarPanel : Panel
    {
        public int Radius = 12;

        public ToolbarPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Color.FromArgb(43, 43, 43);
            Height = 50;
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            using (GraphicsPath p = Round(new Rectangle(0, 0, Width, Height), Radius))
                Region = new Region(p);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Round(new Rectangle(0, 0, Width - 1, Height - 1), Radius))
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(43, 43, 43))) g.FillPath(b, p);
                using (Pen pen = new Pen(Color.FromArgb(70, 70, 70))) g.DrawPath(pen, p);
            }
        }

        internal static GraphicsPath Round(Rectangle r, int radius)
        {
            int d = radius * 2;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    internal class IconButton : Control
    {
        public IconKind Kind;
        public bool Active;
        public bool Primary; // 主操作按钮（绿色实心底色）
        public string Tip = "";
        public Color DotColor = Color.FromArgb(255, 60, 60);
        public float WidthValue = 3;

        private bool _hover;
        private static readonly Color IconColor = Color.FromArgb(228, 228, 228);
        private static readonly Color DimColor = Color.FromArgb(105, 105, 105);
        private static readonly Color HoverBg = Color.FromArgb(64, 64, 64);
        private static readonly Color ActiveBg = Color.FromArgb(78, 78, 78);
        private static readonly Color PrimaryColor = Color.FromArgb(35, 197, 94);

        public IconButton(IconKind kind)
        {
            Kind = kind;
            Size = new Size(30, 30);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.FromArgb(43, 43, 43);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            // 绿色主按钮：整块实心底色 + 白色对勾（微信截图「完成」）
            if (Kind == IconKind.Confirm && Primary)
            {
                Color bg = !Enabled ? Color.FromArgb(62, 62, 62)
                         : _hover ? Color.FromArgb(56, 214, 112) : PrimaryColor;
                using (GraphicsPath p = ToolbarPanel.Round(new Rectangle(1, 1, Width - 3, Height - 3), 8))
                using (SolidBrush b = new SolidBrush(bg)) g.FillPath(b, p);
                int sz = Math.Max(12, (int)(Height * 0.5f));
                IconPainter.Draw(g, Kind, new Rectangle((Width - sz) / 2, (Height - sz) / 2, sz, sz), Color.White);
                return;
            }

            if (Active || (_hover && Enabled))
            {
                using (GraphicsPath p = ToolbarPanel.Round(new Rectangle(1, 1, Width - 3, Height - 3), 6))
                using (SolidBrush b = new SolidBrush(Active ? ActiveBg : HoverBg)) g.FillPath(b, p);
            }

            Color c = Enabled ? IconColor : DimColor;
            int icon = Math.Max(12, (int)(Height * 0.6f));
            Rectangle box = new Rectangle((Width - icon) / 2, (Height - icon) / 2, icon, icon);

            if (Kind == IconKind.Cancel) c = Enabled ? Color.FromArgb(241, 85, 76) : DimColor;
            if (Kind == IconKind.Confirm) c = Enabled ? Color.FromArgb(35, 197, 94) : DimColor;

            switch (Kind)
            {
                case IconKind.ColorDot:
                    {
                        int d = Math.Max(10, Height - 10);
                        Rectangle dot = new Rectangle((Width - d) / 2, (Height - d) / 2, d, d);
                        using (SolidBrush b = new SolidBrush(DotColor)) g.FillEllipse(b, dot);
                        using (Pen p = new Pen(Color.FromArgb(200, 255, 255, 255), Math.Max(1f, d * 0.055f))) g.DrawEllipse(p, dot);
                    }
                    break;
                case IconKind.WidthChip:
                case IconKind.FontSizeChip:
                    {
                        int h = icon * 3 / 4;
                        Rectangle chip = new Rectangle(box.X, box.Y + (icon - h) / 2, icon, h);
                        using (GraphicsPath p = ToolbarPanel.Round(chip, Math.Max(3, icon / 7)))
                        using (Pen pen = new Pen(c, Math.Max(1f, icon * 0.055f))) g.DrawPath(pen, p);
                        DrawText(g, ((int)WidthValue).ToString(), new Rectangle(chip.X - 2, chip.Y - 1, chip.Width - 3, chip.Height - 1), c, icon * 0.40f, FontStyle.Bold);
                        using (SolidBrush sb = new SolidBrush(c))
                        {
                            float cx = chip.Right - icon * 0.22f, cy = chip.Bottom - icon * 0.20f;
                            float d = Math.Max(2f, icon * 0.09f);
                            g.FillPolygon(sb, new PointF[] {
                                new PointF(cx - d, cy), new PointF(cx + d, cy), new PointF(cx, cy + d * 1.2f) });
                        }
                    }
                    break;
                case IconKind.FontText:
                    {
                        DrawText(g, "A", new Rectangle(box.X + icon / 8, box.Y, icon, icon * 3 / 4), c, icon * 0.46f, FontStyle.Bold);
                        DrawText(g, "a", new Rectangle(box.X + icon / 2, box.Y + icon / 3, icon * 3 / 5, icon * 3 / 5), c, icon * 0.28f, FontStyle.Regular);
                    }
                    break;
                default:
                    IconPainter.Draw(g, Kind, box, c);
                    break;
            }
        }

        internal static void DrawText(Graphics g, string s, Rectangle r, Color c, float size, FontStyle style)
        {
            Font f = FontCache.Get("Microsoft YaHei", size, style);
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (SolidBrush b = new SolidBrush(c))
                g.DrawString(s, f, b, r, sf);
        }
    }

    internal static class IconPainter
    {
        public static void Draw(Graphics g, IconKind k, Rectangle b, Color c)
        {
            // 以 18x18 设计尺寸绘制，按目标尺寸整体缩放（矢量，放大不失真）
            float f = b.Width / 18f;
            GraphicsState st = g.Save();
            if (Math.Abs(f - 1f) > 0.01f)
            {
                g.ScaleTransform(f, f);
                b = new Rectangle((int)Math.Round(b.X / f), (int)Math.Round(b.Y / f), 18, 18);
            }
            DrawCore(g, k, b, c);
            g.Restore(st);
        }

        private static void DrawCore(Graphics g, IconKind k, Rectangle b, Color c)
        {
            float x = b.X, y = b.Y, w = b.Width, h = b.Height;
            using (Pen p = new Pen(c, 1.6f))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                switch (k)
                {
                    case IconKind.Select:
                        using (SolidBrush sb = new SolidBrush(c))
                            g.FillPolygon(sb, new PointF[] {
                                new PointF(x + 4.2f, y + 2.2f), new PointF(x + 4.2f, y + 15.2f),
                                new PointF(x + 7.6f, y + 11.9f), new PointF(x + 9.7f, y + 16.2f),
                                new PointF(x + 11.6f, y + 15.3f), new PointF(x + 9.5f, y + 11.1f),
                                new PointF(x + 13.9f, y + 10.8f) });
                        break;
                    case IconKind.Highlight:
                        using (Pen hp = new Pen(c, 4.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                            g.DrawLine(hp, x + 4.6f, y + 13.4f, x + 12.6f, y + 4.6f);
                        using (Pen under = new Pen(c, 1.4f))
                            g.DrawLine(under, x + 3.2f, y + 15.6f, x + 14.8f, y + 15.6f);
                        break;
                    case IconKind.Step:
                        using (Pen sp = new Pen(c, 1.6f))
                            g.DrawEllipse(sp, x + 2.6f, y + 2.6f, w - 5.2f, h - 5.2f);
                        IconButton.DrawText(g, "1", new Rectangle((int)x, (int)y + 1, (int)w, (int)h), c, 8.5f, FontStyle.Bold);
                        break;
                    case IconKind.Rect:
                        g.DrawRectangle(p, x + 2.5f, y + 2.5f, w - 5, h - 5);
                        break;
                    case IconKind.Ellipse:
                        g.DrawEllipse(p, x + 2.5f, y + 2.5f, w - 5, h - 5);
                        break;
                    case IconKind.Emoji:
                        g.DrawEllipse(p, x + 2.5f, y + 2.5f, w - 5, h - 5);
                        using (SolidBrush sb = new SolidBrush(c))
                        {
                            g.FillEllipse(sb, x + 6.2f, y + 6.6f, 1.9f, 1.9f);
                            g.FillEllipse(sb, x + 9.9f, y + 6.6f, 1.9f, 1.9f);
                        }
                        g.DrawArc(p, x + 5.6f, y + 7.2f, w - 11.2f, h - 12.2f, 20, 140);
                        break;
                    case IconKind.Arrow:
                        g.DrawLine(p, x + 3, y + 15, x + 14.2f, y + 3.8f);
                        g.DrawLine(p, x + 14.2f, y + 3.8f, x + 8.4f, y + 4.4f);
                        g.DrawLine(p, x + 14.2f, y + 3.8f, x + 13.6f, y + 9.6f);
                        break;
                    case IconKind.Pen:
                        using (Pen pp = new Pen(c, 3.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                            g.DrawLine(pp, x + 5.2f, y + 12.8f, x + 12.2f, y + 5.8f);
                        using (SolidBrush sb = new SolidBrush(c))
                        {
                            PointF[] tip = { new PointF(x + 3.0f, y + 15.2f), new PointF(x + 4.3f, y + 11.0f), new PointF(x + 7.3f, y + 14.0f) };
                            g.FillPolygon(sb, tip);
                        }
                        break;
                    case IconKind.Mosaic:
                        using (SolidBrush sb = new SolidBrush(c))
                        {
                            float cell = 4.2f;
                            for (int i = 0; i < 3; i++)
                                for (int j = 0; j < 3; j++)
                                    if (((i + j) & 1) == 0)
                                        g.FillRectangle(sb, x + 2.7f + i * cell, y + 2.7f + j * cell, cell, cell);
                        }
                        g.DrawRectangle(p, x + 2.5f, y + 2.5f, w - 5, h - 5);
                        break;
                    case IconKind.Text:
                        IconButton.DrawText(g, "T", new Rectangle((int)x, (int)y - 1, (int)w, (int)h), c, 12f, FontStyle.Bold);
                        break;
                    case IconKind.Translate:
                        using (Pen pen = new Pen(c, 1.2f))
                        {
                            g.DrawRectangle(pen, x + 1.5f, y + 6.5f, 9.5f, 9.5f);
                            using (SolidBrush bg = new SolidBrush(Color.FromArgb(43, 43, 43))) g.FillRectangle(bg, x + 7f, y + 1f, 9.5f, 9.5f);
                            g.DrawRectangle(pen, x + 7f, y + 1f, 9.5f, 9.5f);
                        }
                        IconButton.DrawText(g, "文", new Rectangle((int)x, (int)y + 5, 12, 12), c, 6.5f, FontStyle.Regular);
                        IconButton.DrawText(g, "A", new Rectangle((int)x + 6, (int)y, 12, 12), c, 7f, FontStyle.Bold);
                        break;
                    case IconKind.Ocr:
                        using (Pen pen = new Pen(c, 1.5f))
                        {
                            float L = 4.2f;
                            g.DrawLines(pen, new PointF[] { new PointF(x + 2, y + 2 + L), new PointF(x + 2, y + 2), new PointF(x + 2 + L, y + 2) });
                            g.DrawLines(pen, new PointF[] { new PointF(x + w - 2 - L, y + 2), new PointF(x + w - 2, y + 2), new PointF(x + w - 2, y + 2 + L) });
                            g.DrawLines(pen, new PointF[] { new PointF(x + 2, y + h - 2 - L), new PointF(x + 2, y + h - 2), new PointF(x + 2 + L, y + h - 2) });
                            g.DrawLines(pen, new PointF[] { new PointF(x + w - 2 - L, y + h - 2), new PointF(x + w - 2, y + h - 2), new PointF(x + w - 2, y + h - 2 - L) });
                        }
                        IconButton.DrawText(g, "文", new Rectangle((int)x, (int)y + 1, (int)w, (int)h), c, 8f, FontStyle.Regular);
                        break;
                    case IconKind.ScrollCapture:
                        using (Pen pen = new Pen(c, 1.4f) { DashStyle = DashStyle.Dash })
                            g.DrawRectangle(pen, x + 4.5f, y + 1.5f, w - 9, h - 3);
                        g.DrawLine(p, x + 9, y + 4.5f, x + 9, y + 7.5f);
                        g.DrawLine(p, x + 9, y + 4.5f, x + 7.2f, y + 6.2f);
                        g.DrawLine(p, x + 9, y + 4.5f, x + 10.8f, y + 6.2f);
                        g.DrawLine(p, x + 9, y + 13.5f, x + 9, y + 10.5f);
                        g.DrawLine(p, x + 9, y + 13.5f, x + 7.2f, y + 11.8f);
                        g.DrawLine(p, x + 9, y + 13.5f, x + 10.8f, y + 11.8f);
                        break;
                    case IconKind.Undo:
                        DrawCurvedArrow(g, b, c, false);
                        break;
                    case IconKind.Redo:
                        DrawCurvedArrow(g, b, c, true);
                        break;
                    case IconKind.Save:
                        g.DrawLine(p, x + 9, y + 2.5f, x + 9, y + 10.5f);
                        g.DrawLine(p, x + 9, y + 11.5f, x + 5.6f, y + 8.1f);
                        g.DrawLine(p, x + 9, y + 11.5f, x + 12.4f, y + 8.1f);
                        g.DrawLines(p, new PointF[] { new PointF(x + 3, y + 12.5f), new PointF(x + 3, y + 15.5f), new PointF(x + 15, y + 15.5f), new PointF(x + 15, y + 12.5f) });
                        break;
                    case IconKind.Pin:
                        using (Pen pen = new Pen(c, 1.5f))
                        {
                            g.DrawEllipse(pen, x + 6.2f, y + 1.8f, 5.6f, 5.2f);
                            g.DrawLine(pen, x + 9, y + 7.2f, x + 9, y + 15.5f);
                        }
                        break;
                    case IconKind.Share:
                        using (Pen pen = new Pen(c, 1.6f))
                        {
                            g.DrawLines(pen, new PointF[] { new PointF(x + 2.5f, y + 15), new PointF(x + 2.5f, y + 8), new PointF(x + 10f, y + 8) });
                            g.DrawLines(pen, new PointF[] { new PointF(x + 10.5f, y + 8), new PointF(x + 8.4f, y + 4.6f), new PointF(x + 15.5f, y + 8), new PointF(x + 8.4f, y + 11.4f), new PointF(x + 10.5f, y + 8) });
                        }
                        break;
                    case IconKind.Cancel:
                        using (Pen pen = new Pen(c, 1.9f))
                        {
                            g.DrawLine(pen, x + 4, y + 4, x + 14, y + 14);
                            g.DrawLine(pen, x + 14, y + 4, x + 4, y + 14);
                        }
                        break;
                    case IconKind.Confirm:
                        using (Pen pen = new Pen(c, 2.1f))
                            g.DrawLines(pen, new PointF[] { new PointF(x + 3, y + 9.6f), new PointF(x + 7.2f, y + 13.6f), new PointF(x + 15, y + 4.4f) });
                        break;
                    case IconKind.More:
                        using (SolidBrush sb = new SolidBrush(c))
                        {
                            g.FillEllipse(sb, x + 2.6f, y + 7.9f, 2.2f, 2.2f);
                            g.FillEllipse(sb, x + 7.9f, y + 7.9f, 2.2f, 2.2f);
                            g.FillEllipse(sb, x + 13.2f, y + 7.9f, 2.2f, 2.2f);
                        }
                        break;
                    case IconKind.Palette:
                        {
                            Color[] wheel = {
                                Color.FromArgb(255, 82, 82), Color.FromArgb(255, 186, 0),
                                Color.FromArgb(0, 214, 96), Color.FromArgb(45, 150, 255),
                                Color.FromArgb(120, 100, 255), Color.FromArgb(190, 90, 255)
                            };
                            RectangleF ring = new RectangleF(x + 2.4f, y + 2.4f, w - 4.8f, h - 4.8f);
                            for (int i = 0; i < wheel.Length; i++)
                            {
                                using (Pen wp = new Pen(wheel[i], 3.6f))
                                    g.DrawArc(wp, ring, i * 60 - 90, 62);
                            }
                            using (SolidBrush sb = new SolidBrush(c))
                                g.FillEllipse(sb, x + w / 2f - 3.2f, y + h / 2f - 3.2f, 6.4f, 6.4f);
                        }
                        break;
                    case IconKind.Blur:
                        g.DrawRectangle(p, x + 2.5f, y + 2.5f, w - 5, h - 5);
                        using (SolidBrush sb = new SolidBrush(c))
                        {
                            g.FillEllipse(sb, x + 5.0f, y + 7.6f, 2.0f, 2.0f);
                            g.FillEllipse(sb, x + 7.4f, y + 6.4f, 3.2f, 3.2f);
                            g.FillEllipse(sb, x + 10.8f, y + 7.2f, 2.4f, 2.4f);
                        }
                        break;
                    case IconKind.Solid:
                        g.DrawRectangle(p, x + 2.5f, y + 2.5f, w - 5, h - 5);
                        using (SolidBrush sb = new SolidBrush(c))
                            g.FillRectangle(sb, x + 5.0f, y + 5.0f, w - 10, h - 10);
                        break;
                    case IconKind.Beautify:
                        using (GraphicsPath gp = ToolbarPanel.Round(
                            new Rectangle((int)(x + 2f), (int)(y + 2f), (int)(w - 6f), (int)(h - 7f)), 3))
                            g.DrawPath(p, gp);
                        g.DrawLine(p, x + 4.6f, y + 15.4f, x + 15.4f, y + 15.4f);
                        break;
                    case IconKind.Window:
                        g.DrawRectangle(p, x + 2.5f, y + 3.5f, w - 5, h - 7);
                        g.DrawLine(p, x + 2.5f, y + 7.4f, x + w - 2.5f, y + 7.4f);
                        break;
                    case IconKind.TopMost:
                        g.DrawLine(p, x + 3f, y + 3.4f, x + 15f, y + 3.4f);
                        g.DrawLine(p, x + 9f, y + 15.2f, x + 9f, y + 6.4f);
                        g.DrawLine(p, x + 9f, y + 6.4f, x + 5.6f, y + 9.8f);
                        g.DrawLine(p, x + 9f, y + 6.4f, x + 12.4f, y + 9.8f);
                        break;
                    case IconKind.Record:
                        g.DrawEllipse(p, x + 2.5f, y + 2.5f, w - 5, h - 5);
                        using (SolidBrush sb = new SolidBrush(c))
                            g.FillEllipse(sb, x + 6.6f, y + 6.6f, 4.8f, 4.8f);
                        break;
                    case IconKind.Magnifier:
                        g.DrawEllipse(p, x + 2.5f, y + 2.5f, 9.5f, 9.5f);
                        g.DrawLine(p, x + 11.2f, y + 11.2f, x + 15.4f, y + 15.4f);
                        break;
                    case IconKind.Pdf:
                        g.DrawLines(p, new PointF[] {
                            new PointF(x + 4.2f, y + 2.5f), new PointF(x + 10.4f, y + 2.5f),
                            new PointF(x + 13.8f, y + 6.2f), new PointF(x + 13.8f, y + 15.5f),
                            new PointF(x + 4.2f, y + 15.5f), new PointF(x + 4.2f, y + 2.5f) });
                        g.DrawLines(p, new PointF[] {
                            new PointF(x + 10.4f, y + 2.5f), new PointF(x + 10.4f, y + 6.2f),
                            new PointF(x + 13.8f, y + 6.2f) });
                        break;
                    case IconKind.Stitch:
                        g.DrawRectangle(p, x + 3.5f, y + 2.5f, w - 7, 4.8f);
                        g.DrawRectangle(p, x + 3.5f, y + 10.7f, w - 7, 4.8f);
                        break;
                    case IconKind.Batch:
                        g.DrawRectangle(p, x + 2.5f, y + 3.5f, w - 5, h - 7);
                        g.DrawRectangle(p, x + 5.0f, y + 6.0f, w - 10, h - 12);
                        break;
                    case IconKind.Gap:
                        g.DrawRectangle(p, x + 4.5f, y + 2.0f, w - 9, 5.0f);
                        g.DrawRectangle(p, x + 4.5f, y + 11.0f, w - 9, 5.0f);
                        using (Pen dp = new Pen(c, 1.2f) { DashStyle = DashStyle.Dash })
                            g.DrawLine(dp, x + 2.0f, y + 9.0f, x + 16.0f, y + 9.0f);
                        break;
                }
            }
        }

        private static void DrawCurvedArrow(Graphics g, Rectangle b, Color c, bool mirror)
        {
            GraphicsState st = g.Save();
            if (mirror)
            {
                g.TranslateTransform(b.X + b.Width, b.Y);
                g.ScaleTransform(-1, 1);
                g.TranslateTransform(-b.X, -b.Y);
            }
            using (Pen p = new Pen(c, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                Rectangle arc = new Rectangle(b.X + 3, b.Y + 3, b.Width - 6, b.Height - 6);
                g.DrawArc(p, arc, 150, 195);
                double a = 150 * Math.PI / 180.0;
                float px = arc.X + arc.Width / 2f + (float)(arc.Width / 2f * Math.Cos(a));
                float py = arc.Y + arc.Height / 2f + (float)(arc.Height / 2f * Math.Sin(a));
                using (SolidBrush sb = new SolidBrush(c))
                {
                    PointF[] head = { new PointF(px - 4.6f, py), new PointF(px + 1.6f, py - 3.4f), new PointF(px + 1.6f, py + 3.4f) };
                    g.FillPolygon(sb, head);
                }
            }
            g.Restore(st);
        }
    }

    // 深色/浅色右键菜单配色（跟随系统主题，与工具条一致）
    internal class DarkMenuColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.MenuBg; } }
        public override Color ImageMarginGradientBegin { get { return Theme.MenuBg; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.MenuBg; } }
        public override Color ImageMarginGradientEnd { get { return Theme.MenuBg; } }
        public override Color MenuBorder { get { return Theme.MenuBorder; } }
        public override Color MenuItemBorder { get { return Theme.MenuHover; } }
        public override Color MenuItemSelected { get { return Theme.MenuHover; } }
        public override Color MenuItemSelectedGradientBegin { get { return Theme.MenuHover; } }
        public override Color MenuItemSelectedGradientEnd { get { return Theme.MenuHover; } }
        public override Color MenuItemPressedGradientBegin { get { return Theme.MenuBg; } }
        public override Color MenuItemPressedGradientEnd { get { return Theme.MenuBg; } }
        public override Color CheckBackground { get { return Theme.Accent; } }
        public override Color CheckSelectedBackground { get { return Theme.Accent; } }
        public override Color CheckPressedBackground { get { return Theme.Accent; } }
        public override Color SeparatorDark { get { return Theme.MenuBorder; } }
        public override Color SeparatorLight { get { return Theme.MenuBorder; } }
    }

    // 深色/浅色菜单渲染：圆角悬停、细分隔线、快捷键灰字、禁用态变暗（托盘菜单与贴图菜单共用）
    internal class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkMenuColorTable()) { RoundedEdges = true; }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            ToolStripItem item = e.Item;
            if (!item.Selected || !item.Enabled) return;
            Rectangle r = new Rectangle(3, 1, item.Width - 7, item.Height - 2);
            if (r.Width <= 0 || r.Height <= 0) return;
            using (GraphicsPath p = ToolbarPanel.Round(r, 5))
            using (SolidBrush b = new SolidBrush(Theme.MenuHover)) e.Graphics.FillPath(b, p);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            ToolStripMenuItem mi = e.Item as ToolStripMenuItem;
            if (!e.Item.Enabled) e.TextColor = Theme.TextOff;
            else if (mi != null && mi.ShortcutKeyDisplayString != null && mi.ShortcutKeyDisplayString == e.Text)
                e.TextColor = Theme.TextDim;
            else e.TextColor = Theme.Text;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            Rectangle r = e.Item.Bounds;
            int y = r.Top + r.Height / 2;
            using (Pen p = new Pen(Theme.MenuBorder))
                e.Graphics.DrawLine(p, r.Left + 12, y, r.Right - 12, y);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = e.Item.Enabled ? Theme.Text : Theme.TextOff;
            base.OnRenderArrow(e);
        }
    }

    // 统一主题：跟随系统深色/浅色自动切换配色，一键应用到窗体与全部子控件（只改配色与控件样式，不动布局与业务字段）
    internal static class Theme
    {
        // 系统为深色模式时为 true（App 启动与打开菜单时用 Refresh 重新读取）
        public static bool IsDark = true;

        // 锁定配色（预览/测试用）：锁定时 Refresh 不再覆盖 IsDark
        public static bool Locked = false;

        public static Color WindowBg { get { return IsDark ? Color.FromArgb(43, 43, 43) : Color.FromArgb(243, 243, 243); } }
        public static Color PanelBg { get { return IsDark ? Color.FromArgb(36, 36, 36) : Color.FromArgb(228, 228, 228); } }
        public static Color InputBg { get { return IsDark ? Color.FromArgb(28, 28, 28) : Color.FromArgb(255, 255, 255); } }
        public static Color RowBg { get { return IsDark ? Color.FromArgb(36, 36, 36) : Color.FromArgb(249, 249, 249); } }
        public static Color Border { get { return IsDark ? Color.FromArgb(70, 70, 70) : Color.FromArgb(202, 202, 202); } }
        public static Color Text { get { return IsDark ? Color.FromArgb(228, 228, 228) : Color.FromArgb(32, 32, 32); } }
        public static Color TextDim { get { return IsDark ? Color.FromArgb(150, 150, 150) : Color.FromArgb(110, 110, 110); } }
        public static Color TextOff { get { return IsDark ? Color.FromArgb(112, 112, 112) : Color.FromArgb(158, 158, 158); } }
        public static Color Accent { get { return IsDark ? Color.FromArgb(0, 214, 96) : Color.FromArgb(0, 166, 78); } }
        public static Color AccentDim { get { return IsDark ? Color.FromArgb(30, 78, 54) : Color.FromArgb(214, 240, 224); } }
        public static Color ButtonBg { get { return IsDark ? Color.FromArgb(60, 60, 60) : Color.FromArgb(250, 250, 250); } }
        public static Color ButtonHover { get { return IsDark ? Color.FromArgb(74, 74, 74) : Color.FromArgb(232, 232, 232); } }
        public static Color ButtonDown { get { return IsDark ? Color.FromArgb(88, 88, 88) : Color.FromArgb(220, 220, 220); } }
        public static Color ButtonOff { get { return IsDark ? Color.FromArgb(49, 49, 49) : Color.FromArgb(240, 240, 240); } }
        public static Color MenuBg { get { return IsDark ? Color.FromArgb(48, 48, 48) : Color.FromArgb(250, 250, 250); } }
        public static Color MenuHover { get { return IsDark ? Color.FromArgb(64, 64, 64) : Color.FromArgb(230, 230, 230); } }
        public static Color MenuBorder { get { return IsDark ? Color.FromArgb(70, 70, 70) : Color.FromArgb(198, 198, 198); } }
        public static Color Primary { get { return IsDark ? Color.FromArgb(0, 158, 72) : Color.FromArgb(0, 166, 78); } }
        public static Color PrimaryDown { get { return IsDark ? Color.FromArgb(0, 128, 60) : Color.FromArgb(0, 140, 66); } }

        // 选中行/下拉项文字：深色底用白字，浅色底用正文色
        public static Color TextOnAccent { get { return IsDark ? Color.White : Text; } }

        // 读取系统「应用深色模式」设置，读不到时保持深色
        public static void Refresh()
        {
            if (Locked) return;
            try
            {
                using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object v = key.GetValue("AppsUseLightTheme");
                        if (v is int) IsDark = (int)v == 0;
                    }
                }
            }
            catch { }
        }

        public static Font Font(float size, FontStyle style) { return FontCache.Get("Microsoft YaHei", size, style); }

        // 整窗应用：窗体配色 + 字体 + 逐个控件换肤（递归）
        public static void Apply(Form form)
        {
            if (form == null) return;
            form.SuspendLayout();
            Refresh();   // 每个窗口打开时都对齐当前系统主题
            // 先记录各控件原本的底色，用于识别「颜色色块」等自定义控件（换肤后 BackColor 会被父级同化）
            Dictionary<Control, Color> original = new Dictionary<Control, Color>();
            CollectBackColors(form, original);
            form.BackColor = WindowBg;
            form.ForeColor = Text;
            // 字体保持系统默认：既有窗口是固定坐标布局，换字体会挤占标签宽度
            SkinChildren(form, original);
            Button accept = form.AcceptButton as Button;
            if (accept != null) StylePrimary(accept);
            form.ResumeLayout(false);
            form.PerformLayout();
        }

        private static void CollectBackColors(Control parent, Dictionary<Control, Color> map)
        {
            foreach (Control c in parent.Controls)
            {
                map[c] = c.BackColor;
                if (c.HasChildren) CollectBackColors(c, map);
            }
        }

        private static Color Original(Dictionary<Control, Color> map, Control c)
        {
            Color color;
            return (map != null && map.TryGetValue(c, out color)) ? color : SystemColors.Control;
        }

        private static void SkinChildren(Control parent, Dictionary<Control, Color> map)
        {
            // 快照：换肤过程中可能向父级追加控件（如自绘标签条）
            Control[] children = new Control[parent.Controls.Count];
            parent.Controls.CopyTo(children, 0);
            foreach (Control c in children)
            {
                Skin(c, map);
                if (c is ListView || c is ComboBox || c is NumericUpDown || c is TextBoxBase) continue;
                if (c.HasChildren) SkinChildren(c, map);
            }
        }

        private static void Skin(Control c, Dictionary<Control, Color> map)
        {
            Button b = c as Button;
            if (b != null) { StyleButton(b, Original(map, c)); return; }

            TextBoxBase tb = c as TextBoxBase;
            if (tb != null)
            {
                tb.BorderStyle = BorderStyle.FixedSingle;
                tb.BackColor = InputBg;
                tb.ForeColor = Text;
                return;
            }

            NumericUpDown num = c as NumericUpDown;
            if (num != null)
            {
                num.BorderStyle = BorderStyle.FixedSingle;
                num.BackColor = InputBg;
                num.ForeColor = Text;
                return;
            }

            ComboBox cb = c as ComboBox;
            if (cb != null) { StyleCombo(cb); return; }

            ListView lv = c as ListView;
            if (lv != null) { StyleList(lv); return; }

            TabControl tc = c as TabControl;
            if (tc != null) { StyleTabs(tc); return; }

            Label l = c as Label;
            if (l != null)
            {
                l.ForeColor = IsDim(l.ForeColor) ? TextDim : Text;
                return;
            }

            CheckBox chk = c as CheckBox;
            if (chk != null) { chk.BackColor = Color.Transparent; chk.ForeColor = Text; return; }

            RadioButton rb = c as RadioButton;
            if (rb != null) { rb.BackColor = Color.Transparent; rb.ForeColor = Text; return; }

            GroupBox gb = c as GroupBox;
            if (gb != null) { gb.BackColor = WindowBg; gb.ForeColor = Text; return; }

            TrackBar bar = c as TrackBar;
            if (bar != null) { bar.BackColor = WindowBg; bar.ForeColor = Text; return; }

            TabPage page = c as TabPage;
            if (page != null) { page.BackColor = WindowBg; page.ForeColor = Text; return; }

            // 普通容器（Panel / FlowLayoutPanel / SplitterPanel 等）只改默认底色
            if (Original(map, c) == SystemColors.Control) c.BackColor = WindowBg;
        }

        private static bool IsDim(Color c)
        {
            return c == Color.DimGray || c == Color.Gray || c == SystemColors.GrayText
                || c == Color.DarkGray || c == SystemColors.ControlDark;
        }

        // 普通按钮：深灰底 + 细边框 + 圆角 + 悬停/按下反馈
        private static void StyleButton(Button b, Color originalBack)
        {
            if (b.Tag is Color) return;                                 // 颜色色块按钮保留真实颜色
            if (originalBack != SystemColors.Control) return;            // 已被显式设置底色的按钮不覆盖
            b.UseVisualStyleBackColor = false;
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = ButtonBg;
            b.ForeColor = Text;
            b.Cursor = Cursors.Hand;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Border;
            b.FlatAppearance.MouseOverBackColor = ButtonHover;
            b.FlatAppearance.MouseDownBackColor = ButtonDown;
            b.EnabledChanged += (s, e) =>
            {
                b.BackColor = b.Enabled ? ButtonBg : ButtonOff;
                b.ForeColor = b.Enabled ? Text : TextOff;
            };
            b.BackColor = b.Enabled ? ButtonBg : ButtonOff;
            b.ForeColor = b.Enabled ? Text : TextOff;
            b.SizeChanged += (s, e) => RoundRegion(b, 5);
            RoundRegion(b, 5);
        }

        // 主操作按钮（窗体的 AcceptButton）：绿色实心
        private static void StylePrimary(Button b)
        {
            b.UseVisualStyleBackColor = false;
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = Primary;
            b.ForeColor = Color.White;
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = Accent;
            b.FlatAppearance.MouseDownBackColor = PrimaryDown;
            b.Font = Font(9f, FontStyle.Bold);
        }

        private static void RoundRegion(Control c, int radius)
        {
            if (c.Width <= radius * 2 || c.Height <= radius * 2) return;
            using (GraphicsPath p = ToolbarPanel.Round(new Rectangle(0, 0, c.Width, c.Height), radius))
            {
                Region old = c.Region;
                c.Region = new Region(p);
                if (old != null) old.Dispose();
            }
        }

        private static void StyleCombo(ComboBox cb)
        {
            cb.FlatStyle = FlatStyle.Flat;
            cb.BackColor = InputBg;
            cb.ForeColor = Text;
            cb.DrawMode = DrawMode.OwnerDrawFixed;
            cb.ItemHeight = Math.Max(18, cb.Font.Height + 6);
            cb.DrawItem += ComboDrawItem;
        }

        private static void ComboDrawItem(object sender, DrawItemEventArgs e)
        {
            ComboBox cb = (ComboBox)sender;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            using (SolidBrush b = new SolidBrush(selected ? AccentDim : InputBg)) e.Graphics.FillRectangle(b, e.Bounds);
            string text = (e.Index >= 0 && e.Index < cb.Items.Count) ? Convert.ToString(cb.Items[e.Index]) : "";
            Rectangle r = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 8), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, text, cb.Font, r, selected ? TextOnAccent : Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }

        private static void StyleList(ListView lv)
        {
            SetDoubleBuffered(lv);
            lv.BackColor = InputBg;
            lv.ForeColor = Text;
            lv.BorderStyle = BorderStyle.FixedSingle;
            if (lv.View != View.Details) return;
            lv.OwnerDraw = true;
            lv.DrawColumnHeader += ListHeader;
            lv.DrawItem += ListItem;
            lv.DrawSubItem += ListSubItem;
            // 表头右侧的空白由系统绘制（浅色），把末列补满可视宽度即可遮住
            lv.SizeChanged += (s, e) => FillLastColumn(lv);
            lv.HandleCreated += (s, e) => FillLastColumn(lv);
            FillLastColumn(lv);
        }

        private static void FillLastColumn(ListView lv)
        {
            if (lv.Columns.Count == 0) return;
            int sum = 6;
            for (int i = 0; i < lv.Columns.Count; i++) sum += lv.Columns[i].Width;
            int delta = lv.ClientSize.Width - sum;
            if (delta > 0) lv.Columns[lv.Columns.Count - 1].Width += delta;
        }

        private static void ListHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            ListView lv = (ListView)sender;
            using (SolidBrush b = new SolidBrush(PanelBg)) e.Graphics.FillRectangle(b, e.Bounds);
            using (Pen p = new Pen(Border))
            {
                e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                if (e.ColumnIndex > 0)
                    e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Top + 7, e.Bounds.Left, e.Bounds.Bottom - 8);
            }
            Rectangle r = new Rectangle(e.Bounds.X + 9, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 14), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, lv.Font, r, TextDim,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }

        private static void ListItem(object sender, DrawListViewItemEventArgs e)
        {
            Color bg = e.Item.Selected ? AccentDim : (e.ItemIndex % 2 == 1 ? RowBg : InputBg);
            using (SolidBrush b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
        }

        private static void ListSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            ListView lv = (ListView)sender;
            Color fg = e.Item.Selected ? TextOnAccent : Text;
            Rectangle r = e.Bounds;
            if (e.ColumnIndex == 0 && lv.SmallImageList != null
                && e.Item.ImageIndex >= 0 && e.Item.ImageIndex < lv.SmallImageList.Images.Count)
            {
                int iw = lv.SmallImageList.ImageSize.Width, ih = lv.SmallImageList.ImageSize.Height;
                int top = r.Y + Math.Max(0, (r.Height - ih) / 2);
                lv.SmallImageList.Draw(e.Graphics, r.X + 4, top, e.Item.ImageIndex);
                r = new Rectangle(r.X + iw + 10, r.Y, Math.Max(0, r.Width - iw - 12), r.Height);
            }
            else r = new Rectangle(r.X + 9, r.Y, Math.Max(0, r.Width - 12), r.Height);
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, lv.Font, r, fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }

        private static void StyleTabs(TabControl tc)
        {
            // 系统标签条与浅色边框无法靠配色改暗：把控件裁剪到页面区域，再叠一条自绘标签条
            TabBar bar = new TabBar(tc);
            tc.Tag = bar;
            EventHandler layout = (s, e) => LayoutTabs(tc, bar);
            tc.SizeChanged += layout;
            tc.LocationChanged += layout;
            tc.HandleCreated += layout;
            tc.VisibleChanged += layout;
            tc.SelectedIndexChanged += (s, e) => bar.Invalidate();
            if (tc.Parent != null)
            {
                tc.Parent.Controls.Add(bar);
                bar.BringToFront();
                tc.Parent.HandleCreated += layout;
            }
            LayoutTabs(tc, bar);
        }

        private static void LayoutTabs(TabControl tc, TabBar bar)
        {
            Size size = tc.ClientSize;
            int stripH = tc.DisplayRectangle.Y;
            if (stripH <= 0) stripH = Math.Max(24, tc.Font.Height + 10);   // 句柄未建好时按字体高度估算
            Rectangle page = new Rectangle(2, stripH, Math.Max(0, size.Width - 4), Math.Max(0, size.Height - stripH - 2));
            if (page.Width <= 0 || page.Height <= 0) return;
            Region old = tc.Region;
            tc.Region = new Region(page);
            if (old != null) old.Dispose();
            if (bar.Parent == null && tc.Parent != null) tc.Parent.Controls.Add(bar);
            bar.Bounds = new Rectangle(tc.Left + page.X, tc.Top, page.Width, stripH);
            bar.BringToFront();
            tc.Invalidate(true);
        }

        private static void SetDoubleBuffered(Control c)
        {
            try
            {
                typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(c, true, null);
            }
            catch { }
        }
    }

    // 自绘标签条：替代被裁掉的原生标签条（深色胶囊 + 选中绿色下划线）
    internal class TabBar : Control
    {
        private readonly TabControl _tabs;
        private int _hover = -1;

        public TabBar(TabControl tabs)
        {
            _tabs = tabs;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                   | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Theme.WindowBg;
            Cursor = Cursors.Hand;
        }

        private int Gap { get { return 6; } }

        private Rectangle ItemRect(int index)
        {
            int count = _tabs.TabPages.Count;
            if (count <= 0) return Rectangle.Empty;
            int w = (Width - Gap * (count + 1)) / count;
            return new Rectangle(Gap + index * (w + Gap), 4, w, Math.Max(0, Height - 10));
        }

        private int HitTest(int x)
        {
            for (int i = 0; i < _tabs.TabPages.Count; i++)
            {
                Rectangle r = ItemRect(i);
                if (x >= r.Left - Gap / 2 && x <= r.Right + Gap / 2) return i;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = HitTest(e.X);
            if (i != _hover) { _hover = i; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hover != -1) { _hover = -1; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int i = HitTest(e.X);
            if (i >= 0 && i != _tabs.SelectedIndex)
            {
                _tabs.SelectedIndex = i;
                _hover = i;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush bg = new SolidBrush(Theme.WindowBg)) g.FillRectangle(bg, ClientRectangle);
            for (int i = 0; i < _tabs.TabPages.Count; i++)
            {
                Rectangle r = ItemRect(i);
                if (r.Width <= 0 || r.Height <= 0) continue;
                bool selected = (_tabs.SelectedIndex == i);
                if (selected || _hover == i)
                {
                    using (GraphicsPath p = ToolbarPanel.Round(r, 7))
                    {
                        using (SolidBrush b = new SolidBrush(selected ? Theme.PanelBg : Theme.ButtonHover)) g.FillPath(b, p);
                        if (selected)
                            using (Pen pen = new Pen(Theme.Border)) g.DrawPath(pen, p);
                    }
                }
                if (selected)
                    using (Pen pen = new Pen(Theme.Accent, 2))
                        g.DrawLine(pen, r.Left + 12, r.Bottom - 2, r.Right - 12, r.Bottom - 2);
                TextRenderer.DrawText(g, _tabs.TabPages[i].Text, Font, r, selected ? Theme.Text : Theme.TextDim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
        }
    }
}
