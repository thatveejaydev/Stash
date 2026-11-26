using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Stash
{
    // A short message that floats at the bottom of the queue and hides itself after a few seconds.
    internal sealed class NoticeToast : Control
    {
        private readonly Timer hideTimer = new Timer { Interval = 5000 };

        public NoticeToast()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Theme.GetFont("Segoe UI", 9F);
            ForeColor = Theme.TextPrimary;
            BackColor = Theme.BgWindow;
            Visible = false;
            TabStop = false;
            hideTimer.Tick += (s, e) => { hideTimer.Stop(); Visible = false; };
            Click += (s, e) => { hideTimer.Stop(); Visible = false; };
        }

        public void Show(string text)
        {
            Text = text;
            Reposition();
            Visible = true;
            BringToFront();
            Invalidate();
            hideTimer.Stop();
            hideTimer.Start();
        }

        // Centered near the bottom of the parent, sized to the text.
        public void Reposition()
        {
            if (Parent == null) return;
            int maxWidth = Math.Max(Dpi.Px(120), Parent.ClientSize.Width - Dpi.Px(80));
            Size text = TextRenderer.MeasureText(Text ?? "", Font, new Size(maxWidth - Dpi.Px(32), 0),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            int width = Math.Min(maxWidth, text.Width + Dpi.Px(32));
            int height = Math.Max(Dpi.Px(36), text.Height + Dpi.Px(18));
            SetBounds((Parent.ClientSize.Width - width) / 2, Parent.ClientSize.Height - height - Dpi.Px(16), width, height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.BgWindow);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = Theme.CreateRoundedRectangle(bounds, Dpi.Px(10)))
            using (SolidBrush fill = new SolidBrush(Theme.BgSurfaceHover))
            using (Pen border = new Pen(Theme.BorderHover))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }
            TextRenderer.DrawText(g, Text, Font, Rectangle.Inflate(ClientRectangle, -Dpi.Px(16), 0), ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) hideTimer.Dispose();
            base.Dispose(disposing);
        }
    }
}
