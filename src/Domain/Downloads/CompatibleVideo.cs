using System;
using System.Globalization;

namespace Stash
{
    internal enum H264Encoder { Software, Nvidia, Intel, Amd }

    // Turns MP4 downloads into H.264 + AAC so they open in every editor and player.
    // Quality comes first: every encoder runs in constant-quality mode at a visually lossless level,
    // so the cost of conversion is file size and time, not visible detail.
    internal static class CompatibleVideo
    {
        internal const string TemporaryFileName = "stash-compatible.mp4";

        // Hardware encoders are tried first because 4K conversion on the CPU can take longer than the video itself.
        internal static readonly H264Encoder[] HardwareEncoders = { H264Encoder.Nvidia, H264Encoder.Intel, H264Encoder.Amd };

        internal static bool NeedsVideoConversion(CompletedDownloadDetails details)
        {
            if (details == null || details.VideoCodec == null) return false;
            return CompletedDownloadDetails.GetVideoCodecName(details.VideoCodec) != "H.264";
        }

        internal static string GetEncoderName(H264Encoder encoder)
        {
            switch (encoder)
            {
                case H264Encoder.Nvidia: return "NVIDIA GPU";
                case H264Encoder.Intel: return "Intel GPU";
                case H264Encoder.Amd: return "AMD GPU";
                default: return "CPU";
            }
        }

        // ":V" targets real video streams only, so embedded cover art is copied rather than re-encoded.
        // 8-bit 4:2:0 High profile is what editors, browsers, TVs and phones all decode.
        internal static string BuildEncoderArguments(H264Encoder encoder)
        {
            switch (encoder)
            {
                case H264Encoder.Nvidia:
                    return "-c:V h264_nvenc -preset p7 -tune hq -rc vbr -cq 17 -b:V 0 -spatial-aq 1 -temporal-aq 1 -rc-lookahead 32 -profile:V high -pix_fmt:V yuv420p";
                case H264Encoder.Intel:
                    return "-c:V h264_qsv -preset veryslow -global_quality 17 -profile:V high -pix_fmt:V nv12";
                case H264Encoder.Amd:
                    return "-c:V h264_amf -quality quality -rc cqp -qp_i 17 -qp_p 17 -qp_b 19 -profile:V high -pix_fmt:V yuv420p";
                default:
                    // CRF 17 is visually lossless; a slower preset would mostly save size, not add detail.
                    return "-c:V libx264 -preset medium -crf 17 -profile:V high -pix_fmt:V yuv420p";
            }
        }

        // A tiny encode that succeeds only when the encoder, its driver and these exact options all work.
        internal static string BuildProbeArguments(H264Encoder encoder)
        {
            return "-hide_banner -nostdin -loglevel error -f lavfi -i color=black:s=1280x720:r=30 -frames:v 5 " +
                BuildEncoderArguments(encoder) + " -f null -";
        }

        internal static string BuildConversionArguments(string source, string destination, H264Encoder? videoEncoder, bool convertAudio)
        {
            return "-hide_banner -nostdin -loglevel error -nostats -progress pipe:1 -y -i " + CommandLine.Quote(source) +
                " -map 0 -c copy " +
                (videoEncoder.HasValue ? BuildEncoderArguments(videoEncoder.Value) + " " : "") +
                (convertAudio ? "-c:a aac -b:a 192k " : "") +
                "-map_metadata 0 -map_chapters 0 -max_muxing_queue_size 4096 -movflags +faststart " + CommandLine.Quote(destination);
        }

        // Reads one line of "-progress" output. Returns true when the encoded position or speed changed.
        internal static bool ParseProgressLine(string line, ref double encodedSeconds, ref double speed)
        {
            if (string.IsNullOrEmpty(line)) return false;
            int equals = line.IndexOf('=');
            if (equals <= 0) return false;
            string key = line.Substring(0, equals).Trim();
            string value = line.Substring(equals + 1).Trim();
            double number;
            // Despite its name, out_time_ms is also reported in microseconds.
            if ((key == "out_time_us" || key == "out_time_ms") &&
                double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && number >= 0)
            {
                encodedSeconds = number / 1000000.0;
                return true;
            }
            if (key == "speed" && double.TryParse(value.TrimEnd('x', 'X'), NumberStyles.Float, CultureInfo.InvariantCulture, out number) && number > 0)
            {
                speed = number;
                return true;
            }
            return false;
        }

        internal static string FormatRemaining(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) return "—";
            long total = (long)Math.Ceiling(seconds);
            return total >= 3600
                ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", total / 3600, total / 60 % 60, total % 60)
                : string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", total / 60, total % 60);
        }
    }
}
