using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

namespace Stash
{
    public sealed class CompletedDownloadDetails
    {
        public double? DurationSeconds { get; private set; }
        public long? FileSizeBytes { get; private set; }
        public string Container { get; private set; }
        public int? Width { get; private set; }
        public int? Height { get; private set; }
        public double? FramesPerSecond { get; private set; }
        // Raw codec ids reported by yt-dlp (for example "avc1.640028" or "opus"); null when unknown.
        public string VideoCodec { get; private set; }
        public string AudioCodec { get; private set; }
        // "SDR", "HDR10", "HLG"... as reported by yt-dlp; null when unknown.
        public string DynamicRange { get; private set; }
        internal bool IsHdr { get { return DynamicRange != null && !string.Equals(DynamicRange, "SDR", StringComparison.OrdinalIgnoreCase); } }

        // The same field layout Parse reads, so the details survive a restart (file size is re-read from disk).
        internal string Serialize()
        {
            Func<double?, string> number = value => value.HasValue ? value.Value.ToString("R", CultureInfo.InvariantCulture) : "NA";
            return string.Join("|", new[]
            {
                number(DurationSeconds), number(Width), number(Height), number(FramesPerSecond),
                Container ?? "NA", VideoCodec ?? "NA", AudioCodec ?? "NA", DynamicRange ?? "NA"
            });
        }

        internal static CompletedDownloadDetails Parse(string fields)
        {
            if (string.IsNullOrEmpty(fields)) return null;
            string[] parts = fields.Split('|');
            // duration|width|height|fps|ext, optionally followed by |vcodec|acodec and |dynamic_range.
            if (parts.Length < 5 || parts.Length > 8 || parts.Length == 6) return null;
            double? duration = PositiveNumber(parts[0]);
            double? width = PositiveNumber(parts[1]);
            double? height = PositiveNumber(parts[2]);
            return new CompletedDownloadDetails
            {
                DurationSeconds = duration.HasValue && duration.Value <= int.MaxValue ? duration : null,
                Width = width.HasValue && width.Value <= int.MaxValue ? (int?)width.Value : null,
                Height = height.HasValue && height.Value <= int.MaxValue ? (int?)height.Value : null,
                FramesPerSecond = PositiveNumber(parts[3]),
                Container = parts[4] == "NA" ? null : parts[4].Trim().ToUpperInvariant(),
                VideoCodec = parts.Length >= 7 ? KnownCodec(parts[5]) : null,
                AudioCodec = parts.Length >= 7 ? KnownCodec(parts[6]) : null,
                DynamicRange = parts.Length == 8 ? KnownCodec(parts[7]) : null
            };
        }

        private static string KnownCodec(string text)
        {
            string codec = text.Trim();
            return codec.Length == 0 || codec == "NA" || string.Equals(codec, "none", StringComparison.OrdinalIgnoreCase) ? null : codec;
        }

        // Short name for a video codec id, for example "avc1.640028" -> "H.264".
        internal static string GetVideoCodecName(string codec)
        {
            if (string.IsNullOrEmpty(codec)) return null;
            string id = codec.ToLowerInvariant();
            if (id.StartsWith("avc") || id.StartsWith("h264")) return "H.264";
            if (id.StartsWith("hev") || id.StartsWith("hvc") || id.StartsWith("h265")) return "HEVC";
            if (id.StartsWith("av01") || id == "av1") return "AV1";
            if (id.StartsWith("vp09") || id.StartsWith("vp9")) return "VP9";
            if (id.StartsWith("vp8")) return "VP8";
            int dot = codec.IndexOf('.');
            return (dot > 0 ? codec.Substring(0, dot) : codec).ToUpperInvariant();
        }

        internal CompletedDownloadDetails WithCodecs(string videoCodec, string audioCodec)
        {
            CompletedDownloadDetails copy = (CompletedDownloadDetails)MemberwiseClone();
            copy.VideoCodec = videoCodec;
            copy.AudioCodec = audioCodec;
            return copy;
        }

        // MP4 files are meant to open in editors and older players, which expect AAC audio.
        internal bool HasNonAacAudio
        {
            get
            {
                if (AudioCodec == null) return false;
                string id = AudioCodec.ToLowerInvariant();
                return !id.StartsWith("mp4a") && !id.StartsWith("aac");
            }
        }

        private static double? PositiveNumber(string text)
        {
            double value;
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && !double.IsNaN(value) && !double.IsInfinity(value) && value > 0 ? (double?)value : null;
        }

        internal static Task<CompletedDownloadDetails> ReadFileAsync(string path, CompletedDownloadDetails metadata)
        {
            return Task.Run(() =>
            {
                CompletedDownloadDetails details = metadata == null ? new CompletedDownloadDetails() : (CompletedDownloadDetails)metadata.MemberwiseClone();
                if (string.IsNullOrWhiteSpace(path)) return details;
                try
                {
                    FileInfo file = new FileInfo(path);
                    if (file.Exists)
                    {
                        details.FileSizeBytes = file.Length;
                        details.Container = file.Extension.TrimStart('.').ToUpperInvariant();
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
                return details;
            });
        }

        public string GetSummary(DownloadMode mode)
        {
            List<string> parts = new List<string>();
            if (DurationSeconds.HasValue)
            {
                long seconds = (long)DurationSeconds.Value;
                parts.Add(seconds >= 3600
                    ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", seconds / 3600, seconds / 60 % 60, seconds % 60)
                    : string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", seconds / 60, seconds % 60));
            }
            if (FileSizeBytes.HasValue)
            {
                double size = FileSizeBytes.Value;
                string[] units = { "B", "KB", "MB", "GB", "TB" };
                int unit = 0;
                while (size >= 1000 && unit < units.Length - 1) { size /= 1000; unit++; }
                parts.Add(size.ToString(unit == 0 ? "0" : "0.#", CultureInfo.InvariantCulture) + " " + units[unit]);
            }
            parts.Add(string.IsNullOrWhiteSpace(Container) ? YtDlpCommandBuilder.GetTargetExtension(mode).TrimStart('.').ToUpperInvariant() : Container);
            bool video = mode == DownloadMode.BestVideoAndAudioMp4 || mode == DownloadMode.BestVideoAndAudioMkv;
            string codecName = video ? GetVideoCodecName(VideoCodec) : null;
            if (codecName != null) parts.Add(codecName);
            if (video && Width.HasValue && Height.HasValue)
            {
                int shortSide = Math.Min(Width.Value, Height.Value);
                string quality = shortSide >= 4320 ? "8K" : shortSide >= 2160 ? "4K" : shortSide >= 1440 ? "QHD" : shortSide >= 1080 ? "Full HD" : shortSide >= 720 ? "HD" : null;
                parts.Add(Width + "×" + Height + (quality == null ? "" : " (" + quality + ")"));
            }
            if (video && FramesPerSecond.HasValue)
                parts.Add(FramesPerSecond.Value.ToString("0.##", CultureInfo.InvariantCulture) + " fps");
            if (parts.Count == 1) parts.Add("Completed");
            return string.Join("   ·   ", parts);
        }
    }
}
