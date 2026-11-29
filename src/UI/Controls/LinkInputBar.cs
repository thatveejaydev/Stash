using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Stash
{
    internal sealed class LinkInputBar : Control
    {
        private readonly LinkTextBox input;
        private readonly ModernButton download;
        private readonly ChoiceButton choices;
        private readonly ChoiceButton folder;
        private readonly IconButton options;
        private readonly Label tools;
        private readonly Label summary;
        private readonly Label status;
        private Rectangle inputBounds;

        public event Action<string> SubmitRequested;
        public event EventHandler LinkChanged;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, string lParam);

        public LinkInputBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.BgTopBar;
            input = new LinkTextBox
            {
                BorderStyle = BorderStyle.None, BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary,
                Font = Theme.GetFont("Segoe UI", 10.5F), AccessibleName = "Link to download", TabIndex = 0
            };
            input.HandleCreated += (s, e) => SendMessage(input.Handle, 0x1501, new IntPtr(1), "Paste a link to download");
            input.GotFocus += (s, e) => Invalidate();
            input.LostFocus += (s, e) => Invalidate();
            input.TextChanged += (s, e) => { if (LinkChanged != null) LinkChanged(this, e); };
            input.KeyDown += (s, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.Handled = e.SuppressKeyPress = true;
                Submit();
            };
            Controls.Add(input);

            download = Theme.CreateButton("Paste & Download", true, 96);
            download.Font = Theme.GetFont("Segoe UI", 9F, FontStyle.Bold);
            download.SurroundColor = Theme.BgInput;
            download.TabIndex = 1;
            download.Click += (s, e) => Submit();
            Controls.Add(download);

            // One chip sums up what will be downloaded and opens every choice in one place.
            choices = new ChoiceButton { AccessibleName = "Download options", TabIndex = 2, MaximumChoiceWidth = 300 };
            folder = new ChoiceButton { AccessibleName = "Save to folder", TabIndex = 3, ShowFolder = true };
            options = new IconButton(IconKind.Gear, "More options") { TabIndex = 6 };
            tools = CreateInfoLabel(Theme.GetFont("Segoe UI Semibold", 8.75F));
            tools.Cursor = Cursors.Hand;
            summary = CreateInfoLabel(Theme.GetFont("Segoe UI", 8.75F));
            summary.ForeColor = Theme.TextMuted;
            status = new Label
            {
                AutoEllipsis = true, UseMnemonic = false, Font = Theme.GetFont("Segoe UI", 9F),
                TextAlign = ContentAlignment.MiddleLeft, TabStop = false
            };
            Controls.AddRange(new Control[] { choices, folder, tools, summary, options, status });
        }

        private static Label CreateInfoLabel(Font font)
        {
            return new Label
            {
                AutoEllipsis = true, UseMnemonic = false, Font = font, TextAlign = ContentAlignment.MiddleRight,
                TabStop = false, BackColor = Theme.BgTopBar, Visible = false
            };
        }

        public Control ChoicesAnchor { get { return choices; } }
        public Control FolderAnchor { get { return folder; } }
        public Control OptionsAnchor { get { return options; } }
        // Engine install status, at the end of the options row; clickable while it asks for action.
        public Control ToolsAnchor { get { return tools; } }
        public IButtonControl DownloadAction { get { return download; } }
        public bool InputFocused { get { return input.Focused; } }
        public string LinkText { get { return input.Text; } }
        public string StatusText { get { return status.Text; } }

        // Chevron direction and focus ring on a chip while its popup is open.
        public void SetChipOpen(Control chip, bool open)
        {
            ChoiceButton button = chip as ChoiceButton;
            if (button == null || button.Expanded == open) return;
            button.Expanded = open;
            button.Invalidate();
        }

        public void ShowSettings(string summaryText, string folderName)
        {
            choices.Text = summaryText;
            folder.Text = folderName;
            PerformLayout();
        }

        public void ShowStatus(string message, Color color)
        {
            bool wasShown = status.Text.Length > 0;
            status.Text = message ?? "";
            status.ForeColor = color;
            // The status line only takes space while it has something to say.
            if (wasShown != (status.Text.Length > 0)) PerformLayout();
        }

        public void ShowToolsStatus(string message, Color color, bool clickable)
        {
            tools.Text = message ?? "";
            tools.ForeColor = color;
            tools.Cursor = clickable ? Cursors.Hand : Cursors.WaitCursor;
            PerformLayout();
        }

        public void ShowQueueSummary(string message)
        {
            if (summary.Text == (message ?? "")) return;
            summary.Text = message ?? "";
            PerformLayout();
        }

        public void FocusInput() { input.Focus(); }
        public void Clear() { input.Clear(); }

        public void Stage(string text, bool insert)
        {
            string singleLine = LinkTextBox.SingleLine(text);
            if (insert) input.SelectedText = singleLine;
            else input.Text = singleLine;
            input.Focus();
        }

        private void Submit()
        {
            // With nothing typed, the button pastes the clipboard's links first.
            if (string.IsNullOrWhiteSpace(input.Text))
            {
                try { if (Clipboard.ContainsText()) input.Text = Clipboard.GetText().Trim(); }
                catch (System.Runtime.InteropServices.ExternalException) { }
            }
            if (SubmitRequested != null) SubmitRequested(input.Text);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (status == null || Width < 1) return;
            int gap = Dpi.Px(6);
            int inputHeight = Dpi.Px(42);
            int inset = Dpi.Px(5);
            int actionWidth = Math.Max(Dpi.Px(96), TextRenderer.MeasureText(download.Text, download.Font, Size.Empty, TextFormatFlags.NoPrefix).Width + Dpi.Px(36));
            // The Download button sits inside the rounded link field.
            inputBounds = new Rectangle(0, 0, Width, inputHeight);
            download.SetBounds(Math.Max(1, Width - actionWidth - inset), inset, actionWidth, inputHeight - inset * 2);
            int left = Dpi.Px(40);
            input.SetBounds(left, (inputHeight - input.PreferredHeight) / 2, Math.Max(1, download.Left - left - gap * 2), input.PreferredHeight);

            int rowHeight = Dpi.Px(30);
            int rowTop = inputHeight + Dpi.Px(10);
            int gearWidth = Dpi.Px(30);
            int optionLeft = Math.Max(1, Width - gearWidth);
            options.SetBounds(optionLeft, rowTop, gearWidth, rowHeight);

            int chipsRight = Math.Max(1, optionLeft - gap);
            int choicesWidth = Math.Min(choices.ChoiceWidth, Math.Max(Dpi.Px(80), chipsRight * 3 / 5));
            choices.SetBounds(0, rowTop, choicesWidth, rowHeight);
            int folderWidth = Math.Min(folder.ChoiceWidth, Math.Max(Dpi.Px(80), chipsRight - choices.Right - gap));
            folder.SetBounds(choices.Right + gap, rowTop, folderWidth, rowHeight);

            // The engine status and the queue summary share what is left; the engine status wins.
            int infoLeft = folder.Right + gap * 2;
            int infoRight = optionLeft - gap;
            int available = Math.Max(0, infoRight - infoLeft);
            int toolsWidth = tools.Text.Length == 0 ? 0 : Math.Min(available, TextRenderer.MeasureText(tools.Text, tools.Font).Width + Dpi.Px(6));
            int summaryRoom = available - toolsWidth - (toolsWidth > 0 ? gap * 2 : 0);
            int summaryWidth = summary.Text.Length == 0 ? 0 : Math.Min(summaryRoom, TextRenderer.MeasureText(summary.Text, summary.Font).Width + Dpi.Px(6));
            summary.Visible = summaryWidth > Dpi.Px(40);
            if (summary.Visible)
            {
                summary.SetBounds(infoRight - summaryWidth, rowTop, summaryWidth, rowHeight);
                infoRight = summary.Left - gap * 2;
            }
            tools.Visible = toolsWidth > Dpi.Px(24);
            if (tools.Visible) tools.SetBounds(infoRight - toolsWidth, rowTop, toolsWidth, rowHeight);

            bool showStatus = status.Text.Length > 0;
            status.Visible = showStatus;
            status.SetBounds(0, rowTop + rowHeight + Dpi.Px(4), Width, showStatus ? Dpi.Px(20) : 0);
            int bottom = showStatus ? status.Bottom : rowTop + rowHeight;
            if (Height != bottom) Height = bottom;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (inputBounds.Contains(e.Location)) input.Focus();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (inputBounds.Width <= 1) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rect = Rectangle.Inflate(inputBounds, -1, -1);
            using (GraphicsPath path = Theme.CreateRoundedRectangle(rect, Dpi.Px(12)))
            using (SolidBrush fill = new SolidBrush(Theme.BgInput))
            using (Pen border = new Pen(input.Focused ? Theme.BorderFocus : Theme.BorderHover))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }
            Icons.Draw(g, IconKind.Link, new Rectangle(Dpi.Px(12), 0, Dpi.Px(18), inputBounds.Height), Theme.TextMuted);
        }

        private sealed class LinkTextBox : TextBox
        {
            internal static string SingleLine(string value)
            {
                return value.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
            }

            protected override void WndProc(ref Message message)
            {
                if (message.Msg != 0x0302) { base.WndProc(ref message); return; }
                try
                {
                    if (Clipboard.ContainsText()) SelectedText = SingleLine(Clipboard.GetText());
                }
                catch (ExternalException) { base.WndProc(ref message); }
            }
        }

        private sealed class ChoiceButton : ModernButton
        {
            internal bool ShowFolder;
            internal bool Expanded;
            internal int MaximumChoiceWidth = 180;

            internal ChoiceButton()
            {
                Font = Theme.GetFont("Segoe UI", 9.5F);
                AccessibleRole = AccessibleRole.ButtonDropDown;
            }

            internal int ChoiceWidth
            {
                get
                {
                    int padding = Dpi.Px(ShowFolder ? 64 : 44);
                    return Math.Min(Dpi.Px(MaximumChoiceWidth), Math.Max(Dpi.Px(68), TextRenderer.MeasureText(Text, Font).Width + padding));
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                // Paint the area outside the rounded shape so its corners blend into the header.
                g.Clear(Parent != null ? Parent.BackColor : Theme.BgTopBar);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle bounds = new Rectangle(0, 0, Width - 1, Height - 1);
                using (GraphicsPath path = Theme.CreateRoundedRectangle(bounds, (Height - 3) / 2))
                // A shade below the header, so the pills sit into it rather than on top of it.
                using (SolidBrush fill = new SolidBrush(ClientRectangle.Contains(PointToClient(MousePosition)) ? Color.FromArgb(33, 36, 44) : Color.FromArgb(22, 24, 30)))
                using (Pen border = new Pen(Focused || Expanded ? Theme.BorderFocus : Theme.BorderSubtle))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(border, path);
                }
                int left = Dpi.Px(ShowFolder ? 33 : 13);
                if (ShowFolder) Icons.Draw(g, IconKind.Folder, new Rectangle(Dpi.Px(10), 0, Dpi.Px(16), Height), Theme.TextSecondary);
                Rectangle text = new Rectangle(left, 0, Math.Max(1, Width - left - Dpi.Px(25)), Height);
                TextRenderer.DrawText(g, Text, Font, text, Theme.TextPrimary,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                Theme.DrawChevron(g, new Point(Width - Dpi.Px(15), Height / 2), Theme.TextSecondary, Expanded);
            }
        }
    }
}
