using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Stash
{
    // Lists a playlist's videos as a checklist: filter, shift-click ranges or type "5-20, 25",
    // then queue exactly the checked videos.
    public class PlaylistPromptDialog : ThemedForm
    {
        private static readonly TimeSpan LookupTimeout = TimeSpan.FromMinutes(3);

        private readonly string playlistUrl;
        private readonly string ytDlpPath;
        private readonly CookieBrowser browserCookies;
        private readonly Func<string, bool> isQueued;
        private readonly bool hasSingleVideo;
        private readonly string singleVideoUrl;
        private readonly string singleVideoId;

        private PlaylistInfo playlistInfo;
        private CancellationTokenSource lookup;
        private readonly System.Windows.Forms.Timer elapsedTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        private DateTime lookupStarted;

        private Label lblTitle;
        private Label lblPlaylistInfo;
        private Label lblSelection;
        private Label lblMatches;
        private TextBox searchBox;
        private Panel searchHost;
        private PlaylistPickerList list;
        private ModernButton btnSelectAll;
        private ModernButton btnNone;
        private ModernButton btnRange;
        private ModernButton btnRetry;
        private ModernButton btnSingle;
        private ModernButton btnQueue;
        private ModernButton btnCancel;

        public List<string> ResultUrls { get; private set; }
        public List<string> ResultTitles { get; private set; }
        public List<string> ResultIds { get; private set; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, string lParam);

        public PlaylistPromptDialog(string url, string ytDlpExePath) : this(url, ytDlpExePath, CookieBrowser.None) { }

        internal PlaylistPromptDialog(string url, string ytDlpExePath, CookieBrowser browserCookies,
            string ffmpegPath = null, Func<string, bool> isQueued = null)
        {
            playlistUrl = url;
            ytDlpPath = ytDlpExePath;
            this.browserCookies = browserCookies;
            this.isQueued = isQueued;
            ResultUrls = new List<string>();
            ResultTitles = new List<string>();
            ResultIds = new List<string>();
            hasSingleVideo = DownloadUrlValidator.TryExtractSingleVideoUrl(url, out singleVideoUrl, out singleVideoId);

            Text = "Choose videos";
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Dpi.Px(720), Dpi.Px(600));
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = Theme.GetFont("Segoe UI", 9.5F);
            try
            {
                Icon exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (exeIcon != null) Icon = exeIcon;
            }
            catch (Exception ex) { AppLog.Error("Could not load the dialog icon", ex); }

            InitializeComponents(ffmpegPath);
        }

        private void InitializeComponents(string ffmpegPath)
        {
            int margin = Dpi.Px(20);
            Panel iconBox = new Panel { Location = new Point(margin, Dpi.Px(18)), Size = new Size(Dpi.Px(40), Dpi.Px(40)) };
            iconBox.Paint += (s, e) => DrawPlaylistIcon(e.Graphics);
            Controls.Add(iconBox);

            lblTitle = new Label
            {
                Text = "Playlist", Location = new Point(Dpi.Px(70), Dpi.Px(16)), Size = new Size(Dpi.Px(630), Dpi.Px(26)),
                AutoEllipsis = true, UseMnemonic = false, Font = Theme.GetFont("Segoe UI Semibold", 12.5F), ForeColor = Theme.TextPrimary
            };
            lblPlaylistInfo = new Label
            {
                Text = "Reading the playlist…", Location = new Point(Dpi.Px(70), Dpi.Px(41)), Size = new Size(Dpi.Px(630), Dpi.Px(20)),
                AutoEllipsis = true, UseMnemonic = false, Font = Theme.GetFont("Segoe UI", 9F), ForeColor = Theme.TextSecondary
            };
            Controls.Add(lblTitle);
            Controls.Add(lblPlaylistInfo);

            // Toolbar: filter, then selection shortcuts.
            int toolTop = Dpi.Px(74);
            btnRange = Theme.CreateButton("Range…", false, 72);
            btnNone = Theme.CreateButton("None", false, 60);
            btnSelectAll = Theme.CreateButton("Select shown", false, 96);
            int right = ClientSize.Width - margin;
            foreach (ModernButton button in new[] { btnRange, btnNone, btnSelectAll })
            {
                button.Location = new Point(right - button.Width, toolTop);
                right = button.Left - Dpi.Px(8);
                Controls.Add(button);
            }
            btnSelectAll.Text = "Select all";
            btnSelectAll.Click += (s, e) => list.SetVisibleChecked(true);
            btnNone.Click += (s, e) => list.SetVisibleChecked(false);
            btnRange.Click += (s, e) => ShowRangePopup();

            searchHost = new Panel { Location = new Point(margin, toolTop), Size = new Size(right - margin, Dpi.Px(34)), BackColor = Theme.BgWindow };
            searchBox = new TextBox
            {
                BorderStyle = BorderStyle.None, BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary,
                Font = Theme.GetFont("Segoe UI", 9.75F), AccessibleName = "Filter videos by title"
            };
            searchBox.HandleCreated += (s, e) => SendMessage(searchBox.Handle, 0x1501, new IntPtr(1), "Filter by title");
            searchBox.GotFocus += (s, e) => searchHost.Invalidate();
            searchBox.LostFocus += (s, e) => searchHost.Invalidate();
            searchBox.TextChanged += (s, e) => OnFilterChanged();
            searchBox.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Enter)
                {
                    list.Focus();
                    e.Handled = e.SuppressKeyPress = true;
                }
            };
            lblMatches = new Label
            {
                AutoSize = false, TextAlign = ContentAlignment.MiddleRight, UseMnemonic = false, BackColor = Theme.BgInput,
                Font = Theme.GetFont("Segoe UI", 8.5F), ForeColor = Theme.AccentText, Visible = false, Cursor = Cursors.Hand
            };
            lblMatches.Click += (s, e) => searchBox.Clear();
            searchHost.Controls.Add(searchBox);
            searchHost.Controls.Add(lblMatches);
            searchHost.Paint += PaintSearchHost;
            searchHost.Resize += (s, e) => LayoutSearchBox();
            searchHost.MouseDown += (s, e) => searchBox.Focus();
            LayoutSearchBox();
            Controls.Add(searchHost);

            btnRetry = Theme.CreateButton("Retry", false, 80);
            btnRetry.Visible = false;
            btnRetry.Click += (s, e) => LoadPlaylistInfoAsync();
            btnSingle = Theme.CreateButton("Only this video", false, 120);
            btnSingle.Visible = hasSingleVideo;
            btnSingle.Click += (s, e) => QueueSingleVideo();
            btnCancel = Theme.CreateButton("Cancel", false, 80);
            btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            btnQueue = Theme.CreateButton("Queue 1000 videos", true, 150);
            btnQueue.Text = "Queue videos";
            btnQueue.Enabled = false;
            btnQueue.Click += (s, e) => QueueChecked();
            Panel footer = Theme.CreateDialogFooter(btnRetry, btnSingle, btnCancel, btnQueue);
            Controls.Add(footer);

            int listTop = toolTop + Dpi.Px(34) + Dpi.Px(12);
            Panel listBorder = new Panel
            {
                Location = new Point(0, listTop), Size = new Size(ClientSize.Width, ClientSize.Height - listTop - footer.Height),
                BackColor = Theme.BgWindow, Padding = new Padding(0, 1, 0, 0)
            };
            listBorder.Paint += (s, e) =>
            {
                using (Pen line = new Pen(Theme.BorderSubtle)) e.Graphics.DrawLine(line, 0, 0, listBorder.Width, 0);
            };
            list = new PlaylistPickerList { Dock = DockStyle.Fill, ThumbnailDecoderPath = ffmpegPath, EmptyText = "Reading the playlist…" };
            list.SelectionChanged += (s, e) => UpdateSelectionSummary();
            listBorder.Controls.Add(list);
            Controls.Add(listBorder);

            // The selection summary sits on the left of the footer, opposite the buttons.
            lblSelection = new Label
            {
                AutoSize = true, UseMnemonic = false, BackColor = Theme.BgTopBar, ForeColor = Theme.TextSecondary,
                Font = Theme.GetFont("Segoe UI", 9F)
            };
            Controls.Add(lblSelection);
            lblSelection.Location = new Point(margin, ClientSize.Height - footer.Height + Dpi.Px(22));
            lblSelection.BringToFront();

            elapsedTimer.Tick += (s, e) =>
            {
                int seconds = (int)(DateTime.UtcNow - lookupStarted).TotalSeconds;
                list.EmptyText = string.Format("Reading the playlist… {0}s", seconds);
                list.Invalidate();
            };
            FormClosed += (s, e) => { if (lookup != null) lookup.Cancel(); elapsedTimer.Stop(); };

            // No accept button: Enter in the filter box must not queue the whole playlist.
            CancelButton = btnCancel;
            Shown += (s, e) => { searchBox.Focus(); LoadPlaylistInfoAsync(); };
            UpdateSelectionSummary();
        }

        private void DrawPlaylistIcon(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = Theme.CreateRoundedRectangle(new Rectangle(0, 0, Dpi.Px(39), Dpi.Px(39)), Dpi.Px(11)))
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(48, 38, 70)))
            using (Pen pen = new Pen(Theme.BrandPurpleLight, 2f))
            using (SolidBrush triangle = new SolidBrush(Theme.BrandPurpleLight))
            {
                g.FillPath(fill, path);
                g.DrawLine(pen, Dpi.Px(11), Dpi.Px(13), Dpi.Px(22), Dpi.Px(13));
                g.DrawLine(pen, Dpi.Px(11), Dpi.Px(19), Dpi.Px(22), Dpi.Px(19));
                g.DrawLine(pen, Dpi.Px(11), Dpi.Px(25), Dpi.Px(18), Dpi.Px(25));
                g.FillPolygon(triangle, new[] { new Point(Dpi.Px(22), Dpi.Px(22)), new Point(Dpi.Px(29), Dpi.Px(26)), new Point(Dpi.Px(22), Dpi.Px(30)) });
            }
        }

        private void LayoutSearchBox()
        {
            int matchesWidth = lblMatches.Visible ? Dpi.Px(96) : 0;
            int left = Dpi.Px(34);
            searchBox.SetBounds(left, (searchHost.Height - searchBox.PreferredHeight) / 2,
                Math.Max(1, searchHost.Width - left - Dpi.Px(10) - matchesWidth), searchBox.PreferredHeight);
            lblMatches.SetBounds(searchHost.Width - matchesWidth - Dpi.Px(10), Dpi.Px(5), matchesWidth, searchHost.Height - Dpi.Px(10));
        }

        private void PaintSearchHost(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle bounds = new Rectangle(0, 0, searchHost.Width - 1, searchHost.Height - 1);
            using (GraphicsPath path = Theme.CreateRoundedRectangle(bounds, Dpi.Px(8)))
            using (SolidBrush fill = new SolidBrush(Theme.BgInput))
            using (Pen border = new Pen(searchBox.Focused ? Theme.BorderFocus : Theme.BorderHover))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }
            // Magnifier
            using (Pen pen = new Pen(Theme.TextMuted, 1.6f))
            {
                int cx = Dpi.Px(16), cy = searchHost.Height / 2 - Dpi.Px(1), r = Dpi.Px(5);
                g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
                g.DrawLine(pen, cx + Dpi.Px(4), cy + Dpi.Px(4), cx + Dpi.Px(8), cy + Dpi.Px(8));
            }
        }

        private void OnFilterChanged()
        {
            list.SetFilter(searchBox.Text);
            bool filtered = list.IsFiltered;
            btnSelectAll.Text = filtered ? "Select shown" : "Select all";
            btnNone.Text = filtered ? "Clear shown" : "None";
            btnNone.Width = Math.Max(Dpi.Px(60), TextRenderer.MeasureText(btnNone.Text, btnNone.Font).Width + Dpi.Px(32));
            btnNone.Left = btnRange.Left - Dpi.Px(8) - btnNone.Width;
            btnSelectAll.Left = btnNone.Left - Dpi.Px(8) - btnSelectAll.Width;
            searchHost.Width = btnSelectAll.Left - Dpi.Px(8) - searchHost.Left;
            lblMatches.Visible = filtered;
            lblMatches.Text = list.VisibleCount == 1 ? "1 match  ✕" : list.VisibleCount + " matches  ✕";
            if (filtered && list.VisibleCount == 0)
                list.EmptyText = "No videos match “" + searchBox.Text.Trim() + "”.";
            LayoutSearchBox();
            list.Invalidate();
        }

        private void UpdateSelectionSummary()
        {
            int total = list.TotalCount;
            int count = list.CheckedCount;
            if (total == 0)
            {
                lblSelection.Text = "";
                btnQueue.Text = "Queue videos";
                btnQueue.Enabled = false;
            }
            else
            {
                string length = PlaylistRange.FormatTotal(list.CheckedSeconds);
                lblSelection.Text = count + " of " + total + " selected" + (length.Length > 0 && count > 0 ? "  ·  " + length : "");
                btnQueue.Text = count == 1 ? "Queue 1 video" : "Queue " + count + " videos";
                btnQueue.Enabled = count > 0;
            }
            btnSelectAll.Enabled = btnNone.Enabled = btnRange.Enabled = total > 0;
        }

        private async void LoadPlaylistInfoAsync()
        {
            if (lookup != null) return;
            lookup = new CancellationTokenSource();
            btnRetry.Visible = false;
            lblPlaylistInfo.Text = "Reading the playlist…";
            list.EmptyText = "Reading the playlist…";
            list.Invalidate();
            lookupStarted = DateTime.UtcNow;
            elapsedTimer.Start();
            try
            {
                playlistInfo = await ExternalToolService.FetchPlaylistInfoAsync(ytDlpPath, playlistUrl, browserCookies, LookupTimeout, lookup.Token);
            }
            finally
            {
                elapsedTimer.Stop();
                lookup.Dispose();
                lookup = null;
            }
            if (IsDisposed) return;

            bool ready = playlistInfo != null && !playlistInfo.CookieAccessFailed && playlistInfo.Entries.Count > 0;
            if (ready)
            {
                lblTitle.Text = string.IsNullOrEmpty(playlistInfo.Title) ? "Playlist" : playlistInfo.Title;
                list.SetEntries(playlistInfo.Entries, hasSingleVideo ? singleVideoId : null,
                    entry => isQueued != null && isQueued(entry.Url));
                lblPlaylistInfo.Text = DescribePlaylist();
                OnFilterChanged();
            }
            else
            {
                bool cookies = playlistInfo != null && playlistInfo.CookieAccessFailed;
                bool timedOut = playlistInfo != null && playlistInfo.TimedOut;
                lblPlaylistInfo.Text = cookies ? "Browser cookies unavailable" : timedOut ? "Timed out" : "Playlist unavailable";
                list.EmptyText = cookies ? "Couldn't read browser cookies. Choose another browser in Stash's settings." :
                    timedOut ? "The playlist took too long to list. Retry" + (hasSingleVideo ? ", or queue only this video." : ".") :
                    "Couldn't read the video list. Retry" + (hasSingleVideo ? ", or queue only this video." : ".");
                list.Invalidate();
                btnRetry.Visible = true;
            }
            UpdateSelectionSummary();
        }

        private string DescribePlaylist()
        {
            int unavailable = playlistInfo.UnavailableCount;
            double seconds = 0;
            foreach (PlaylistEntry entry in playlistInfo.Entries)
            {
                if (entry.Unavailable) unavailable++;
                else if (entry.DurationSeconds.HasValue) seconds += entry.DurationSeconds.Value;
            }
            int available = 0;
            foreach (PlaylistEntry entry in playlistInfo.Entries) if (!entry.Unavailable) available++;
            List<string> parts = new List<string>();
            parts.Add(available == 1 ? "1 video" : available + " videos");
            string length = PlaylistRange.FormatTotal(seconds);
            if (length.Length > 0) parts.Add(length);
            if (unavailable > 0) parts.Add(unavailable + " unavailable");
            return string.Join("  ·  ", parts);
        }

        private void ShowRangePopup()
        {
            int width = Dpi.Px(260);
            Panel panel = Theme.CreatePopupPanel(width, Dpi.Px(112));
            Label prompt = new Label
            {
                Text = "Videos to select (1–" + list.TotalCount + ")", AutoSize = false, UseMnemonic = false,
                Location = new Point(Dpi.Px(12), Dpi.Px(10)), Size = new Size(width - Dpi.Px(24), Dpi.Px(20)),
                ForeColor = Theme.TextSecondary, BackColor = Theme.BgSurface, Font = Theme.GetFont("Segoe UI", 9F)
            };
            Panel inputHost = new Panel
            {
                Location = new Point(Dpi.Px(12), Dpi.Px(34)), Size = new Size(width - Dpi.Px(24), Dpi.Px(32)), BackColor = Theme.BgInput
            };
            TextBox input = new TextBox
            {
                BorderStyle = BorderStyle.None, BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary,
                Font = Theme.GetFont("Segoe UI", 10F), AccessibleName = "Videos to select"
            };
            input.HandleCreated += (s, e) => SendMessage(input.Handle, 0x1501, new IntPtr(1), "e.g. 1-10, 15");
            input.SetBounds(Dpi.Px(8), (inputHost.Height - input.PreferredHeight) / 2, inputHost.Width - Dpi.Px(16), input.PreferredHeight);
            inputHost.Controls.Add(input);
            inputHost.Paint += (s, e) =>
            {
                using (Pen border = new Pen(Theme.BorderFocus)) e.Graphics.DrawRectangle(border, 0, 0, inputHost.Width - 1, inputHost.Height - 1);
            };
            Label hint = new Label
            {
                Text = "Press Enter to select only these.", AutoSize = false, UseMnemonic = false,
                Location = new Point(Dpi.Px(12), Dpi.Px(74)), Size = new Size(width - Dpi.Px(24), Dpi.Px(30)),
                ForeColor = Theme.TextMuted, BackColor = Theme.BgSurface, Font = Theme.GetFont("Segoe UI", 8.5F)
            };
            panel.Controls.AddRange(new Control[] { prompt, inputHost, hint });

            BufferedDropDown popup = BufferedDropDown.Create(panel, true);
            input.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) { popup.Close(); e.SuppressKeyPress = true; return; }
                if (e.KeyCode != Keys.Enter) return;
                e.Handled = e.SuppressKeyPress = true;
                List<int> indexes = PlaylistRange.Parse(input.Text, list.TotalCount);
                if (indexes == null)
                {
                    hint.Text = "Use numbers from 1 to " + list.TotalCount + ", like 1-10, 15.";
                    hint.ForeColor = Theme.AccentWarning;
                    return;
                }
                popup.Close();
                searchBox.Clear();
                list.SelectOnly(indexes);
            };
            popup.Closed += (s, e) => { if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)popup.Dispose); };
            popup.Opened += (s, e) => input.Focus();
            popup.Show(btnRange, new Point(btnRange.Width - width, btnRange.Height + Dpi.Px(6)));
        }

        private void QueueChecked()
        {
            if (!btnQueue.Enabled) return;
            ResultUrls = new List<string>();
            ResultTitles = new List<string>();
            ResultIds = new List<string>();
            foreach (PlaylistEntry entry in list.CheckedEntries)
            {
                ResultUrls.Add(entry.Url);
                ResultTitles.Add(entry.Title);
                ResultIds.Add(entry.Id);
            }
            DialogResult = DialogResult.OK;
            Close();
        }

        private void QueueSingleVideo()
        {
            if (!hasSingleVideo || string.IsNullOrEmpty(singleVideoUrl)) return;
            PlaylistEntry entry = playlistInfo == null ? null : playlistInfo.Entries.Find(video => video.Id == singleVideoId);
            ResultUrls = new List<string> { singleVideoUrl };
            ResultTitles = new List<string> { entry == null ? null : entry.Title };
            ResultIds = new List<string> { singleVideoId };
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) elapsedTimer.Dispose();
            base.Dispose(disposing);
        }
    }
}
