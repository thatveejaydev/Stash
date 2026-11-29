using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Stash
{
    public partial class MainForm
    {
        private static readonly CookieBrowser[] CookieBrowsers = (CookieBrowser[])Enum.GetValues(typeof(CookieBrowser));
        private static readonly int[] SpeedBoostCounts = { 1, 4, 8, 12, 16 };

        private static string GetCookieShortName(CookieBrowser browser)
        {
            return browser == CookieBrowser.None ? "Off" : browser.ToString();
        }

        private string GetFolderShortDisplayName(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return "Downloads";
            string trimmed = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string leaf = Path.GetFileName(trimmed);
            if (string.IsNullOrEmpty(leaf)) return fullPath;
            if (leaf.Length > 22) return leaf.Substring(0, 20) + "…";
            return leaf;
        }

        // ---- Settings popup ----

        // Toggles for how files are saved, dropdowns for how downloads run, and the version with an update check.
        private void ShowSettingsPopup(Control anchor)
        {
            Panel container = Theme.CreatePopupPanel(Dpi.Px(320), Dpi.Px(100));
            BufferedDropDown popup = BufferedDropDown.Create(container, true);
            container.Height = FillSettingsPanel(container, popup);
            popup.FitContent(container.Size);
            popup.Closed += (s, e) =>
            {
                if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)popup.Dispose);
            };
            popup.Show(anchor, new Point(anchor.Width - popup.Width, anchor.Height + Dpi.Px(6)));
        }

        private int FillSettingsPanel(Panel container, BufferedDropDown popup)
        {
            int pad = Dpi.Px(16);
            int width = container.Width - pad * 2;
            int y = Dpi.Px(8);

            Label heading = new Label
            {
                Text = "DOWNLOADS", AutoSize = false, UseMnemonic = false,
                Font = Theme.GetFont("Segoe UI Semibold", 7.6F), ForeColor = Theme.TextMuted, BackColor = Theme.BgSurface,
                TextAlign = ContentAlignment.BottomLeft, Location = new Point(pad, y), Size = new Size(width, Dpi.Px(22))
            };
            container.Controls.Add(heading);
            y = heading.Bottom + Dpi.Px(4);

            Action<string, string, bool, Action<bool>> addSwitch = (title, subText, on, set) =>
            {
                SwitchRow row = new SwitchRow(title, subText, on)
                {
                    Location = new Point(pad - Dpi.Px(12), y), Width = width + Dpi.Px(24)
                };
                row.Toggled += value =>
                {
                    set(value);
                    settings.Save();
                };
                container.Controls.Add(row);
                y = row.Bottom;
            };
            Action addSeparator = () =>
            {
                Panel line = new Panel { BackColor = Theme.BorderSubtle, Location = new Point(pad, y + Dpi.Px(8)), Size = new Size(width, 1) };
                container.Controls.Add(line);
                y = line.Bottom + Dpi.Px(8);
            };
            // A label with a dropdown on the right that opens its own list of choices.
            Action<string, int, string[], int, Action<int>> addSelect = (title, boxWidth, names, selected, choose) =>
            {
                int rowHeight = Dpi.Px(40);
                Label label = new Label
                {
                    Text = title, AutoSize = false, UseMnemonic = false,
                    Font = Theme.GetFont("Segoe UI Semibold", 9.2F), ForeColor = Theme.TextPrimary, BackColor = Theme.BgSurface,
                    TextAlign = ContentAlignment.MiddleLeft, Location = new Point(pad, y), Size = new Size(width - boxWidth, rowHeight)
                };
                SelectBox box = new SelectBox(names[Math.Max(0, selected)])
                {
                    Location = new Point(pad + width - boxWidth, y + (rowHeight - Dpi.Px(28)) / 2), Width = boxWidth,
                    AccessibleName = title
                };
                int current = selected;
                box.Click += (s, e) => ShowSelectChoices(box, popup, names, current, index =>
                {
                    current = index;
                    choose(index);
                    settings.Save();
                });
                container.Controls.Add(label);
                container.Controls.Add(box);
                y += rowHeight;
            };

            addSwitch("Embed subtitles", "Creator & auto-captions as toggleable tracks",
                settings.EmbedSubtitles || settings.IncludeAutoCaptions,
                on => { settings.EmbedSubtitles = on; settings.IncludeAutoCaptions = on; });
            addSwitch("Embed metadata & cover art", "Title, channel, chapters and thumbnail",
                settings.EmbedMetadata || settings.EmbedThumbnail,
                on => { settings.EmbedMetadata = on; settings.EmbedThumbnail = on; });
            addSwitch("Auto-number duplicates", "Save as “Title (2)” without interrupting",
                settings.AutoNumberDuplicates, on => settings.AutoNumberDuplicates = on);

            addSeparator();
            string[] parallel = new string[6];
            for (int n = 1; n <= parallel.Length; n++) parallel[n - 1] = n + " at once";
            addSelect("Parallel downloads", Dpi.Px(88), parallel, settings.ParallelCount - 1, index =>
            {
                settings.ParallelCount = index + 1;
                ProcessQueue();
            });
            string[] boosts = new string[SpeedBoostCounts.Length];
            for (int i = 0; i < boosts.Length; i++) boosts[i] = SpeedBoostCounts[i] + "x";
            addSelect("Speed boost", Dpi.Px(88), boosts, Array.IndexOf(SpeedBoostCounts, settings.ConcurrentFragments),
                index => settings.ConcurrentFragments = SpeedBoostCounts[index]);
            string[] cookies = new string[CookieBrowsers.Length];
            for (int i = 0; i < cookies.Length; i++) cookies[i] = GetCookieShortName(CookieBrowsers[i]);
            addSelect("Browser cookies", Dpi.Px(150), cookies, Array.IndexOf(CookieBrowsers, settings.BrowserCookies), index =>
            {
                settings.BrowserCookies = CookieBrowsers[index];
                RefreshCaptionPreview();
            });

            addSeparator();
            Label version = new Label
            {
                Text = "Stash v" + Application.ProductVersion + " · " + GetEngineShortStatus(), AutoSize = false, UseMnemonic = false,
                Font = Theme.GetFont("Segoe UI", 8.4F), ForeColor = Theme.TextMuted, BackColor = Theme.BgSurface,
                TextAlign = ContentAlignment.MiddleLeft, Location = new Point(pad, y), Size = new Size(width - Dpi.Px(100), Dpi.Px(30))
            };
            Label updates = new Label
            {
                Text = "More info", AutoSize = false, UseMnemonic = false, Cursor = Cursors.Hand,
                Font = Theme.GetFont("Segoe UI", 8.4F), ForeColor = Theme.AccentText, BackColor = Theme.BgSurface,
                TextAlign = ContentAlignment.MiddleRight, Location = new Point(version.Right, y), Size = new Size(Dpi.Px(100), Dpi.Px(30))
            };
            updates.MouseEnter += (s, e) => updates.ForeColor = Theme.BrandPurpleLight;
            updates.MouseLeave += (s, e) => updates.ForeColor = Theme.AccentText;
            updates.MouseDown += async (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                popup.Close();
                await ShowInformationAsync();
            };
            container.Controls.Add(version);
            container.Controls.Add(updates);
            return updates.Bottom + Dpi.Px(8);
        }

        // A dropdown's choices, in a popup of their own under the box. Linking it to the settings
        // popup keeps the settings open while the list is used.
        private void ShowSelectChoices(SelectBox box, BufferedDropDown owner, string[] names, int selected, Action<int> choose)
        {
            // Clicking the box while its list is open closes the list first; don't reopen it.
            if (Environment.TickCount - box.LastClosedTick < 200) return;
            int rowHeight = Dpi.Px(30);
            int pad = Dpi.Px(4);
            Font measure = Theme.GetFont("Segoe UI", 9.2F, FontStyle.Bold);
            int width = box.Width;
            foreach (string name in names) width = Math.Max(width, TextRenderer.MeasureText(name, measure).Width + Dpi.Px(56));
            Panel panel = Theme.CreatePopupPanel(width, names.Length * rowHeight + pad * 2);
            BufferedDropDown list = BufferedDropDown.Create(panel, true);
            list.OwnerItem = owner.Items[0];
            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                PopupMenuRow row = new PopupMenuRow(names[i], null, null, i == selected)
                {
                    Location = new Point(pad, pad + i * rowHeight), Width = width - pad * 2, Height = rowHeight
                };
                row.MouseDown += (s, e) =>
                {
                    if (e.Button != MouseButtons.Left) return;
                    list.Close();
                    box.Text = names[index];
                    choose(index);
                };
                panel.Controls.Add(row);
            }
            list.Closed += (s, e) =>
            {
                box.LastClosedTick = Environment.TickCount;
                if (!box.IsDisposed) box.Expanded = false;
                if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)list.Dispose);
            };
            box.Expanded = true;
            list.Show(box, new Point(box.Width - width, box.Height + Dpi.Px(4)));
        }

        private string GetEngineShortStatus()
        {
            if (engineOperationRunning) return "Updating engines";
            return DownloadToolsReady ? "Engines ready" : "Engines missing";
        }

        private Panel BuildSaveToSubmenuPanel(Func<ToolStripDropDown> popup, Control anchor)
        {
            int width = Dpi.Px(340);
            int rowH = Dpi.Px(46);
            List<string> folders = new List<string>(settings.RecentFolders);
            Panel container = Theme.CreatePopupPanel(width, folders.Count * rowH + Dpi.Px(68) + Dpi.Px(14));
            container.Paint += (s, e) =>
            {
                using (Pen p = new Pen(Theme.BorderSubtle))
                {
                    int y = folders.Count * rowH + Dpi.Px(7);
                    e.Graphics.DrawLine(p, Dpi.Px(8), y, container.Width - Dpi.Px(8), y);
                }
            };
            for (int i = 0; i < folders.Count; i++)
            {
                string folderPath = folders[i];
                string leaf = Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.IsNullOrEmpty(leaf)) leaf = folderPath;
                PopupMenuRow row = new PopupMenuRow(leaf, null, folderPath,
                    string.Equals(folderPath, settings.CurrentOutputFolder, StringComparison.OrdinalIgnoreCase))
                {
                    Location = new Point(Dpi.Px(4), Dpi.Px(4) + i * rowH),
                    Width = width - Dpi.Px(8),
                    AllowRemove = folders.Count > 1
                };
                row.MouseDown += (s, e) =>
                {
                    if (e.Button != MouseButtons.Left) return;
                    SelectOutputFolder(folderPath);
                    foreach (Control c in container.Controls)
                    {
                        PopupMenuRow other = c as PopupMenuRow;
                        if (other == null || !other.AllowRemove && other.SubText == null) continue;
                        other.IsSelected = other == row;
                        other.Invalidate();
                    }
                };
                row.RemoveClicked += (s, e) =>
                {
                    settings.RemoveFolderFromHistory(folderPath);
                    UpdateHeaderSettings();
                    ToolStripDropDown current = popup();
                    if (current != null) current.Close();
                    BeginInvoke((Action)(() => ShowFolderPopup(anchor)));
                };
                container.Controls.Add(row);
                ShowFreeSpaceAsync(row, folderPath);
            }

            PopupMenuRow browse = new PopupMenuRow("Choose another folder…", null, null, false, "")
            {
                Location = new Point(Dpi.Px(4), folders.Count * rowH + Dpi.Px(12)),
                Width = width - Dpi.Px(8),
                TitleOverrideColor = Theme.AccentText
            };
            browse.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                ToolStripDropDown current = popup();
                if (current != null) current.Close();
                BeginInvoke((Action)PromptBrowseForFolder);
            };
            container.Controls.Add(browse);

            PopupMenuRow open = new PopupMenuRow("Open " + GetFolderShortDisplayName(settings.CurrentOutputFolder) + " in Explorer", null, null, false, "")
            {
                Location = new Point(Dpi.Px(4), browse.Bottom),
                Width = width - Dpi.Px(8),
                TitleOverrideColor = Theme.TextSecondary
            };
            open.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                ToolStripDropDown current = popup();
                if (current != null) current.Close();
                BeginInvoke((Action)OpenOutputFolder);
            };
            container.Controls.Add(open);
            return container;
        }

        // Free space is read off the UI thread: a sleeping network drive can take seconds to answer.
        private void ShowFreeSpaceAsync(PopupMenuRow row, string folderPath)
        {
            System.Threading.Tasks.Task.Run(() => StorageFileService.GetAvailableFreeSpace(folderPath)).ContinueWith(task =>
            {
                if (task.Status != System.Threading.Tasks.TaskStatus.RanToCompletion || task.Result < 0 || row.IsDisposed) return;
                row.SubText = folderPath + "  ·  " + FormatFreeSpace(task.Result) + " free";
                row.Invalidate();
            }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
        }

        private static string FormatFreeSpace(long bytes)
        {
            double size = bytes;
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            int unit = 0;
            while (size >= 1000 && unit < units.Length - 1) { size /= 1000; unit++; }
            return size.ToString(size >= 100 || unit == 0 ? "0" : "0.#", System.Globalization.CultureInfo.InvariantCulture) + " " + units[unit];
        }

        private void OpenOutputFolder()
        {
            string folder = settings.CurrentOutputFolder;
            try
            {
                Directory.CreateDirectory(folder);
                System.Diagnostics.Process.Start("explorer.exe", CommandLine.Quote(folder));
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not open the download folder", ex);
                ShowNotice("Couldn't open " + folder + ".");
            }
        }

        private void SelectOutputFolder(string folderPath)
        {
            settings.AddFolderToHistory(folderPath);
            UpdateHeaderSettings();
        }

        private void PromptBrowseForFolder()
        {
            string chosen = ModernFolderPicker.ShowDialog(Handle, settings.CurrentOutputFolder, "Choose where downloads are saved");
            if (!string.IsNullOrWhiteSpace(chosen)) SelectOutputFolder(chosen);
        }
    }
}
