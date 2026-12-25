using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;

namespace FrameMark
{
    internal static class Probe
    {
        static readonly HashSet<string> Images = new HashSet<string>(
            ".jpg .jpeg .jpe .jfif .png .bmp .webp .tif .tiff .avif".Split(' '), StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> Videos = new HashSet<string>(
            ".mp4 .m4v .mov .mkv .avi .webm .flv .wmv .mpg .mpeg .ts .m2ts .mts .3gp .3g2 .vob .mxf .ogv .f4v .asf".Split(' '), StringComparer.OrdinalIgnoreCase);

        public static bool IsImage(string path) { return Images.Contains(Path.GetExtension(path)); }
        public static bool IsVideo(string path) { return Videos.Contains(Path.GetExtension(path)); }

        static string FolderKey(string folder)
        {
            return Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        }

        public static List<string> Find(string folder, bool recursive, string outputFolder,
                                        IEnumerable<string> excludedFiles, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var exclude = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (excludedFiles != null)
                foreach (string path in excludedFiles)
                    if (!string.IsNullOrWhiteSpace(path)) exclude.Add(Path.GetFullPath(path));

            string root = FolderKey(folder);
            string output = string.IsNullOrWhiteSpace(outputFolder) ? null : FolderKey(outputFolder);
            var pending = new Stack<string>();
            var files = new List<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                string current = pending.Pop();
                token.ThrowIfCancellationRequested();
                try
                {
                    foreach (var entry in new DirectoryInfo(current).EnumerateFileSystemInfos())
                    {
                        token.ThrowIfCancellationRequested();
                        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        string path = entry.FullName;
                        if ((entry.Attributes & FileAttributes.Directory) != 0)
                        {
                            // Do not descend into our output. A sibling such as "export2" is still input.
                            if (recursive && !string.Equals(FolderKey(path), output, StringComparison.OrdinalIgnoreCase))
                                pending.Push(path);
                        }
                        else if ((IsImage(path) || IsVideo(path)) && !exclude.Contains(path)
                            && !entry.Name.StartsWith(".framemark-", StringComparison.OrdinalIgnoreCase))
                            files.Add(path);
                    }
                }
                catch (UnauthorizedAccessException) { if (current == root) throw; }
                catch (DirectoryNotFoundException) { if (current == root) throw; }
            }
            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files;
        }

        // Only request the fields we use. In particular, avoid importing arbitrary tags and cover art.
        sealed class ProbeResult
        {
            public Section[] streams { get; set; }
            public Section[] frames { get; set; }
            public Section format { get; set; }
        }

        sealed class Section
        {
            public int index { get; set; }
            public string codec_type { get; set; }
            public int width { get; set; }
            public int height { get; set; }
            public string sample_aspect_ratio { get; set; }
            public string duration { get; set; }
            public string nb_frames { get; set; }
            public Disposition disposition { get; set; }
            public Tags tags { get; set; }
            public Matrix[] side_data_list { get; set; }

            public bool IsDefault { get { return disposition != null && disposition.@default != 0; } }

            public double GetRotation(double fallback)
            {
                if (side_data_list != null)
                    foreach (var item in side_data_list)
                        if (item.rotation.HasValue) return item.rotation.Value;
                return tags != null && tags.rotate != null ? Number(tags.rotate) : fallback;
            }
        }

        sealed class Disposition
        {
            public int attached_pic { get; set; }
            public int @default { get; set; }
        }

        sealed class Matrix { public double? rotation { get; set; } }
        sealed class Tags { public string rotate { get; set; } }

        static double Number(string value)
        {
            double result;
            return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result)
                && !double.IsNaN(result) && !double.IsInfinity(result) ? result : 0;
        }

        public static Media Read(string path, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            path = Path.GetFullPath(path);
            bool image = IsImage(path);
            string fields = "stream=index,codec_type,width,height,sample_aspect_ratio,duration,nb_frames" +
                ":stream_disposition=attached_pic,default:stream_tags=rotate:stream_side_data=rotation:format=duration";
            // JPEG EXIF orientation is attached to decoded frames rather than the stream.
            if (image) fields += ":frame=width,height:frame_side_data=rotation";
            var args = new List<string> { "-of", "json", "-show_entries", fields, "-protocol_whitelist", "file,pipe" };
            if (image) args.AddRange(new[] { "-read_intervals", "%+#2" });
            args.AddRange(new[] { "-i", path });
            var info = new JavaScriptSerializer().Deserialize<ProbeResult>(Cli.Ffprobe(args.ToArray(), token));
            token.ThrowIfCancellationRequested();
            Section video = null;
            bool audio = false;
            foreach (var stream in info.streams ?? new Section[0])
            {
                if (stream.codec_type == "audio") audio = true;
                if (stream.codec_type != "video" || stream.width <= 0 || stream.height <= 0) continue;
                if (stream.disposition != null && stream.disposition.attached_pic != 0) continue;
                if (video == null || (stream.IsDefault && !video.IsDefault)) video = stream;
            }
            if (video == null) throw new InvalidDataException("没有可读取的画面。");

            double rotation = video.GetRotation(0);
            double duration = 0;
            if (image)
            {
                if (info.frames == null || info.frames.Length == 0) throw new InvalidDataException("无法解码图片。");
                if (info.frames.Length > 1 || Number(video.nb_frames) > 1)
                    throw new InvalidDataException("仅支持静态图片，无法处理动图。");
                rotation = info.frames[0].GetRotation(rotation);
            }
            else
            {
                // A longer audio track must not shift the cut point beyond the last visible frame.
                duration = Number(video.duration);
                if (duration <= 0 && info.format != null) duration = Number(info.format.duration);
                if (duration <= 0) throw new InvalidDataException("无法确定视频时长。");
            }

            double aspect = 1;
            string[] ratio = (video.sample_aspect_ratio ?? "").Split(':');
            if (ratio.Length == 2 && Number(ratio[0]) > 0 && Number(ratio[1]) > 0)
                aspect = Number(ratio[0]) / Number(ratio[1]);
            bool swap = Math.Abs(Math.Abs(rotation % 180) - 90) < 1;
            return new Media {
                Path = path, IsImage = image, StreamIndex = video.index, HasAudio = !image && audio,
                Width = swap ? video.height : video.width, Height = swap ? video.width : video.height,
                PixelAspect = swap ? 1 / aspect : aspect, Duration = duration
            };
        }
    }
}
