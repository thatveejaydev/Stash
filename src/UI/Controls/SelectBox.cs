using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Stash
{
    // A compact dropdown button: the current value and a chevron inside a rounded box.
    // The owner decides what opening it shows.
    internal sealed class SelectBox : Control
    {
        private bool hovered;
        private bool expanded;

        public SelectBox(string value)
        {
            Text = value;
            Height = Dpi.Px(28);
            Font = Theme.GetFont("Segoe UI", 9F);
            BackColor = Theme.BgSurface;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.ComboBox;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        }

        public bool Expanded
        {
            get { return expanded; }
            set { expanded = value; Invalidate(); }
        }

        // When the box's list last closed, so a click that closes the list doesn't also reopen it.
        public int LastClosedTick { get; set; }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; Invalidate(); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            Color border = expanded || Focused && ShowFocusCues ? Theme.BorderFocus : (hovered ? Theme.BorderHover : Theme.BorderSubtle);
            using (GraphicsPath path = Theme.CreateRoundedRectangle(bounds, Dpi.Px(6)))
            using (SolidBrush fill = new SolidBrush(hovered ? Theme.BgSurfaceHover : Theme.BgInput))
            using (Pen pen = new Pen(border))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            int chevron = Dpi.Px(22);
            Rectangle text = new Rectangle(Dpi.Px(10), 0, Width - Dpi.Px(10) - chevron, Height);
            TextRenderer.DrawText(g, Text, Font, text, Theme.TextPrimary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            Theme.DrawChevron(g, new Point(Width - Dpi.Px(14), Height / 2), Theme.TextSecondary, pointsUp: expanded);
        }
    }
}
