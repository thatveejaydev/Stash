using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Stash
{
    public partial class MainForm
    {
        private static readonly string[] FormatShortNames = { "MP4", "MKV", "MP3", "M4A", "FLAC", "WAV" };
        private static readonly string[] QualityNames = { "Best quality", "4K", "1440p", "1080p", "720p", "480p", "360p" };
        private static readonly string[] TranscriptFormatNames = { "SRT", "VTT", "TXT (Timed)", "TXT (Plain)" };
        private static readonly string[] BatchLanguages = { "en", "zh", "fr", "de", "hi", "ja", "ko", "pt", "es" };

        private CancellationTokenSource captionCheck;
        private Task<TranscriptCaptions.Source> captionTask;
        private TranscriptCaptions.Source captionSource;
        private bool submittingLink;

        private bool IsTranscriptMode { get { return settings.SelectedKind == DownloadKind.Transcript; } }
        private bool DownloadToolsReady { get { return File.Exists(ytDlpPath) && File.Exists(ffmpegPath); } }

        private void UpdateHeaderSettings()
        {
            string summary = GetDownloadSummary();
            linkBar.ShowSettings(summary, GetFolderShortDisplayName(settings.CurrentOutputFolder));
            appToolTip.SetToolTip(linkBar.ChoicesAnchor, summary);
            appToolTip.SetToolTip(linkBar.FolderAnchor, settings.CurrentOutputFolder);
        }

        // What the next download will be, for example "Video · MP4 · 1080p".
        private string GetDownloadSummary()
        {
            switch (settings.SelectedKind)
            {
                case DownloadKind.Transcript:
                    return "Transcript  ·  " + CaptionLanguageName(settings.TranscriptLanguage) + "  ·  " + TranscriptFormatNames[(int)settings.TranscriptFormat];
                case DownloadKind.Audio:
                    return "Audio  ·  " + FormatShortNames[settings.FormatIndex];
                default:
                    return "Video  ·  " + FormatShortNames[settings.FormatIndex] + "  ·  " + QualityNames[settings.QualityIndex];
            }
        }

        private static string CaptionLanguageName(string code)
        {
            if (string.IsNullOrEmpty(code)) return "Original";
            code = TranscriptCaptions.WithoutOriginalSuffix(code);
            try { return CultureInfo.GetCultureInfo(code).EnglishName; }
            catch (CultureNotFoundException) { return code; }
        }

        // Type, format and quality in one popup under the options chip. Switching the type or
        // format rebuilds the popup in place, since each type has its own choices.
        private void ShowOptionsPopup()
        {
            Control anchor = linkBar.ChoicesAnchor;
            Panel container = Theme.CreatePopupPanel(Dpi.Px(320), Dpi.Px(100));
            BufferedDropDown popup = BufferedDropDown.Create(container, true);
            Action rebuild = null;
            rebuild = () =>
            {
                if (container.IsDisposed) return;
                container.SuspendLayout();
                List<Control> old = new List<Control>();
                foreach (Control control in container.Controls) old.Add(control);
                container.Controls.Clear();
                foreach (Control control in old) control.Dispose();
                int bottom = FillOptionsPanel(container, popup, rebuild);
                container.Height = bottom + Dpi.Px(10);
                container.ResumeLayout();
                popup.FitContent(container.Size);
                container.Invalidate(true);
            };
            rebuild();
            popup.Closed += (s, e) =>
            {
                linkBar.SetChipOpen(anchor, false);
                if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)popup.Dispose);
            };
            linkBar.SetChipOpen(anchor, true);
            popup.Show(anchor, new Point(0, anchor.Height + Dpi.Px(6)));
        }

        private int FillOptionsPanel(Panel container, BufferedDropDown popup, Action rebuild)
        {
            int pad = Dpi.Px(12);
            int width = container.Width - pad * 2;
            int y = Dpi.Px(6);
            Func<string, int> heading = text =>
            {
                Label label = new Label
                {
                    Text = text.ToUpperInvariant(), AutoSize = false, UseMnemonic = false,
                    Font = Theme.GetFont("Segoe UI Semibold", 7.6F), ForeColor = Theme.TextMuted, BackColor = Theme.BgSurface,
                    TextAlign = ContentAlignment.BottomLeft, Location = new Point(pad, y), Size = new Size(width, Dpi.Px(22))
                };
                container.Controls.Add(label);
                return label.Bottom + Dpi.Px(5);
            };
            Action saved = () =>
            {
                settings.Save();
                UpdateHeaderSettings();
                RefreshCaptionPreview();
            };

            DownloadKind kind = settings.SelectedKind;
            y = heading("Download");
            SegmentedChoice kinds = new SegmentedChoice(new[] { "Video", "Audio", "Transcript" }, (int)kind)
            {
                Location = new Point(pad, y), Width = width, AccessibleName = "Download type"
            };
            kinds.SelectionChanged += index =>
            {
                settings.SelectedKind = (DownloadKind)index;
                saved();
                BeginInvoke(rebuild);
            };
            container.Controls.Add(kinds);
            y = kinds.Bottom + Dpi.Px(8);

            if (kind == DownloadKind.Transcript)
            {
                y = heading("Language");
                PopupMenuRow language = new PopupMenuRow(CaptionLanguageName(settings.TranscriptLanguage), "Change   ▸", null, false)
                {
                    Location = new Point(Dpi.Px(8), y), Width = container.Width - Dpi.Px(16), Height = Dpi.Px(32)
                };
                language.MouseDown += (s, e) =>
                {
                    if (e.Button != MouseButtons.Left) return;
                    popup.Close();
                    BeginInvoke((Action)ShowCaptionLanguages);
                };
                container.Controls.Add(language);
                y = language.Bottom + Dpi.Px(8);
                y = heading("Format");
                return AddOptionRows(container, popup, y, TranscriptFormatNames, null, (int)settings.TranscriptFormat, index =>
                {
                    settings.TranscriptFormat = (TranscriptFormat)index;
                    saved();
                });
            }

            bool video = kind == DownloadKind.Video;
            int first = video ? (int)DownloadMode.BestVideoAndAudioMp4 : (int)DownloadMode.BestAudioOnlyMp3;
            int last = video ? (int)DownloadMode.BestVideoAndAudioMkv : (int)DownloadMode.BestAudioOnlyWav;
            string[] formats = new string[last - first + 1];
            for (int i = first; i <= last; i++) formats[i - first] = FormatShortNames[i];
            y = heading("Format");
            SegmentedChoice format = new SegmentedChoice(formats, Math.Max(0, Math.Min(formats.Length - 1, settings.FormatIndex - first)))
            {
                Location = new Point(pad, y), Width = width, AccessibleName = "Format"
            };
            format.SelectionChanged += index =>
            {
                settings.FormatIndex = first + index;
                saved();
                // MP4 and MKV differ in which qualities are converted to H.264.
                if (video) BeginInvoke(rebuild);
            };
            container.Controls.Add(format);
            y = format.Bottom + Dpi.Px(8);
            if (!video) return y;

            // YouTube has no H.264 above 1080p, so compatible MP4 at these qualities is converted after downloading.
            bool converts = settings.CompatibleVideo && settings.VideoFormat == DownloadMode.BestVideoAndAudioMp4;
            string[] badges = new string[QualityNames.Length];
            if (converts)
            {
                badges[0] = "May convert";
                badges[1] = badges[2] = "Converts to H.264";
            }
            y = heading("Quality");
            return AddOptionRows(container, popup, y, QualityNames, badges, settings.QualityIndex, index =>
            {
                settings.QualityIndex = index;
                saved();
            });
        }

        // A list of choices; picking one saves it and closes the popup.
        private int AddOptionRows(Panel container, BufferedDropDown popup, int top, string[] names, string[] badges, int selected, Action<int> choose)
        {
            int pad = Dpi.Px(8);
            int rowHeight = Dpi.Px(32);
            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                PopupMenuRow row = new PopupMenuRow(names[i], badges == null ? null : badges[i], null, i == selected)
                {
                    Location = new Point(pad, top + i * rowHeight), Width = container.Width - pad * 2, Height = rowHeight
                };
                row.MouseDown += (s, e) =>
                {
                    if (e.Button != MouseButtons.Left) return;
                    popup.Close();
                    choose(index);
                };
                container.Controls.Add(row);
            }
            return top + names.Length * rowHeight;
        }

        private void ShowCaptionLanguages()
        {
            using (HeaderChoices choices = new HeaderChoices(linkBar.ChoicesAnchor))
            {
                bool hasOriginal = captionSource == null || TranscriptCaptions.Select(captionSource, null) != null;
                choices.Add(hasOriginal ? "Original" : "Original (unavailable)", settings.TranscriptLanguage == null,
                    () => SetCaptionLanguage(null), hasOriginal);
                if (captionSource != null)
                {
                    foreach (TranscriptCaptions.Track track in TranscriptCaptions.ListTracks(captionSource))
                    {
                        string code = track.Language;
                        string caption = CaptionLanguageName(code) + (track.Automatic ? "  ·  Auto" : "  ·  Creator");
                        choices.Add(caption, string.Equals(code, settings.TranscriptLanguage, StringComparison.OrdinalIgnoreCase),
                            () => SetCaptionLanguage(code));
                    }
                }
                else
                {
                    // A batch can contain unrelated videos, so it uses a language preference per job.
                    foreach (string code in BatchLanguages)
                    {
                        string selectedCode = code;
                        choices.Add(CaptionLanguageName(code), string.Equals(code, settings.TranscriptLanguage, StringComparison.OrdinalIgnoreCase),
                            () => SetCaptionLanguage(selectedCode));
                    }
                }
                choices.ShowAndSave(this);
            }
        }

        private void SetCaptionLanguage(string code)
        {
            settings.TranscriptLanguage = code;
            if (captionSource != null) ShowCaptionAvailability();
        }

        private void ShowFolderPopup(Control anchor)
        {
            ToolStripDropDown popup = null;
            Panel content = BuildSaveToSubmenuPanel(() => popup, anchor);
            popup = BufferedDropDown.Create(content, true);
            popup.Closed += (s, e) =>
            {
                linkBar.SetChipOpen(anchor, false);
                if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)popup.Dispose);
            };
            linkBar.SetChipOpen(anchor, true);
            popup.Show(anchor, new Point(0, anchor.Height + Dpi.Px(6)));
        }

        // The header's format, quality and caption-language menus. They use the same owner-drawn
        // rows and buffered popup as the Downloads folder menu; long lists scroll.
        private sealed class HeaderChoices : IDisposable
        {
            private const int MaxVisibleRows = 10;

            private sealed class Choice
            {
                public string Text;
                public bool Selected;
                public bool Enabled;
                public Action Select;
            }

            private readonly Control anchor;
            private readonly List<Choice> choices = new List<Choice>();

            public HeaderChoices(Control anchor)
            {
                this.anchor = anchor;
            }

            public void Add(string text, bool selected, Action select, bool enabled = true)
            {
                choices.Add(new Choice { Text = text, Selected = selected, Enabled = enabled, Select = select });
            }

            public void ShowAndSave(MainForm form)
            {
                if (choices.Count == 0) return;
                int rowHeight = Dpi.Px(34);
                int pad = Dpi.Px(4);
                int visibleRows = Math.Min(choices.Count, MaxVisibleRows);
                bool scrolls = choices.Count > visibleRows;
                int scrollWidth = scrolls ? Dpi.Px(10) : 0;

                Font measureFont = Theme.GetFont("Segoe UI", 9.2F, FontStyle.Bold);
                int textWidth = 0;
                foreach (Choice choice in choices)
                    textWidth = Math.Max(textWidth, TextRenderer.MeasureText(choice.Text, measureFont).Width);
                int width = Math.Max(anchor.Width, Math.Max(Dpi.Px(160), textWidth + Dpi.Px(48) + pad * 2 + scrollWidth));

                Panel container = Theme.CreatePopupPanel(width, visibleRows * rowHeight + pad * 2);
                Panel viewport = new Panel
                {
                    BackColor = Theme.BgSurface,
                    Location = new Point(pad, pad),
                    Size = new Size(width - pad * 2 - scrollWidth, visibleRows * rowHeight)
                };
                Panel content = new Panel
                {
                    BackColor = Theme.BgSurface,
                    Location = Point.Empty,
                    Size = new Size(viewport.Width, choices.Count * rowHeight)
                };
                viewport.Controls.Add(content);
                container.Controls.Add(viewport);

                DarkScrollBar bar = null;
                if (scrolls)
                {
                    bar = new DarkScrollBar
                    {
                        BackColor = Theme.BgSurface,
                        Location = new Point(viewport.Right, pad),
                        Size = new Size(scrollWidth, viewport.Height),
                        Maximum = content.Height - 1,
                        LargeChange = viewport.Height,
                        SmallChange = rowHeight
                    };
                    bar.Scroll += (s, e) => content.Top = -bar.Value;
                    container.Controls.Add(bar);
                }

                ToolStripDropDown popup = BufferedDropDown.Create(container, true);
                int selectedIndex = -1;
                for (int i = 0; i < choices.Count; i++)
                {
                    Choice choice = choices[i];
                    if (choice.Selected && selectedIndex < 0) selectedIndex = i;
                    PopupMenuRow row = new PopupMenuRow(choice.Text, null, null, choice.Selected)
                    {
                        Location = new Point(0, i * rowHeight),
                        Width = content.Width,
                        TitleOverrideColor = choice.Enabled ? Color.Empty : Theme.TextMuted,
                        Cursor = choice.Enabled ? Cursors.Hand : Cursors.Default
                    };
                    row.MouseDown += (s, e) =>
                    {
                        if (e.Button != MouseButtons.Left || !choice.Enabled) return;
                        popup.Close();
                        choice.Select();
                        form.settings.Save();
                        form.UpdateHeaderSettings();
                    };
                    content.Controls.Add(row);
                }

                // Wheel messages go to the focused window, not the popup, so route them here while it is open.
                WheelRouter wheel = null;
                if (bar != null)
                {
                    if (selectedIndex >= 0) bar.Value = (selectedIndex - visibleRows / 2) * rowHeight;
                    wheel = new WheelRouter(container, bar);
                    Application.AddMessageFilter(wheel);
                }

                popup.Closed += (s, e) =>
                {
                    if (wheel != null) Application.RemoveMessageFilter(wheel);
                    if (!form.IsDisposed && form.IsHandleCreated) form.BeginInvoke((Action)popup.Dispose);
                };
                popup.Show(anchor, new Point(0, anchor.Height + Dpi.Px(5)));
            }

            public void Dispose() { }
        }

        private sealed class WheelRouter : IMessageFilter
        {
            private const int WmMouseWheel = 0x020A;
            private readonly Control area;
            private readonly DarkScrollBar bar;

            public WheelRouter(Control area, DarkScrollBar bar)
            {
                this.area = area;
                this.bar = bar;
            }

            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg != WmMouseWheel || area.IsDisposed || !area.IsHandleCreated) return false;
                if (!area.RectangleToScreen(area.ClientRectangle).Contains(Control.MousePosition)) return false;
                int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                bar.Value -= delta * bar.SmallChange * 3 / 120;
                return true;
            }
        }

        private void CancelCaptionCheck()
        {
            CancellationTokenSource previous = captionCheck;
            captionCheck = null;
            captionTask = null;
            captionSource = null;
            if (previous != null) previous.Cancel();
        }

        private void RefreshCaptionPreview()
        {
            CancelCaptionCheck();
            if (IsDisposed || Disposing) return;
            linkBar.ShowStatus("", Theme.TextMuted);
            List<string> urls = DownloadUrlValidator.ExtractUrls(linkBar.LinkText);
            if (urls.Count > 1)
                linkBar.ShowStatus(urls.Count + " links ready with the current settings.", Theme.TextSecondary);
            if (!IsTranscriptMode || downloadManager == null) return;
            if (urls.Count != 1 || DownloadUrlValidator.IsPlaylistUrl(urls[0])) return;
            if (!DownloadToolsReady || engineOperationRunning)
            {
                linkBar.ShowStatus(engineOperationRunning ? "Preparing download engines…" : "Install the download engines to check captions.", Theme.TextSecondary);
                return;
            }

            CancellationTokenSource check = new CancellationTokenSource();
            captionCheck = check;
            linkBar.ShowStatus("Checking captions…", Theme.TextSecondary);
            captionTask = InspectLinkCaptionsAsync(urls[0], settings.BrowserCookies, check);
        }

        private async Task<TranscriptCaptions.Source> InspectLinkCaptionsAsync(string url, CookieBrowser browser, CancellationTokenSource check)
        {
            try
            {
                await Task.Delay(300, check.Token);
                TranscriptCaptions.Source source = await downloadManager.InspectCaptionsAsync(ytDlpPath, url, browser, check.Token);
                if (captionCheck != check || IsDisposed) return null;
                captionSource = source;
                ShowCaptionAvailability();
                return source;
            }
            catch (OperationCanceledException) { return null; }
            catch (Exception ex)
            {
                if (captionCheck == check && !IsDisposed)
                {
                    DownloadFailure failure = DownloadFailure.Create("Finding captions", ex.Message);
                    string message = failure.Message == "Something unexpected went wrong." ?
                        "Couldn’t check captions. Press Enter to try again." : failure.Message;
                    linkBar.ShowStatus(message, Theme.AccentWarning);
                }
                return null;
            }
            finally
            {
                if (captionCheck == check) captionCheck = null;
                check.Dispose();
            }
        }

        private bool ShowCaptionAvailability()
        {
            TranscriptCaptions.Track track = TranscriptCaptions.Select(captionSource, settings.TranscriptLanguage);
            if (track != null)
            {
                linkBar.ShowStatus((track.Automatic ? "Auto-captions" : "Creator captions") +
                    " available in " + CaptionLanguageName(track.Language), Theme.AccentSuccess);
                return true;
            }
            bool hasOtherTracks = TranscriptCaptions.ListTracks(captionSource).Count > 0;
            linkBar.ShowStatus(hasOtherTracks ? "Choose an available language from the caption menu." :
                "This source has no captions to download.", Theme.AccentWarning);
            return false;
        }

        private async void SubmitLink(string text)
        {
            if (submittingLink) return;
            if (string.IsNullOrWhiteSpace(text))
            {
                StageClipboardLinks(false);
                text = linkBar.LinkText;
                if (string.IsNullOrWhiteSpace(text)) return;
            }
            List<string> urls = DownloadUrlValidator.ExtractUrls(text);
            if (urls.Count == 0)
            {
                linkBar.ShowStatus("Enter a valid link starting with http:// or https://.", Theme.AccentWarning);
                return;
            }
            submittingLink = true;
            DownloadKind kind = settings.SelectedKind;
            try
            {
                TranscriptCaptions.Source inspected = null;
                if (IsTranscriptMode && DownloadToolsReady && engineOperationRunning)
                {
                    linkBar.ShowStatus("Preparing download engines…", Theme.TextSecondary);
                    return;
                }
                if (IsTranscriptMode && DownloadToolsReady && !engineOperationRunning &&
                    urls.Count == 1 && !DownloadUrlValidator.IsPlaylistUrl(urls[0]))
                {
                    if (captionTask == null || captionTask.IsCompleted && captionSource == null) RefreshCaptionPreview();
                    Task<TranscriptCaptions.Source> current = captionTask;
                    if (current != null) inspected = await current;
                    if (IsDisposed || !Enabled || kind != settings.SelectedKind || text != linkBar.LinkText ||
                        current != captionTask || inspected == null || !ShowCaptionAvailability()) return;
                }
                List<string> remaining = ProcessInputText(text, InputSource.Paste, inspected);
                if (remaining == null || text != linkBar.LinkText) return;
                if (remaining.Count == 0) linkBar.Clear();
                else linkBar.Stage(string.Join(" ", remaining), false);
            }
            finally { submittingLink = false; }
        }
    }
}
