using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Stash
{
    // The playlist checklist: one owner-drawn row per video, so long playlists stay smooth.
    // Thumbnails load only for rows that have been on screen, a few at a time.
    internal sealed class PlaylistPickerList : Control
    {
        private const int MaxThumbnailLoads = 4;

        private readonly DarkScrollBar scrollBar;
        private readonly List<PlaylistEntry> entries = new List<PlaylistEntry>();
        private readonly List<int> visible = new List<int>();
        private bool[] checkedRows = new bool[0];
        private readonly HashSet<int> queuedRows = new HashSet<int>();
        private int currentRow = -1;
        private int hoveredRow = -1;
        private int focusedRow = -1;
        private int anchorRow = -1;
        private string filter = "";

        private readonly Dictionary<int, Bitmap> thumbnails = new Dictionary<int, Bitmap>();
        private readonly HashSet<int> requested = new HashSet<int>();
        private readonly Queue<int> waiting = new Queue<int>();
        private readonly CancellationTokenSource thumbnailLoads = new CancellationTokenSource();
        private int loading;

        public event EventHandler SelectionChanged;

        public PlaylistPickerList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.BgWindow;
            TabStop = true;
            AccessibleRole = AccessibleRole.List;
            AccessibleName = "Playlist videos";
            scrollBar = new DarkScrollBar { Dock = DockStyle.Right, Visible = false, BackColor = Theme.BgWindow };
            scrollBar.Scroll += (s, e) => Invalidate();
            Controls.Add(scrollBar);
            EmptyText = "";
        }

        private static int RowHeight { get { return Dpi.Px(52); } }

        // Shown centered while there are no rows (loading, errors, no matches).
        public string EmptyText { get; set; }
        public string ThumbnailDecoderPath { get; set; }

        public int TotalCount { get { return entries.Count; } }
        public int VisibleCount { get { return visible.Count; } }
        public bool IsFiltered { get { return filter.Length > 0; } }

        public int CheckedCount
        {
            get
            {
                int count = 0;
                foreach (bool on in checkedRows) if (on) count++;
                return count;
            }
        }

        public double CheckedSeconds
        {
            get
            {
                double total = 0;
                for (int i = 0; i < entries.Count; i++)
                    if (checkedRows[i] && entries[i].DurationSeconds.HasValue) total += entries[i].DurationSeconds.Value;
                return total;
            }
        }

        public List<PlaylistEntry> CheckedEntries
        {
            get
            {
                List<PlaylistEntry> result = new List<PlaylistEntry>();
                for (int i = 0; i < entries.Count; i++) if (checkedRows[i]) result.Add(entries[i]);
                return result;
            }
        }

        // Every available video starts checked, except those already in the queue.
        public void SetEntries(IList<PlaylistEntry> list, string currentId, Func<PlaylistEntry, bool> isQueued)
        {
            entries.Clear();
            entries.AddRange(list);
            checkedRows = new bool[entries.Count];
            queuedRows.Clear();
            currentRow = -1;
            for (int i = 0; i < entries.Count; i++)
            {
                if (isQueued != null && isQueued(entries[i])) queuedRows.Add(i);
                if (currentId != null && entries[i].Id == currentId) currentRow = i;
                checkedRows[i] = !entries[i].Unavailable && !queuedRows.Contains(i);
            }
            anchorRow = focusedRow = -1;
            ApplyFilter();
            if (currentRow >= 0) ScrollIntoView(visible.IndexOf(currentRow));
            RaiseSelectionChanged();
        }

        public void SetFilter(string text)
        {
            string next = (text ?? "").Trim();
            if (next == filter) return;
            filter = next;
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            visible.Clear();
            for (int i = 0; i < entries.Count; i++)
                if (filter.Length == 0 || entries[i].Title.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0) visible.Add(i);
            if (focusedRow >= 0 && !visible.Contains(focusedRow)) focusedRow = -1;
            UpdateScrollBar();
            if (scrollBar.Visible) scrollBar.Value = 0;
            Invalidate();
        }

        // Checks or clears the rows the filter shows; hidden rows keep their state.
        public void SetVisibleChecked(bool on)
        {
            foreach (int index in visible) SetRow(index, on);
            Invalidate();
            RaiseSelectionChanged();
        }

        // Replaces the selection with exactly these rows (from "Range…").
        public void SelectOnly(IList<int> indexes)
        {
            for (int i = 0; i < checkedRows.Length; i++) checkedRows[i] = false;
            foreach (int index in indexes) SetRow(index, true);
            if (indexes.Count > 0) ScrollIntoView(visible.IndexOf(indexes[0]));
            Invalidate();
            RaiseSelectionChanged();
        }

        private void SetRow(int index, bool on)
        {
            if (index < 0 || index >= entries.Count) return;
            checkedRows[index] = on && !entries[index].Unavailable;
        }

        private void RaiseSelectionChanged()
        {
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }

        // ---- Layout ----

        private int ScrollOffset { get { return scrollBar.Visible ? scrollBar.Value : 0; } }
        private int ContentWidth { get { return ClientSize.Width - (scrollBar.Visible ? scrollBar.Width : 0); } }

        private void UpdateScrollBar()
        {
            int content = visible.Count * RowHeight;
            bool needed = content > ClientSize.Height;
            scrollBar.Visible = needed;
            if (!needed) return;
            scrollBar.Maximum = Math.Max(0, content - 1);
            scrollBar.LargeChange = Math.Max(1, ClientSize.Height);
            scrollBar.SmallChange = RowHeight;
            scrollBar.Value = Math.Min(scrollBar.Value, Math.Max(0, content - ClientSize.Height));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateScrollBar();
        }

        private int RowAt(Point point)
        {
            if (point.X >= ContentWidth || point.Y < 0) return -1;
            int position = (point.Y + ScrollOffset) / RowHeight;
            return position >= 0 && position < visible.Count ? position : -1;
        }

        private void ScrollIntoView(int position)
        {
            if (position < 0 || !scrollBar.Visible) return;
            int top = position * RowHeight;
            if (top < scrollBar.Value) scrollBar.Value = top;
            else if (top + RowHeight > scrollBar.Value + ClientSize.Height) scrollBar.Value = top + RowHeight - ClientSize.Height;
            Invalidate();
        }

        // ---- Input ----

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int position = RowAt(e.Location);
            int row = position < 0 ? -1 : visible[position];
            if (row == hoveredRow) return;
            hoveredRow = row;
            Cursor = row >= 0 && !entries[row].Unavailable ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hoveredRow = -1;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button != MouseButtons.Left) return;
            int position = RowAt(e.Location);
            if (position < 0) return;
            int row = visible[position];
            focusedRow = row;
            if ((ModifierKeys & Keys.Shift) != 0 && anchorRow >= 0 && visible.Contains(anchorRow))
            {
                // Shift+click gives the whole range the anchor row's state.
                bool on = checkedRows[anchorRow];
                int from = visible.IndexOf(anchorRow);
                for (int i = Math.Min(from, position); i <= Math.Max(from, position); i++) SetRow(visible[i], on);
            }
            else
            {
                SetRow(row, !checkedRows[row]);
                anchorRow = row;
            }
            Invalidate();
            RaiseSelectionChanged();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!scrollBar.Visible) return;
            scrollBar.Value = Math.Max(0, Math.Min(scrollBar.Maximum - scrollBar.LargeChange + 1, scrollBar.Value - e.Delta * RowHeight / 120));
            Invalidate();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            return key == Keys.Up || key == Keys.Down || key == Keys.Space || key == Keys.Home || key == Keys.End || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (visible.Count == 0) return;
            int position = focusedRow >= 0 ? visible.IndexOf(focusedRow) : -1;
            if (e.Control && e.KeyCode == Keys.A)
            {
                SetVisibleChecked(true);
                e.SuppressKeyPress = true;
                return;
            }
            int next = position;
            if (e.KeyCode == Keys.Down) next = Math.Min(visible.Count - 1, position + 1);
            else if (e.KeyCode == Keys.Up) next = Math.Max(0, position - 1);
            else if (e.KeyCode == Keys.Home) next = 0;
            else if (e.KeyCode == Keys.End) next = visible.Count - 1;
            else if (e.KeyCode == Keys.Space && position >= 0)
            {
                SetRow(focusedRow, !checkedRows[focusedRow]);
                anchorRow = focusedRow;
                e.SuppressKeyPress = true;
                Invalidate();
                RaiseSelectionChanged();
                return;
            }
            else return;
            focusedRow = visible[Math.Max(0, next)];
            ScrollIntoView(Math.Max(0, next));
            Invalidate();
            e.Handled = true;
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            if (focusedRow < 0 && visible.Count > 0) focusedRow = visible[0];
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        // ---- Painting ----

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (visible.Count == 0)
            {
                TextRenderer.DrawText(g, EmptyText, Theme.GetFont("Segoe UI", 9.5F), ClientRectangle, Theme.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                return;
            }
            int first = Math.Max(0, ScrollOffset / RowHeight);
            int last = Math.Min(visible.Count - 1, (ScrollOffset + ClientSize.Height) / RowHeight);
            for (int position = first; position <= last; position++)
            {
                Rectangle row = new Rectangle(0, position * RowHeight - ScrollOffset, ContentWidth, RowHeight);
                DrawRow(g, visible[position], row);
            }
        }

        private void DrawRow(Graphics g, int index, Rectangle row)
        {
            PlaylistEntry entry = entries[index];
            bool off = entry.Unavailable;
            if (index == hoveredRow && !off)
                using (SolidBrush hover = new SolidBrush(Theme.BgSurface)) g.FillRectangle(hover, row);
            using (Pen line = new Pen(Color.FromArgb(32, 35, 44)))
                g.DrawLine(line, row.Left, row.Bottom - 1, row.Right, row.Bottom - 1);
            if (index == focusedRow && Focused && ShowFocusCues)
                using (Pen focus = new Pen(Theme.BorderFocus))
                    g.DrawRectangle(focus, row.X + 1, row.Y + 1, row.Width - 3, row.Height - 3);

            // Checkbox
            int box = Dpi.Px(16);
            Rectangle check = new Rectangle(row.X + Dpi.Px(14), row.Y + (row.Height - box) / 2, box, box);
            using (GraphicsPath path = Theme.CreateRoundedRectangle(check, Dpi.Px(4)))
            {
                if (checkedRows[index])
                {
                    using (SolidBrush fill = new SolidBrush(Theme.BrandPurple)) g.FillPath(fill, path);
                    using (Pen tick = new Pen(Color.White, Dpi.Px(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        g.DrawLines(tick, new[]
                        {
                            new Point(check.X + Dpi.Px(4), check.Y + Dpi.Px(8)),
                            new Point(check.X + Dpi.Px(7), check.Y + Dpi.Px(11)),
                            new Point(check.X + Dpi.Px(12), check.Y + Dpi.Px(5))
                        });
                }
                else
                    using (Pen border = new Pen(off ? Theme.BorderSubtle : Color.FromArgb(96, 102, 120), 1.5f)) g.DrawPath(border, path);
            }

            // Position in the playlist
            Font small = Theme.GetFont("Segoe UI", 8.5F);
            Rectangle number = new Rectangle(check.Right + Dpi.Px(4), row.Y, Dpi.Px(34), row.Height);
            TextRenderer.DrawText(g, (index + 1).ToString(), small, number, Theme.TextMuted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            // Thumbnail
            Rectangle thumb = new Rectangle(number.Right + Dpi.Px(10), row.Y + (row.Height - Dpi.Px(36)) / 2, Dpi.Px(64), Dpi.Px(36));
            Bitmap image;
            using (GraphicsPath path = Theme.CreateRoundedRectangle(thumb, Dpi.Px(5)))
            {
                if (thumbnails.TryGetValue(index, out image))
                {
                    Region clip = g.Clip;
                    g.SetClip(path, CombineMode.Intersect);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(image, CoverRectangle(image.Size, thumb));
                    if (off) using (SolidBrush dim = new SolidBrush(Color.FromArgb(150, Theme.BgWindow))) g.FillRectangle(dim, thumb);
                    g.Clip = clip;
                }
                else
                {
                    using (SolidBrush fill = new SolidBrush(Color.FromArgb(34, 37, 48))) g.FillPath(fill, path);
                    RequestThumbnail(index);
                }
            }

            // Length on the right, title and tags in between.
            string length = PlaylistRange.FormatLength(entry.DurationSeconds);
            int lengthWidth = Dpi.Px(64);
            Rectangle lengthRect = new Rectangle(row.Right - lengthWidth - Dpi.Px(14), row.Y, lengthWidth, row.Height);
            TextRenderer.DrawText(g, off ? "—" : length, small, lengthRect, Theme.TextMuted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            string tag = off ? "unavailable" : queuedRows.Contains(index) ? "in queue" : index == currentRow ? "this video" : null;
            Color tagText = off ? Theme.TextMuted : queuedRows.Contains(index) ? Color.FromArgb(127, 214, 163) : Theme.BrandPurpleLight;
            Color tagFill = off ? Color.FromArgb(42, 42, 50) : queuedRows.Contains(index) ? Color.FromArgb(31, 51, 38) : Color.FromArgb(42, 36, 64);
            Font tagFont = Theme.GetFont("Segoe UI", 7.8F);
            int tagWidth = tag == null ? 0 : TextRenderer.MeasureText(tag, tagFont, Size.Empty, TextFormatFlags.NoPrefix).Width + Dpi.Px(10);

            Font titleFont = Theme.GetFont("Segoe UI Semibold", 9.4F);
            int titleLeft = thumb.Right + Dpi.Px(12);
            int titleMax = Math.Max(Dpi.Px(20), lengthRect.Left - Dpi.Px(10) - titleLeft - (tagWidth > 0 ? tagWidth + Dpi.Px(8) : 0));
            int titleWidth = Math.Min(titleMax, TextRenderer.MeasureText(entry.Title, titleFont, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + Dpi.Px(2));
            Rectangle titleRect = new Rectangle(titleLeft, row.Y, titleWidth, row.Height);
            TextRenderer.DrawText(g, entry.Title, titleFont, titleRect, off ? Theme.TextMuted : Theme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            if (tag != null)
            {
                Rectangle tagRect = new Rectangle(titleRect.Right + Dpi.Px(8), row.Y + (row.Height - Dpi.Px(18)) / 2, tagWidth, Dpi.Px(18));
                using (GraphicsPath path = Theme.CreateRoundedRectangle(tagRect, Dpi.Px(4)))
                using (SolidBrush fill = new SolidBrush(tagFill)) g.FillPath(fill, path);
                TextRenderer.DrawText(g, tag, tagFont, tagRect, tagText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        private static Rectangle CoverRectangle(Size image, Rectangle area)
        {
            double scale = Math.Max(area.Width / (double)image.Width, area.Height / (double)image.Height);
            int width = (int)Math.Ceiling(image.Width * scale), height = (int)Math.Ceiling(image.Height * scale);
            return new Rectangle(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height);
        }

        // ---- Thumbnails ----

        private void RequestThumbnail(int index)
        {
            if (string.IsNullOrEmpty(ThumbnailDecoderPath) || string.IsNullOrEmpty(entries[index].ThumbnailUrl) || !requested.Add(index)) return;
            waiting.Enqueue(index);
            BeginInvokeLoads();
        }

        private void BeginInvokeLoads()
        {
            if (!IsHandleCreated) return;
            BeginInvoke((Action)StartLoads);
        }

        private void StartLoads()
        {
            if (IsDisposed) return;
            while (loading < MaxThumbnailLoads && waiting.Count > 0 && !thumbnailLoads.IsCancellationRequested)
            {
                int index = waiting.Dequeue();
                // Rows scrolled away before their turn are fetched again if they come back.
                if (!IsRowOnScreen(index)) { requested.Remove(index); continue; }
                LoadThumbnail(index);
            }
        }

        private bool IsRowOnScreen(int index)
        {
            int position = visible.IndexOf(index);
            if (position < 0) return false;
            int top = position * RowHeight - ScrollOffset;
            return top + RowHeight > 0 && top < ClientSize.Height;
        }

        private async void LoadThumbnail(int index)
        {
            loading++;
            Bitmap image = null;
            try
            {
                Uri uri;
                if (Uri.TryCreate(entries[index].ThumbnailUrl, UriKind.Absolute, out uri))
                    image = await ThumbnailPreview.LoadAsync(uri, ThumbnailDecoderPath, thumbnailLoads.Token);
            }
            catch (Exception) { image = null; }
            finally { loading--; }
            if (IsDisposed || thumbnailLoads.IsCancellationRequested)
            {
                if (image != null) image.Dispose();
                return;
            }
            if (image != null)
            {
                thumbnails[index] = image;
                Invalidate();
            }
            StartLoads();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                thumbnailLoads.Cancel();
                foreach (Bitmap image in thumbnails.Values) image.Dispose();
                thumbnails.Clear();
                thumbnailLoads.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
