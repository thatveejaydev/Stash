using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace Stash
{
    // Custom Owner-Drawn Popup Menu Item (Supports aligned Checkmark + Main Title + Right Pill Tag or Bottom Subtext + Optional Remove Button)
    public class PopupMenuRow : Control
    {
        public bool IsSelected { get; set; }
        public string CheckGlyph { get; set; }
        public string TitleText { get; set; }
        public string RightBadgeText { get; set; }
        public string SubText { get; set; }
        public bool? DropdownExpanded { get; set; }
        public Color TitleOverrideColor { get; set; }
        public bool AllowRemove { get; set; }

        private bool isHovered = false;
        private bool isRemoveHovered = false;

        public event EventHandler RemoveClicked;

        public PopupMenuRow(string title, string rightBadge, string subText, bool selected, string checkGlyph = "✓")
        {
            TitleText = title;
            RightBadgeText = rightBadge;
            SubText = subText;
            IsSelected = selected;
            CheckGlyph = checkGlyph;
            TitleOverrideColor = Color.Empty;
            AllowRemove = false;
            Height = string.IsNullOrEmpty(subText) ? Dpi.Px(34) : Dpi.Px(46);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        private Rectangle GetRemoveButtonRect()
        {
            return new Rectangle(Width - Dpi.Px(32), (Height - Dpi.Px(24)) / 2, Dpi.Px(24), Dpi.Px(24));
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            isHovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (AllowRemove)
            {
                bool hitRemove = GetRemoveButtonRect().Contains(e.Location);
                if (hitRemove != isRemoveHovered)
                {
                    isRemoveHovered = hitRemove;
                    Invalidate();
                }
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            isHovered = false;
            isRemoveHovered = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && AllowRemove && GetRemoveButtonRect().Contains(e.Location))
            {
                if (RemoveClicked != null) RemoveClicked(this, EventArgs.Empty);
                return;
            }
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color bg = isHovered
                ? Color.FromArgb(44, 48, 60)
                : (IsSelected ? Color.FromArgb(36, 39, 50) : Theme.BgSurface);

            g.Clear(Theme.BgSurface);
            if (bg != Theme.BgSurface)
            {
                // A rounded highlight, inset a pixel so stacked highlighted rows stay separate.
                Rectangle highlight = new Rectangle(0, Dpi.Px(1), Width - 1, Height - Dpi.Px(2) - 1);
                using (GraphicsPath path = Theme.CreateRoundedRectangle(highlight, Dpi.Px(6)))
                using (SolidBrush b = new SolidBrush(bg))
                    g.FillPath(b, path);
            }

            Color mainColor = TitleOverrideColor != Color.Empty
                ? TitleOverrideColor
                : (IsSelected ? Theme.BrandPurpleLight : Theme.TextPrimary);

            // Fixed 28px left gutter so all rows align to the exact same pixel column
            if (!string.IsNullOrEmpty(CheckGlyph) && (IsSelected || CheckGlyph == "☐" || CheckGlyph == "☑"))
            {
                Font fCheck = Theme.GetFont("Segoe UI Semibold", 9.5F, FontStyle.Bold);
                {
                    Rectangle rCheck = new Rectangle(Dpi.Px(6), 0, Dpi.Px(22), string.IsNullOrEmpty(SubText) ? Height : Dpi.Px(24));
                    if (!string.IsNullOrEmpty(SubText)) rCheck.Y = Dpi.Px(4);
                    TextRenderer.DrawText(g, CheckGlyph, fCheck, rCheck,
                        IsSelected ? Theme.BrandPurpleLight : Theme.TextMuted,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            }

            int contentLeft = string.IsNullOrEmpty(CheckGlyph) ? Dpi.Px(14) : Dpi.Px(32);
            int rightMargin = AllowRemove ? Dpi.Px(38) : Dpi.Px(10);

            if (string.IsNullOrEmpty(SubText))
            {
                // Single-line mode with optional right-aligned detail badge sized to fit its text.
                int chevronSpace = DropdownExpanded.HasValue ? Dpi.Px(22) : 0;
                int rightEdge = Width - rightMargin - chevronSpace;
                int available = Math.Max(0, rightEdge - contentLeft);
                Font fTitle = Theme.GetFont("Segoe UI", 9.2F, IsSelected ? FontStyle.Bold : FontStyle.Regular);
                Font fSub = Theme.GetFont("Segoe UI", 8.2F, FontStyle.Regular);
                const TextFormatFlags measureFlags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

                int badgeWidth = 0;
                int titleWidth = available;
                if (!string.IsNullOrEmpty(RightBadgeText))
                {
                    int gap = Dpi.Px(10);
                    int titleNeeded = TextRenderer.MeasureText(g, TitleText ?? "", fTitle, Size.Empty, measureFlags).Width;
                    int badgeNeeded = TextRenderer.MeasureText(g, RightBadgeText, fSub, Size.Empty, measureFlags).Width;
                    int minTitle = Math.Min(titleNeeded, available / 2);
                    int maxBadge = Math.Max(0, available - minTitle - gap);
                    badgeWidth = Math.Min(badgeNeeded, maxBadge);
                    titleWidth = Math.Max(0, available - badgeWidth - (badgeWidth > 0 ? gap : 0));
                }

                Rectangle rTitle = new Rectangle(contentLeft, 0, titleWidth, Height);
                TextRenderer.DrawText(g, TitleText, fTitle, rTitle, mainColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

                if (badgeWidth > 0)
                {
                    Rectangle rRight = new Rectangle(rightEdge - badgeWidth, 0, badgeWidth, Height);
                    TextRenderer.DrawText(g, RightBadgeText, fSub, rRight, Theme.TextMuted,
                        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                }
                if (DropdownExpanded.HasValue)
                    Theme.DrawChevron(g, new Point(Width - Dpi.Px(16), Height / 2),
                        Theme.TextSecondary, pointsUp: DropdownExpanded.Value);
            }
            else
            {
                // Two-line mode: Title on top, smaller muted subtext directly underneath
                Rectangle rTitle = new Rectangle(contentLeft, Dpi.Px(4), Width - contentLeft - rightMargin, Dpi.Px(20));
                Font fTitle = Theme.GetFont("Segoe UI", 9.2F, (IsSelected || AllowRemove) ? FontStyle.Bold : FontStyle.Regular);
                {
                    TextRenderer.DrawText(g, TitleText, fTitle, rTitle, mainColor,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }

                Rectangle rSub = new Rectangle(contentLeft, Dpi.Px(23), Width - contentLeft - rightMargin, Dpi.Px(17));
                Font fTiny = Theme.GetFont("Segoe UI", 7.3F, FontStyle.Regular);
                {
                    TextRenderer.DrawText(g, SubText, fTiny, rSub, Theme.TextMuted,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.PathEllipsis | TextFormatFlags.NoPrefix);
                }
            }

            // Draw right-side Remove ('✕') button when hovering a removable folder row
            if (AllowRemove && (isHovered || isRemoveHovered))
            {
                Rectangle remRect = GetRemoveButtonRect();
                if (isRemoveHovered)
                {
                    using (GraphicsPath rp = Theme.CreateRoundedRectangle(remRect, 5))
                    using (SolidBrush rb = new SolidBrush(Color.FromArgb(62, 28, 35)))
                    {
                        g.FillPath(rb, rp);
                    }
                }

                Font fRem = Theme.GetFont("Segoe UI", 8.5F, FontStyle.Bold);
                {
                    Color xCol = isRemoveHovered ? Theme.AccentDanger : Theme.TextSecondary;
                    TextRenderer.DrawText(g, "✕", fRem, remRect, xCol,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            }
        }
    }
}
