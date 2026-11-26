using System;
using System.IO;
using System.Text;

namespace Stash
{
    public static class YtDlpCommandBuilder
    {
        public static string GetTargetExtension(DownloadMode mode)
        {
            switch (mode)
            {
                case DownloadMode.BestVideoAndAudioMp4: return ".mp4";
                case DownloadMode.BestVideoAndAudioMkv: return ".mkv";
                case DownloadMode.BestAudioOnlyMp3: return ".mp3";
                case DownloadMode.BestAudioOnlyM4a: return ".m4a";
                case DownloadMode.BestAudioOnlyFlac: return ".flac";
                case DownloadMode.BestAudioOnlyWav: return ".wav";
                case DownloadMode.TranscriptOnly: return ".srt";
                default: return ".mp4";
            }
        }

        internal static string GetTranscriptExtension(TranscriptFormat format)
        {
            switch (format)
            {
                case TranscriptFormat.Vtt: return ".vtt";
                case TranscriptFormat.TxtTimed:
                case TranscriptFormat.TxtPlain: return ".txt";
                default: return ".srt";
            }
        }

        internal static string GetCaptionExtension(TranscriptFormat format)
        {
            return format == TranscriptFormat.Vtt ? ".vtt" : ".srt";
        }

        public static int GetResolutionHeightCap(VideoResolution res)
        {
            switch (res)
            {
                case VideoResolution.Uhd2160p: return 2160;
                case VideoResolution.Qhd1440p: return 1440;
                case VideoResolution.Fhd1080p: return 1080;
                case VideoResolution.Hd720p: return 720;
                case VideoResolution.Sd480p: return 480;
                case VideoResolution.Low360p: return 360;
                default: return 0; // Best / Uncapped
            }
        }

        public static string BuildBadgeLabel(DownloadMode mode, VideoResolution res, bool meta, bool thumb, int concurrentFragments)
        {
            string formatPart;
            bool isVideo = (mode == DownloadMode.BestVideoAndAudioMp4 || mode == DownloadMode.BestVideoAndAudioMkv);

            if (isVideo)
            {
                string container = (mode == DownloadMode.BestVideoAndAudioMp4) ? "MP4" : "MKV";
                string resText = "BEST";
                switch (res)
                {
                    case VideoResolution.Uhd2160p: resText = "4K"; break;
                    case VideoResolution.Qhd1440p: resText = "1440P"; break;
                    case VideoResolution.Fhd1080p: resText = "1080P"; break;
                    case VideoResolution.Hd720p: resText = "720P"; break;
                    case VideoResolution.Sd480p: resText = "480P"; break;
                    case VideoResolution.Low360p: resText = "360P"; break;
                }
                formatPart = container + " • " + resText;
            }
            else
            {
                switch (mode)
                {
                    case DownloadMode.BestAudioOnlyMp3: formatPart = "MP3 • BEST VBR"; break;
                    case DownloadMode.BestAudioOnlyM4a: formatPart = "M4A • BEST"; break;
                    case DownloadMode.BestAudioOnlyFlac: formatPart = "FLAC • LOSSLESS"; break;
                    case DownloadMode.BestAudioOnlyWav: formatPart = "WAV • 16-BIT PCM"; break;
                    default: formatPart = "AUDIO"; break;
                }
            }

            if (meta || (thumb && mode != DownloadMode.BestAudioOnlyWav))
            {
                formatPart += " • TAGS";
            }

            return formatPart.Replace(" • ", "   ·   ");
        }

        internal static string BuildBrowserCookieArguments(CookieBrowser browser)
        {
            if (browser == CookieBrowser.None || !Enum.IsDefined(typeof(CookieBrowser), browser)) return "";
            return "--cookies-from-browser " + browser.ToString().ToLowerInvariant() + " ";
        }

        // Prints title, id and uploader on separate lines.
        internal static string BuildMetadataArguments(DownloadQueueItem item)
        {
            return BuildBrowserCookieArguments(item.BrowserCookies) +
                "--no-playlist --skip-download --no-warnings --print \"%(title)s\" --print \"%(id)s\" --print \"%(uploader,channel|NA)s\" " +
                CommandLine.Quote(item.Url);
        }

        internal static string BuildTranscriptMetadataArguments(string url, CookieBrowser browser)
        {
            return "--ignore-config --encoding utf-8 --no-playlist --ignore-no-formats-error --dump-single-json " +
                BuildBrowserCookieArguments(browser) + "-- " + CommandLine.Quote(url);
        }

        internal static string BuildTranscriptArguments(DownloadQueueItem item, TranscriptCaptions.Track track, string ffmpegPath)
        {
            string format = GetCaptionExtension(item.TranscriptFormat).Substring(1);
            string ffmpeg = string.IsNullOrEmpty(ffmpegPath) ? "" :
                "--ffmpeg-location " + CommandLine.Quote(Path.GetDirectoryName(ffmpegPath)) + " ";
            return "--ignore-config --no-playlist --ignore-no-formats-error --skip-download --windows-filenames " +
                BuildBrowserCookieArguments(item.BrowserCookies) + ffmpeg +
                (track.Automatic ? "--write-auto-subs " : "--write-subs ") +
                "--sub-langs " + CommandLine.Quote("^" + track.Language + "$") + " --sub-format " + format + "/best " +
                "--convert-subs " + format + " --paths " + CommandLine.Quote("home:" + item.TemporaryFolder) +
                " -o " + CommandLine.Quote("caption.%(ext)s") + " -- " + CommandLine.Quote(item.Url);
        }

        internal static string BuildBaseFileName(FileNameStyle style, string title, string id, string uploader)
        {
            string cleanTitle = StorageFileService.SanitizeFileName(title);
            if (style == FileNameStyle.TitleWithId && !string.IsNullOrWhiteSpace(id) && !string.IsNullOrEmpty(cleanTitle))
            {
                // Keep the id suffix even when a long title has to be shortened.
                string suffix = " [" + StorageFileService.SanitizeFileName(id) + "]";
                int room = Math.Max(1, StorageFileService.MaxSafeBaseFileNameLength - suffix.Length);
                if (cleanTitle.Length > room) cleanTitle = cleanTitle.Substring(0, room).TrimEnd(' ', '.');
                return cleanTitle + suffix;
            }
            if (style == FileNameStyle.UploaderAndTitle && !string.IsNullOrWhiteSpace(uploader) && uploader.Trim() != "NA" && !string.IsNullOrEmpty(cleanTitle))
                return StorageFileService.SanitizeFileName(uploader.Trim() + " - " + title);
            return cleanTitle;
        }

        public static string BuildArguments(DownloadQueueItem item, string ffmpegPath)
        {
            if (item.Mode == DownloadMode.TranscriptOnly)
                throw new InvalidOperationException("Transcript downloads require a selected caption track.");
            string safeCustomName = !string.IsNullOrEmpty(item.CustomBaseFileName)
                ? StorageFileService.SanitizeFileName(item.CustomBaseFileName)
                : null;

            string outputTemplate = !string.IsNullOrEmpty(safeCustomName)
                ? safeCustomName.Replace("%", "%%") + ".%(ext)s"
                : "%(title).100B.%(ext)s";

            StringBuilder args = new StringBuilder();
            args.Append(BuildBrowserCookieArguments(item.BrowserCookies));
            args.Append("--paths " + CommandLine.Quote("home:" + Path.GetFullPath(item.OutputFolder)) + " --paths " + CommandLine.Quote("temp:" + item.TemporaryFolder) + " ");
            args.Append("--print \"after_move:STASH_FINAL:%(filepath)s\" --no-simulate ");
            args.Append("--print \"after_move:STASH_MEDIA:%(duration)s|%(width)s|%(height)s|%(fps)s|%(ext)s|%(vcodec)s|%(acodec)s|%(dynamic_range)s\" ");
            args.Append("--print \"before_dl:STASH_THUMBNAIL:%(thumbnail)s\" ");
            args.Append("--newline --no-colors --progress --no-playlist --continue --windows-filenames --trim-filenames 120 ");
            args.Append("--progress-template \"download:STASH_PROGRESS:%(info.vcodec)s|%(info.acodec)s|%(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s\" ");

            // Multi-Connection Turbo Downloading: concurrent DASH/HLS fragments + chunked HTTP Range requests to bypass single-stream server throttling
            if (item.ConcurrentFragments > 1)
            {
                args.AppendFormat("--concurrent-fragments {0} --buffer-size 16K --http-chunk-size 10M ", item.ConcurrentFragments);
            }

            if (!string.IsNullOrEmpty(ffmpegPath) && File.Exists(ffmpegPath))
            {
                string ffmpegDir = Path.GetDirectoryName(ffmpegPath);
                args.Append("--ffmpeg-location " + CommandLine.Quote(ffmpegDir) + " ");
            }

            int heightCap = GetResolutionHeightCap(item.Resolution);

            switch (item.Mode)
            {
                case DownloadMode.BestVideoAndAudioMp4:
                {
                    // 1) For <= 1080p caps: prioritize native H.264 (avc) + AAC (mp4a/m4a) so FFmpeg only stream-copies, with safe fallbacks.
                    // 2) For Best / 1440p / 4K: rank resolution first, then prefer H.264 at that resolution. Above 1080p
                    //    YouTube only offers AV1/VP9. With compatible video on, those are converted to H.264 after the
                    //    download, so an SDR source is preferred (HDR cannot be converted without washed-out colours).
                    //    With it off, yt-dlp's own codec order (AV1 before VP9) keeps the smallest files.
                    // Prefer native AAC audio for the MP4 mux.
                    string mp4Filter;
                    string mp4Sort;
                    string codecSort = item.CompatibleVideo ? "vcodec:h264" : "vcodec";
                    string sdrFirst = !item.CompatibleVideo ? "" : heightCap > 0
                        ? string.Format("bv*[height<={0}][dynamic_range=SDR]+ba[acodec^=mp4a]/", heightCap)
                        : "bv*[dynamic_range=SDR]+ba[acodec^=mp4a]/";
                    if (heightCap > 0 && heightCap <= 1080)
                    {
                        mp4Filter = string.Format(
                            "bv*[vcodec^=avc][height<={0}]+ba[acodec^=mp4a]/bv*[ext=mp4][height<={0}]+ba[ext=m4a]/bv*[height<={0}]+ba[ext=m4a]/bv*[height<={0}]+ba/b[height<={0}]/bv*+ba/b",
                            heightCap);
                        mp4Sort = string.Format("res:{0},vcodec:h264,acodec:aac,ext:mp4:m4a", heightCap);
                    }
                    else if (heightCap > 1080)
                    {
                        mp4Filter = sdrFirst + string.Format(
                            "bv*[height<={0}]+ba[acodec^=mp4a]/bv*[height<={0}]+ba[ext=m4a]/bv*[height<={0}]+ba/b[height<={0}]/bv*+ba/b",
                            heightCap);
                        mp4Sort = string.Format("res:{0},{1},acodec:aac,ext:mp4:m4a", heightCap, codecSort);
                    }
                    else
                    {
                        mp4Filter = sdrFirst + "bv*+ba[acodec^=mp4a]/bv*+ba[ext=m4a]/bv*+ba/b";
                        mp4Sort = "res," + codecSort + ",acodec:aac,ext:mp4:m4a";
                    }
                    args.AppendFormat("-f \"{0}\" -S \"{1}\" --merge-output-format mp4 ", mp4Filter, mp4Sort);
                    break;
                }
                case DownloadMode.BestVideoAndAudioMkv:
                {
                    string mkvFilter = heightCap > 0
                        ? string.Format("bv*[height<={0}]+ba/b[height<={0}]/bv*+ba/b", heightCap)
                        : "bv*+ba/b";
                    args.AppendFormat("-f \"{0}\" --merge-output-format mkv ", mkvFilter);
                    break;
                }
                case DownloadMode.BestAudioOnlyMp3:
                    args.Append("-f \"ba/b\" -x --audio-format mp3 --audio-quality 0 ");
                    break;
                case DownloadMode.BestAudioOnlyM4a:
                    // Prefer native AAC/m4a stream so FFmpeg can fast-copy without re-encoding
                    args.Append("-f \"ba[acodec^=mp4a]/ba[ext=m4a]/ba/b\" -x --audio-format m4a --audio-quality 0 ");
                    break;
                case DownloadMode.BestAudioOnlyFlac:
                    args.Append("-f \"ba/b\" -x --audio-format flac --audio-quality 0 ");
                    break;
                case DownloadMode.BestAudioOnlyWav:
                    args.Append("-f \"ba/b\" -x --audio-format wav --postprocessor-args \"ExtractAudio+ffmpeg_o:-c:a pcm_s16le\" ");
                    break;
            }

            if (item.EmbedMetadata)
            {
                args.Append(item.Mode == DownloadMode.BestAudioOnlyWav
                    ? "--embed-metadata --no-embed-chapters " : "--embed-metadata --embed-chapters ");
            }

            if (item.EmbedThumbnail && item.Mode != DownloadMode.BestAudioOnlyWav)
            {
                args.Append("--embed-thumbnail --convert-thumbnails jpg ");
            }

            args.Append("-o " + CommandLine.Quote(outputTemplate) + " ");

            // Soft subtitles: embedded as toggleable tracks (not burned in). Video containers only.
            bool isVideoMode = (item.Mode == DownloadMode.BestVideoAndAudioMp4 || item.Mode == DownloadMode.BestVideoAndAudioMkv);
            if (isVideoMode && (item.EmbedSubtitles || item.IncludeAutoCaptions))
            {
                if (item.EmbedSubtitles) args.Append("--write-subs ");
                if (item.IncludeAutoCaptions) args.Append("--write-auto-subs ");

                // Creator subtitles: every language. Auto-captions: limit to English + the video's original
                // language, otherwise YouTube's machine translations would add 100+ tracks.
                string subLangs = item.IncludeAutoCaptions ? "en,en-US,en-GB,.*-orig,-live_chat" : "all,-live_chat";
                args.AppendFormat("--sub-langs \"{0}\" --convert-subs srt --embed-subs --compat-options no-keep-subs ", subLangs);

                // A failed subtitle fetch (e.g. HTTP 429 on captions) should not fail the whole video.
                args.Append("--ignore-errors ");
            }

            args.Append(CommandLine.Quote(item.Url));

            return args.ToString();
        }
    }
}
