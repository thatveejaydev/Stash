using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Stash
{
    // A setting with a title, a muted line underneath and an on/off switch on the right.
    internal sealed class SwitchRow : Control
    {
        private readonly string title;
        private readonly string subText;
        private bool isOn;
        private bool hovered;

        public event Action<bool> Toggled;

        public SwitchRow(string title, string subText, bool isOn)
        {
            this.title = title;
            this.subText = subText;
            this.isOn = isOn;
            Height = Dpi.Px(46);
            BackColor = Theme.BgSurface;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleName = title;
            AccessibleRole = AccessibleRole.CheckButton;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        }

        public bool IsOn { get { return isOn; } }

        private void Toggle()
        {
            isOn = !isOn;
            Invalidate();
            if (Toggled != null) Toggled(isOn);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) Toggle();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) Toggle();
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            int left = Dpi.Px(12);
            int switchWidth = Dpi.Px(36);
            int switchHeight = Dpi.Px(20);
            int textWidth = Width - left - switchWidth - Dpi.Px(24);

            TextRenderer.DrawText(g, title, Theme.GetFont("Segoe UI Semibold", 9.2F),
                new Rectangle(left, Dpi.Px(5), textWidth, Dpi.Px(20)), Theme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, subText, Theme.GetFont("Segoe UI", 7.6F),
                new Rectangle(left, Dpi.Px(24), textWidth, Dpi.Px(17)), Theme.TextSubtle,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            // A pill with fully round ends; the knob sits inside it with an even inset.
            RectangleF track = new RectangleF(Width - switchWidth - Dpi.Px(12), (Height - switchHeight) / 2f, switchWidth, switchHeight);
            Color trackColor = isOn ? Theme.BrandPurple : (hovered ? Theme.BgSurfaceHover : Theme.BgInput);
            Color borderColor = Focused && ShowFocusCues ? Theme.BorderFocus : (isOn ? Theme.BrandPurple : Theme.BorderSubtle);
            using (GraphicsPath path = CreatePill(track))
            using (SolidBrush fill = new SolidBrush(trackColor))
            using (Pen border = new Pen(borderColor))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }
            float inset = Dpi.Px(3);
            float knob = switchHeight - inset * 2;
            float knobLeft = isOn ? track.Right - knob - inset : track.Left + inset;
            using (SolidBrush knobFill = new SolidBrush(isOn || hovered ? Color.White : Theme.TextMuted))
                g.FillEllipse(knobFill, knobLeft, track.Top + inset, knob, knob);
        }

        private static GraphicsPath CreatePill(RectangleF r)
        {
            GraphicsPath path = new GraphicsPath();
            float d = r.Height;
            path.AddArc(r.X, r.Y, d, d, 90, 180);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 180);
            path.CloseFigure();
            return path;
        }
    }
}
