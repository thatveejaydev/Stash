using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Stash
{
    // A row of equal-width choices where exactly one is selected (Video | Audio | Transcript).
    internal sealed class SegmentedChoice : Control
    {
        private readonly string[] options;
        private int selectedIndex;
        private int hoveredIndex = -1;

        public event Action<int> SelectionChanged;

        public SegmentedChoice(string[] options, int selectedIndex)
        {
            this.options = options;
            this.selectedIndex = selectedIndex;
            Height = Dpi.Px(32);
            Font = Theme.GetFont("Segoe UI", 9.2F);
            BackColor = Theme.BgSurface;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.PageTabList;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        }

        public int SelectedIndex { get { return selectedIndex; } }

        private Rectangle GetSegment(int index)
        {
            int pad = Dpi.Px(3);
            int inner = Width - pad * 2;
            int left = pad + inner * index / options.Length;
            int right = pad + inner * (index + 1) / options.Length;
            return new Rectangle(left, pad, right - left, Height - pad * 2);
        }

        private int HitTest(Point point)
        {
            for (int i = 0; i < options.Length; i++)
                if (GetSegment(i).Contains(point)) return i;
            return -1;
        }

        private void Choose(int index)
        {
            if (index < 0 || index >= options.Length || index == selectedIndex) return;
            selectedIndex = index;
            Invalidate();
            if (SelectionChanged != null) SelectionChanged(index);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hit = HitTest(e.Location);
            if (hit != hoveredIndex) { hoveredIndex = hit; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hoveredIndex = -1;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) Choose(HitTest(e.Location));
        }

        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Left || keyData == Keys.Right || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left) Choose(selectedIndex - 1);
            else if (e.KeyCode == Keys.Right) Choose(selectedIndex + 1);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath track = Theme.CreateRoundedRectangle(bounds, Dpi.Px(8)))
            using (SolidBrush fill = new SolidBrush(Theme.BgInput))
            using (Pen border = new Pen(Focused && ShowFocusCues ? Theme.BorderFocus : Theme.BorderSubtle))
            {
                g.FillPath(fill, track);
                g.DrawPath(border, track);
            }
            for (int i = 0; i < options.Length; i++)
            {
                Rectangle segment = GetSegment(i);
                bool selected = i == selectedIndex;
                if (selected || i == hoveredIndex)
                {
                    using (GraphicsPath path = Theme.CreateRoundedRectangle(segment, Dpi.Px(6)))
                    using (SolidBrush fill = new SolidBrush(selected ? Theme.BrandPurple : Theme.BgSurfaceHover))
                        g.FillPath(fill, path);
                }
                TextRenderer.DrawText(g, options[i], Font, segment, selected ? Color.White : Theme.TextSecondary,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }
}
