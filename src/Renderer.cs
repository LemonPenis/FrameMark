using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

namespace FrameMark
{
    internal static class Renderer
    {
        private const int Fps = 30;
        private const int SampleRate = 48000;

        private static string Seconds(double time)
        {
            return time.ToString("0.######", CultureInfo.InvariantCulture);
        }

        private static string Video(int input, Media media)
        {
            return "[" + input + ":" + media.StreamIndex + "]";
        }

        private static void Input(List<string> args, Media media)
        {
            args.AddRange(new[] { "-protocol_whitelist", "file,pipe", "-i", media.Path });
        }

        // Preview and export use the same geometry, after FFmpeg's automatic rotation.
        // Scale based on display aspect, including anamorphic video with non-square pixels.
        private static void Fit(List<string> filters, string input, string label, Media media, int w, int h)
        {
            double aspect = media.Width * media.PixelAspect / media.Height;
            int fw = Math.Max(2, (int)Math.Round(Math.Min(w, h * aspect) / 2) * 2);
            int fh = Math.Max(2, (int)Math.Round(Math.Min(h, w / aspect) / 2) * 2);
            string scale = "scale=" + fw + ":" + fh + ":flags=lanczos,setsar=1,format=yuv420p";
            if (fw == w && fh == h)
            {
                filters.Add(input + scale + "[" + label + "]");
                return;
            }

            // Center-crop only the backdrop. Blur at quarter resolution to bound its cost.
            int cw = Math.Max(1, (int)Math.Round(Math.Min(media.Width, media.Height * (double)w / h / media.PixelAspect)));
            int ch = Math.Max(1, (int)Math.Round(Math.Min(media.Height, media.Width * media.PixelAspect * h / w)));
            filters.Add(input + "split[" + label + "A][" + label + "B]");
            filters.Add("[" + label + "A]" + scale + "[" + label + "Front]");
            filters.Add("[" + label + "B]crop=" + cw + ":" + ch + ":exact=1,scale=" + w / 4 + ":" + h / 4 +
                ",format=yuv420p,gblur=sigma=8:steps=2,scale=" + w + ":" + h + ",setsar=1[" + label + "Back]");
            filters.Add("[" + label + "Back][" + label + "Front]overlay=(W-w)/2:(H-h)/2[" + label + "]");
        }

        public static byte[] Preview(Media media, int width, int height, double seconds, CancellationToken token)
        {
            return Preview(new RenderJob { Source=media, Width=width, Height=height },seconds,token);
        }

        // Return a clean preview and (when an overlay is visible) its composited
        // counterpart side by side. Both see exactly the same decoded frame.
        public static byte[] Preview(RenderJob job, double seconds, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using (var strip = new CaptionStrip(job))
                return Preview(job, seconds, token, strip.Image);
        }

        private static byte[] Preview(RenderJob job, double seconds, CancellationToken token, Media caption)
        {
            var media = job.Source;
            int width = job.Width, height = job.Height;
            if (media.IsImage) { width = media.Width; height = media.Height; }
            var filters = new List<string>();
            if (media.IsImage) filters.Add(Video(0, media) + "format=rgba[scene]");
            else Fit(filters, Video(0, media), "scene", media, width, height);
            double zoom = Math.Min(1, Math.Min(1200.0 / width, 900.0 / height));
            int w = Math.Max(1, (int)Math.Round(width * zoom));
            int h = Math.Max(1, (int)Math.Round(height * zoom));
            string scale = "scale=" + w + ":" + h + ",setsar=1,format=rgba";
            var placements = Array.FindAll(LogoGeometry.All(job), p => p != null);
            if (placements.Length == 0 && caption == null) filters.Add("[scene]"+scale+"[preview]");
            else
            {
                filters.Add("[scene]trim=end_frame=1,setpts=PTS-STARTPTS,split[raw][base]");
                string branded = AddOverlays(filters,job,1,placements,caption);
                filters.Add("[raw]"+scale+"[unmarked]");
                filters.Add(branded+scale+"[composite]");
                filters.Add("[unmarked][composite]hstack=inputs=2[preview]");
            }
            double seek = media.IsImage ? 0 : Math.Max(0, Math.Min(seconds, media.Duration - 0.05));
            for (int attempt = 0; attempt < 3; attempt++)
            {
                var args = new List<string>();
                if (seek > 0) args.AddRange(new[] { "-ss", Seconds(seek) });
                Input(args, media);
                if (placements.Length != 0) Input(args,job.Logo);
                if (caption != null) Input(args,caption);
                args.AddRange(new[] {
                    "-filter_complex_threads", "4", "-filter_complex", string.Join(";", filters),
                    "-map", "[preview]", "-frames:v", "1", "-c:v", "png", "-compression_level", "1", "-f", "image2pipe", "pipe:1"
                });
                byte[] data = Cli.Ffmpeg(args.ToArray(), token);
                if (data.Length != 0) return data;
                // A low-frame-rate video may have no more frames after the requested time.
                if (seek == 0) break;
                seek = attempt == 0 ? Math.Max(0, seek - 0.5) : 0;
            }
            throw new InvalidDataException("无法读取预览帧，请检查素材。");
        }

        // FFmpeg places a 4:2:0 overlay on even coordinates. A transparent leading pixel
        // preserves exact positioning for odd offsets, including negative ones.
        private static string AlignVideo(ref int x, ref int y)
        {
            int dx = x & 1, dy = y & 1;
            if (dx + dy == 0) return "";
            x -= dx;
            y -= dy;
            return "format=yuva444p,pad=iw+" + dx + ":ih+" + dy + ":" + dx + ":" + dy + ":color=black@0";
        }

        private static string Gaussian(double sigma, int steps)
        {
            return ",gblur=sigma=" + sigma.ToString("0.###", CultureInfo.InvariantCulture) + ":steps=" + steps;
        }

        // Add a soft core for the old artwork, even where the new PNG is
        // transparent. This spatial mask is evaluated only on the still logo
        // frame. Coordinates are relative to the clipped local patch, not the UI.
        private static string CoreMask(LogoPlacement p)
        {
            if (p.TargetW == 0) return "";
            double rx = p.TargetW*.5, ry = p.TargetH*.5;
            string px=Seconds(p.TargetX-p.BlurX+rx), py=Seconds(p.TargetY-p.BlurY+ry);
            string dx="abs((X+0.5-("+px+"))/"+Seconds(rx)+")";
            string dy="abs((Y+0.5-("+py+"))/"+Seconds(ry)+")";
            if (p.SoftCorners)
            {
                string rounded="pow(pow("+dx+",3.5)+pow("+dy+",3.5),1/3.5)";
                return ",geq=lum='max(0.35*p(X,Y),255*clip((1.19-"+rounded+")/0.16,0,1))':interpolation=nearest";
            }
            // A square's farthest corners have radius 2^(1/7) ~= 1.104.
            // Keep them inside the core, even after the final softening pass.
            string radius="pow(pow("+dx+",7)+pow("+dy+",7),1/7)";
            return ",geq=lum='max(0.35*p(X,Y),255*clip((1.24-"+radius+")/0.105,0,1))':interpolation=nearest";
        }

        private static string Repair(LogoPlacement p)
        {
            if (p.TargetW < 12 || p.TargetH < 12) return "";
            int rim=Math.Max(2,(int)Math.Round(Math.Min(p.TargetW,p.TargetH)*.025));
            int x=p.TargetX-p.BlurX-rim, y=p.TargetY-p.BlurY-rim;
            int w=p.TargetW+rim*2,h=p.TargetH+rim*2;
            // At the edge of the frame the old icon itself would tint a plain
            // blur. Mirror the local patch across the missing sides, interpolate
            // the icon and its reflection together, then crop back to the ROI.
            int W=p.BlurW,H=p.BlurH;
            int left=x<2 ? x+w+2 : 0, right=x+w+2>W ? W-x+2 : 0;
            int top=y<2 ? y+h+2 : 0, bottom=y+h+2>H ? H-y+2 : 0;
            if (left+right>W || top+bottom>H || left<0 || right<0 || top<0 || bottom<0) return "";
            string extend="", trim="";
            if (left+right+top+bottom>0)
            {
                if ((long)(W+left+right)*(H+top+bottom)>4000000) return "";
                extend=",pad="+(W+left+right)+":"+(H+top+bottom)+":"+left+":"+top+
                    ",fillborders=left="+left+":right="+right+":top="+top+":bottom="+bottom+":mode=mirror";
                trim=",crop="+W+":"+H+":"+left+":"+top+":exact=1";
                if (left>0) { w=2*(left-2); x=2; }
                if (right>0) w=2*(right-2);
                if (top>0) { h=2*(top-2); y=2; }
                if (bottom>0) h=2*(bottom-2);
            }
            if (x<2 || y<2 || w<4 || h<4 || x+w+2>W+left+right || y+h+2>H+top+bottom) return "";
            return ",format=yuv444p"+extend+",delogo=x="+x+":y="+y+":w="+w+":h="+h+trim;
        }

        private static string BlurRegion(List<string> filters, LogoPlacement placement, bool image, string background, int slot)
        {
            int x = placement.BlurX, y = placement.BlurY;
            int w = placement.BlurW, h = placement.BlurH;
            int size = Math.Min(placement.W, placement.H);
            int left = Math.Max(0, placement.X - x), top = Math.Max(0, placement.Y - y);
            int fromX = Math.Max(0, x - placement.X), fromY = Math.Max(0, y - placement.Y);
            int paddedW = Math.Max(placement.W + left, w + fromX);
            int paddedH = Math.Max(placement.H + top, h + fromY);
            // Only the single logo frame enters this chain. Threshold its alpha, widen
            // the silhouette to close small holes, then feather the edge back to zero.
            // The local crop limits work; its corners never define the visible effect.
            filters.Add("[silhouette" + slot + "]pad=" + paddedW + ":" + paddedH + ":" + left + ":" + top +
                ":color=black@0,crop=" + w + ":" + h + ":" + fromX + ":" + fromY + ":exact=1,alphaextract" +
                ",lut='if(gte(val,16),255,0)'" + Gaussian(Math.Max(0.4, size * placement.Spread), 4) +
                ",lut='clip((val-5)*10,0,255)'" + CoreMask(placement) + Gaussian(Math.Max(0.3, Math.Min(size,placement.TargetW==0 ? size : Math.Min(placement.TargetW,placement.TargetH)) * .027), 3) +
                ",lut='clip((val-1)*255/" + (placement.TargetW==0 || placement.SoftCorners ? "253" : "230") + ",0,255)'[feather" + slot + "]");
            string crop = "[piece" + slot + "]crop=" + w + ":" + h + ":" + x + ":" + y + ":exact=1";
            string repair = Repair(placement);
            string blur = Gaussian(Math.Max(1, Math.Min(40, size * (repair=="" ? .16 : .055))), 2);
            string blurred = "[blurred" + slot + "]";
            string split = "[clean" + slot + "][piece" + slot + "]";
            string alpha = "[soft" + slot + "][feather" + slot + "]alphamerge,format=";
            string overlay = "[patch" + slot + "]overlay=" + x + ":" + y + ":format=";
            if (image)
            {
                // Blur premultiplied colors so a transparent pixel does not cause dark fringes.
                // Blend RGB with the feather mask before restoring the source's exact alpha.
                filters.Add(background + "split=3" + split + "[mask" + slot + "]");
                filters.Add("[mask" + slot + "]alphaextract[opacity" + slot + "]");
                filters.Add("[clean" + slot + "]format=rgb24[original" + slot + "]");
                filters.Add(crop + (repair == "" ? ",format=gbrap,premultiply=inplace=1" + blur +
                    ",unpremultiply=inplace=1" : repair + blur) + ",format=rgb24[soft" + slot + "]");
                filters.Add(alpha + "rgba[patch" + slot + "]");
                filters.Add("[original" + slot + "]" + overlay + "rgb,format=rgb24[colors" + slot + "]");
                filters.Add("[colors" + slot + "][opacity" + slot + "]alphamerge,format=rgba" + blurred);
            }
            else
            {
                filters.Add(background + "split" + split);
                filters.Add(crop + repair + blur + "[soft" + slot + "]");
                filters.Add(alpha + "yuva420p[patch" + slot + "]");
                filters.Add("[clean" + slot + "]" + overlay + "yuv420" + blurred);
            }
            return blurred;
        }

        private static string AddLogos(List<string> filters, RenderJob job, int index, LogoPlacement[] placements)
        {
            string scene = "[base]";
            if (placements.Length == 0) return scene;
            bool image = job.Source.IsImage;
            var ink = job.Logo.Ink;
            string crop = ink == null ? "" : ",crop=" + ink.W + ":" + ink.H + ":" + ink.X + ":" + ink.Y + ":exact=1";
            // Decode, trim and premultiply once. Each branch scales the full
            // artwork before clipping, so an edge drag never changes its size.
            string branches = placements.Length == 1 ? "" : ",split=" + placements.Length;
            for (int i = 0; i < placements.Length; i++) branches += "[ink" + i + "]";
            filters.Add(Video(index, job.Logo) + "trim=end_frame=1,setpts=PTS-STARTPTS,format=rgba" + crop +
                ",format=gbrap,premultiply=inplace=1" + branches);
            // Complete every background repair before compositing any sharp
            // foreground. Nearby masks must not blur a neighbouring new mark.
            for (int i = 0; i < placements.Length; i++)
            {
                var p = placements[i];
                bool feather = p.BlurW > 0 && p.BlurH > 0;
                filters.Add("[ink" + i + "]scale=" + p.W + ":" + p.H +
                    ":flags=lanczos,setsar=1,format=gbrap,unpremultiply=inplace=1,format=rgba" +
                    (feather ? ",split[silhouette" + i + "]" : "") + "[mark" + i + "]");
                if (feather) scene = BlurRegion(filters,p,image,scene,i);
            }
            for (int i = 0; i < placements.Length; i++)
            {
                int x = placements[i].X, y = placements[i].Y;
                string mark = "[mark" + i + "]";
                string align = image ? "" : AlignVideo(ref x, ref y);
                if (align.Length > 0)
                {
                    filters.Add(mark + align + "[aligned" + i + "]");
                    mark = "[aligned" + i + "]";
                }
                string next = "[marked" + i + "]";
                filters.Add(scene + mark + "overlay=" + x + ":" + y + ":format=" + (image ? "rgb" : "yuv420") + next);
                scene = next;
            }
            return scene;
        }

        private static string AddOverlays(List<string> filters, RenderJob job, int input,
                                          LogoPlacement[] placements, Media caption)
        {
            string scene = AddLogos(filters, job, input, placements);
            if (caption == null) return scene;
            // All the logos share one input. Repeat the single caption frame over
            // the finished main scene only, before any new ending is appended.
            if (placements.Length != 0) input++;
            filters.Add(scene + Video(input,caption) + "overlay=0:H-h:format=" +
                (job.Source.IsImage ? "rgb" : "yuv420") + "[captioned]");
            return "[captioned]";
        }

        private static long Frames(double duration)
        {
            if (!(duration > 0) || double.IsInfinity(duration)) throw new InvalidDataException("视频有效时长必须大于零。");
            return Math.Max(1L, (long)Math.Round(duration * Fps, MidpointRounding.AwayFromZero));
        }

        private static void Segment(List<string> filters, Media media, int input, string label,
                                    int width, int height, long frames, bool audio)
        {
            string timed = Video(input, media) + "setpts=PTS-STARTPTS,tpad=stop_mode=clone:stop_duration=1," +
                "fps=" + Fps + ",trim=end_frame=" + frames + ",setpts=N/(" + Fps + "*TB),";
            Fit(filters, timed, label, media, width, height);
            if (!audio) return;
            // Integer samples per output frame keep the video cut and audio splice aligned.
            string source = media.HasAudio
                ? "[" + input + ":a:0]aresample=" + SampleRate + ":async=1:first_pts=0,apad"
                : "anullsrc=r=" + SampleRate + ":cl=stereo";
            filters.Add(source + ",aformat=sample_fmts=fltp:sample_rates=" + SampleRate +
                ":channel_layouts=stereo,atrim=end_sample=" + frames * (SampleRate / Fps) +
                ",asetpts=PTS-STARTPTS[" + label + "Audio]");
        }

        public static void Export(RenderJob job, Action<double> progress, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using (var strip = new CaptionStrip(job))
                Export(job, progress, token, strip.Image);
        }

        private static void Export(RenderJob job, Action<double> progress, CancellationToken token, Media caption)
        {
            var source = job.Source;
            var tail = source.IsImage ? null : job.Tail;
            foreach (var media in new[] { source, job.Logo, job.Tail })
                if (media != null && string.Equals(Path.GetFullPath(job.Output), Path.GetFullPath(media.Path), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("输出不能覆盖输入文件。");
            var args = new List<string>();
            var filters = new List<string>();
            long frames = source.IsImage ? 0 : Frames(Math.Min(job.KeepSeconds, source.Duration));
            long extra = tail == null ? 0 : Frames(tail.Duration);
            bool audio = !source.IsImage && (source.HasAudio || (tail != null && tail.HasAudio));
            if (!source.IsImage && job.KeepSeconds < source.Duration)
                args.AddRange(new[] { "-t", Seconds(job.KeepSeconds) });
            Input(args, source);
            if (tail != null) Input(args, tail);
            var placements = Array.FindAll(LogoGeometry.All(job), p => p != null);
            if (placements.Length != 0) Input(args, job.Logo);
            if (caption != null) Input(args, caption);

            int w = source.IsImage ? source.Width : job.Width;
            int h = source.IsImage ? source.Height : job.Height;
            if (source.IsImage) filters.Add(Video(0, source) + "format=rgba[base]");
            else Segment(filters, source, 0, "base", w, h, frames, audio);
            string video = AddOverlays(filters, job, tail == null ? 1 : 2, placements, caption);
            string sound = audio ? "[baseAudio]" : "";
            if (tail != null)
            {
                Segment(filters, tail, 1, "tail", w, h, extra, audio);
                filters.Add(video + sound + "[tail]" + (audio ? "[tailAudio]" : "") +
                    "concat=n=2:v=1:a=" + (audio ? "1[out][sound]" : "0[out]"));
                video = "[out]";
                sound = "[sound]";
            }
            // Multi-input filters can propagate a display matrix from the phone recording,
            // even after FFmpeg already rotated the decoded pixels.
            filters.Add(video + "sidedata=mode=delete:type=DISPLAYMATRIX[final]");
            args.AddRange(new[] { "-filter_complex_threads", "4", "-filter_complex", string.Join(";", filters),
                "-map", "[final]", "-map_metadata", "-1", "-map_chapters", "-1" });
            if (source.IsImage)
            {
                args.AddRange(new[] { "-frames:v", "1", "-update", "1" });
                if (Path.GetExtension(job.Output).Equals(".png", StringComparison.OrdinalIgnoreCase))
                    args.AddRange(new[] { "-c:v", "png", "-pix_fmt", "rgba" });
                else args.AddRange(new[] { "-c:v", "mjpeg", "-pix_fmt", "yuvj444p", "-q:v", "2" });
            }
            else
            {
                args.AddRange(new[] { "-c:v", "libx264", "-preset", "veryfast", "-crf", "18", "-r", Fps.ToString(),
                    "-pix_fmt", "yuv420p", "-movflags", "+faststart", "-nostats", "-stats_period", "0.25", "-progress", "pipe:2" });
                if (audio) args.AddRange(new[] { "-map", sound, "-c:a", "aac", "-b:a", "192k" });
            }
            args.Add(job.Output);
            Cli.Ffmpeg(args.ToArray(), token, delegate(string line) {
                long time;
                if (progress != null && !source.IsImage && line.StartsWith("out_time_us=", StringComparison.Ordinal) &&
                    long.TryParse(line.Substring(12), out time) && time >= 0)
                    progress(Math.Min(0.99, time * (double)Fps / (1000000.0 * (frames + extra))));
            });
            if (!File.Exists(job.Output) || new FileInfo(job.Output).Length == 0)
                throw new IOException("未生成有效输出，请检查源素材。");
            if (progress != null) progress(1);
        }
    }
}
