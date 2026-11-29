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
                    return "Transcript  ·  " + TranscriptFormatNames[(int)settings.TranscriptFormat];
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
            Func<int> separator = () =>
            {
                Panel line = new Panel
                {
                    BackColor = Theme.BorderSubtle, Location = new Point(pad, y + Dpi.Px(8)), Size = new Size(width, 1)
                };
                container.Controls.Add(line);
                return line.Bottom + Dpi.Px(8);
            };
            Action saved = () =>
            {
                settings.Save();
                UpdateHeaderSettings();
                RefreshCaptionPreview();
            };
            Func<string[], int, string, Action<int>, SegmentedChoice> segmented = (names, selected, accessibleName, choose) =>
            {
                SegmentedChoice choice = new SegmentedChoice(names, selected)
                {
                    Location = new Point(pad, y), Width = width, AccessibleName = accessibleName
                };
                choice.SelectionChanged += choose;
                container.Controls.Add(choice);
                return choice;
            };

            DownloadKind kind = settings.SelectedKind;
            y = heading("Type");
            y = segmented(new[] { "Video", "Audio", "Transcript" }, (int)kind, "Download type", index =>
            {
                settings.SelectedKind = (DownloadKind)index;
                saved();
                BeginInvoke(rebuild);
            }).Bottom + Dpi.Px(8);

            if (kind == DownloadKind.Transcript)
            {
                y = heading("Format");
                bool text = settings.TranscriptFormat == TranscriptFormat.TxtTimed || settings.TranscriptFormat == TranscriptFormat.TxtPlain;
                int format = text ? 2 : (int)settings.TranscriptFormat;
                y = segmented(new[] { "SRT", "VTT", "TXT" }, format, "Transcript format", index =>
                {
                    settings.TranscriptFormat = index == 2 ? TranscriptFormat.TxtTimed : (TranscriptFormat)index;
                    saved();
                    BeginInvoke(rebuild);
                }).Bottom;
                if (!text) return y;

                SwitchRow timestamps = new SwitchRow("Timestamps", "Start each line with its time", settings.TranscriptFormat == TranscriptFormat.TxtTimed)
                {
                    Location = new Point(Dpi.Px(8), y + Dpi.Px(6)), Width = container.Width - Dpi.Px(16)
                };
                timestamps.Toggled += on =>
                {
                    settings.TranscriptFormat = on ? TranscriptFormat.TxtTimed : TranscriptFormat.TxtPlain;
                    saved();
                };
                container.Controls.Add(timestamps);
                return timestamps.Bottom;
            }

            if (kind == DownloadKind.Audio)
            {
                int firstAudio = (int)DownloadMode.BestAudioOnlyMp3;
                string[] audioNames = new string[AudioFormatNotes.Length];
                for (int i = 0; i < audioNames.Length; i++) audioNames[i] = FormatShortNames[firstAudio + i];
                y = heading("Format");
                return AddOptionRows(container, popup, y, audioNames, AudioFormatNotes, null, settings.FormatIndex - firstAudio, true, 0, index =>
                {
                    settings.FormatIndex = firstAudio + index;
                    saved();
                });
            }

            int first = (int)DownloadMode.BestVideoAndAudioMp4;
            int last = (int)DownloadMode.BestVideoAndAudioMkv;
            string[] formats = new string[last - first + 1];
            for (int i = first; i <= last; i++) formats[i - first] = FormatShortNames[i];
            y = heading("Format");
            y = segmented(formats, Math.Max(0, Math.Min(formats.Length - 1, settings.FormatIndex - first)), "Format", index =>
            {
                settings.FormatIndex = first + index;
                saved();
                // Only MP4 converts to H.264, so the quality notes and the switch change.
                BeginInvoke(rebuild);
            }).Bottom + Dpi.Px(8);

            // YouTube has no H.264 above 1080p, so compatible MP4 at these qualities is converted after downloading.
            bool mp4 = settings.VideoFormat == DownloadMode.BestVideoAndAudioMp4;
            string[] badges = new string[QualityNames.Length];
            if (mp4 && settings.CompatibleVideo)
            {
                badges[0] = "May convert";
                badges[1] = badges[2] = "Converts to H.264";
            }
            y = heading("Quality");
            y = AddOptionRows(container, popup, y, QualityNames, badges, null, settings.QualityIndex, true, 0, index =>
            {
                settings.QualityIndex = index;
                saved();
            });
            if (!mp4) return y;

            y = separator();
            SwitchRow compatible = new SwitchRow("Compatible H.264", "Converts AV1/VP9 so files open in any editor", settings.CompatibleVideo)
            {
                Location = new Point(Dpi.Px(8), y), Width = container.Width - Dpi.Px(16)
            };
            compatible.Toggled += on =>
            {
                settings.CompatibleVideo = on;
                saved();
                BeginInvoke(rebuild);
            };
            container.Controls.Add(compatible);
            return compatible.Bottom;
        }

        private static readonly string[] AudioFormatNotes =
        {
            "Best VBR  ·  Universal", "Native AAC  ·  Fast copy", "Lossless audio", "16-bit PCM uncompressed"
        };

        // A list of choices with an optional note on the right of each. Picking one saves it and
        // either closes the popup or leaves it open for the choices below. Lists longer than
        // maxRows (when set) scroll.
        private int AddOptionRows(Panel container, BufferedDropDown popup, int top, string[] names, string[] badges, bool[] enabled,
            int selected, bool closeOnPick, int maxRows, Action<int> choose)
        {
            int pad = Dpi.Px(8);
            int rowHeight = Dpi.Px(32);
            int visibleRows = maxRows > 0 ? Math.Min(names.Length, maxRows) : names.Length;
            bool scrolls = visibleRows < names.Length;
            int scrollWidth = scrolls ? Dpi.Px(10) : 0;

            Panel viewport = new Panel
            {
                BackColor = Theme.BgSurface, Location = new Point(pad, top),
                Size = new Size(container.Width - pad * 2 - scrollWidth, visibleRows * rowHeight)
            };
            Panel content = new Panel
            {
                BackColor = Theme.BgSurface, Location = Point.Empty, Size = new Size(viewport.Width, names.Length * rowHeight)
            };
            viewport.Controls.Add(content);
            container.Controls.Add(viewport);

            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                bool available = enabled == null || enabled[i];
                PopupMenuRow row = new PopupMenuRow(names[i], badges == null ? null : badges[i], null, i == selected)
                {
                    Location = new Point(0, i * rowHeight), Width = content.Width, Height = rowHeight,
                    TitleOverrideColor = available ? Color.Empty : Theme.TextMuted,
                    Cursor = available ? Cursors.Hand : Cursors.Default
                };
                row.MouseDown += (s, e) =>
                {
                    if (e.Button != MouseButtons.Left || !available) return;
                    if (closeOnPick) popup.Close();
                    if (index != selected || closeOnPick) choose(index);
                };
                content.Controls.Add(row);
            }

            if (scrolls)
            {
                DarkScrollBar bar = new DarkScrollBar
                {
                    BackColor = Theme.BgSurface, Location = new Point(viewport.Right, top),
                    Size = new Size(scrollWidth, viewport.Height),
                    Maximum = content.Height - 1, LargeChange = viewport.Height, SmallChange = rowHeight
                };
                bar.Scroll += (s, e) => content.Top = -bar.Value;
                container.Controls.Add(bar);
                if (selected > 0) bar.Value = (selected - visibleRows / 2) * rowHeight;
                // Wheel messages go to the focused window, not the popup, so route them here while the list exists.
                WheelRouter wheel = new WheelRouter(viewport, bar);
                Application.AddMessageFilter(wheel);
                viewport.Disposed += (s, e) => Application.RemoveMessageFilter(wheel);
            }
            return viewport.Bottom;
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
            // Transcripts always use the video's original language.
            TranscriptCaptions.Track track = TranscriptCaptions.Select(captionSource, null);
            if (track != null)
            {
                linkBar.ShowStatus((track.Automatic ? "Auto-captions" : "Creator captions") +
                    " available in " + CaptionLanguageName(track.Language), Theme.AccentSuccess);
                return true;
            }
            bool hasOtherTracks = TranscriptCaptions.ListTracks(captionSource).Count > 0;
            linkBar.ShowStatus(hasOtherTracks ? "This source has no captions in its original language." :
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
