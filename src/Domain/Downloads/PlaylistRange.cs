using System;
using System.Collections.Generic;
using System.Globalization;

namespace Stash
{
    // Playlist picker helpers that do not depend on the UI.
    internal static class PlaylistRange
    {
        // Reads "5-20, 25" like a print dialog. Returns zero-based indexes in order without
        // duplicates, or null when the text is invalid or points outside 1..count.
        internal static List<int> Parse(string text, int count)
        {
            if (string.IsNullOrWhiteSpace(text) || count <= 0) return null;
            List<int> result = new List<int>();
            HashSet<int> seen = new HashSet<int>();
            // "5 - 20" and "5–20" mean the same as "5-20".
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\s*[-–—]\s*", "-");
            foreach (string part in text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int dash = part.IndexOf('-');
                int first, last;
                if (dash < 0)
                {
                    if (!TryNumber(part, out first)) return null;
                    last = first;
                }
                else
                {
                    string end = part.Substring(dash + 1);
                    if (!TryNumber(part.Substring(0, dash), out first)) return null;
                    // An open end ("30-") runs to the last video.
                    if (end.Length == 0) last = count;
                    else if (!TryNumber(end, out last)) return null;
                }
                if (first < 1 || last > count || first > last) return null;
                for (int i = first; i <= last; i++)
                    if (seen.Add(i - 1)) result.Add(i - 1);
            }
            return result.Count == 0 ? null : result;
        }

        private static bool TryNumber(string text, out int value)
        {
            return int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        // "4:05" or "1:02:05" for a row.
        internal static string FormatLength(double? seconds)
        {
            if (!seconds.HasValue || seconds.Value <= 0) return "";
            long total = (long)Math.Round(seconds.Value);
            return total >= 3600
                ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", total / 3600, total / 60 % 60, total % 60)
                : string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", total / 60, total % 60);
        }

        // "5 h 12 min", "25 min" or "48 s" for a total.
        internal static string FormatTotal(double seconds)
        {
            long total = (long)Math.Round(seconds);
            if (total <= 0) return "";
            if (total < 60) return total + " s";
            long minutes = (total + 30) / 60;
            if (minutes < 60) return minutes + " min";
            return minutes % 60 == 0 ? minutes / 60 + " h" : minutes / 60 + " h " + minutes % 60 + " min";
        }
    }
}
