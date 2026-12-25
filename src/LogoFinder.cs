using System;
using System.Collections.Generic;
using System.Threading;

namespace FrameMark
{
    internal static class LogoFinder
    {
        // 12-by-8 quantized cell averages from recurring badges. We search
        // the full frame at multiple scales, independently of any filename or corner.
        public static readonly MarkPattern[] Known = {
            new MarkPattern("LAVA", 1.7843137254902, "CAgIwCgoUDAomDAwqFhIwHhgwIho0Eg4eGBguAgIqBAQKCgoAAAAUEBAwJBIkHBoyJBg2JA48Kgw6KAowHhY6KhQSDg4CAgIAAAAaEA46KAYqHiAwJBQ6KgY2Igw2JgouIBw+MAQaEgwGAAAaGhQWJjA6Lgw6LA42KAo2KhAwHhgwIhw4Kgo6LAomJiQcHBYgIhYaNjgoGCAiHioiHjAiKDQiKjYgLDYiIC4mHCQeKC4mJhoKDgYuNBIgKCwMKjgSIDIWJDYOJjQMJDQQLDYYICwgHhYIBggCAgIUIgYQGCIOJDYKIDQSGjAYFC4YHDIOIjQUHCoOGiIkMDYAAAAGDAQaIg4eIhIcGhIoJBwmJh4UDhAaHBIaJAwMFhoqNjw"),
            new MarkPattern("SPIN", 2.14285714285714, "EAgQIBggmIBYkIBY0MBw4Mhg4Mho6MBo0LBo2LBgsJgwyLhoEAgQSDAw8NhA8Jh44Lhg6Mhg+MhQ2KBg+OBo6LhosJhIYEgYEAgQWEgw6LBo+NhI4Lh48Lhg4Khg4Jh48NhY4MBgsJBIUDAQQDgY6Ngo+MBg6KBQ6IB4oEBgyIhg4IBw4JBw6LhQ4NAoiGA4MCgYuIgg2GhQ0Gh40HCA2Ghw2GBw4HCA6ICQ0GhIyKAwcEgoqJgo2MggoFhY2HB40Ehg0Fho0ICAyGBw2FhwyIBI8OggoIAwuKgY4KAo0IhIqIBoqIho0LCAuJhoyKCAsIhg0IA46MAwuJAgMCAQqGAg0IAwiGgoqHhIwJhQwJBgsJBQuIg42Ig4uHAgcDgQ"),
            new MarkPattern("SLOTS", 1.01960784313725, "aFhIoIgwmHBQgFAoaEAgWDAQaDAYeDgYeFgwoIBQqJgwYGA4sKBIYEhYcFBIUBAIeCgIoFgYoGAQgBgIWBAAaDAQgEhA0LhQsIAw2MBgkHhIUBAAoEAg6Mhg4Lhg6IgwqBAIaBAIcFBAyKA4sJh44MjAiLjAeJCIyIhA4MBowJhgyJBAqHhIeHB4WICYyLBYoIBYaHCIkCAwmJiIuHhAoHhgqGA42Hg4uKCAiKCw0NDQ2NDAoHBAUIiYmKCAoEBYmDhosFhgsFhoyIBguEg4uFBIwKiY0LiIqIBIqJhYyLBQ2LhQsIhIwLBYwKhIyKBIkGAw0LBQqJBQyLBYWFBAmJBAqJhwiHBIkHhYmHhokGhgmHBAiFAouKBwqKhYaGA4"),
            new MarkPattern("Double Spin", 1.375, "ODAYSDAYQDAYQDAYAAAAAAAAAAAAAAAASDgYEBAIODAYAAgAcHBYaGBACAgIcGhIMDAgGBgQMDAgQEAocGhIcGBAODggICgYKBgIaFA4EBAIcFg4UDgocFgwcFAwcFgwYEgoaFAwYEgoMCgYQDAYUEAgWEgoCAgAMCgYOCgYGBAIEBAIEBAIGBgIGBgICAgAAAAAAAAAAAAASEAgGBgIYEgoEBAIAAAAIBgQAAAAAAgAAAgAAAAAAAAAAAAAUEgweHBQMCggWFA4WFBAWFhAcGhIKCggAAgAAAAAAAAAQDAYKCAYGBAIeFgwaEgoaEgocFAwWEAgGBAIAAAAAAAAAAAACAgAQDAYODAYYEgoCAAAAAAAAAAAAAAAAAAAAAAA"),
            new MarkPattern("LAVA", 1.75, "AAAAAAAAAAAAAAAAAAAAQDggUEAoCAgAAAAAAAAAAAAAAAAAAAAAEAgIUDggOCggsIBQwIhg2JhQ0JhIeFA4aFAwEAgQAAAAAAAAUCgo8KggiHCQsIhg6KgY4Igo6KAQsGBo+LgIWDgoAAAAQDgggIiY6LAY6LhA4Lg4+NBA0IhY4LBQ2KhY+LAQwJhgUEgwkLCYYMjo0JAwyHBAqFhQoGhgmHiQoIiQsGhYwIBAqKCYeMCwUEAgiLCgkJDIUKDYcJDYgKjgaLDoUMDocLjocIDIkJiYYFgwAAAAEAgAWGiQOLjoMJDYMIjIOHDIUHDIQJDQWJDQGBgIAAAAAAAAAAAASDBoWFCgYFCQeGCgeHCggFiQYEiYWEiAAAAAAAAA"),
            new MarkPattern("SPIN", 1.88135593220339, "gHiIsJh40Lhg0LBo8NBg6Mhg+NBI4Lhw2Lhw4MBwsKigqJiIsLCw+NhA+MBI4Iho8MBA+MhY8Mgw2KBg+NBA6MBgoKCYiIB4yMB46KBg+MBQ6KBI8NBg0GBw8NBA8Khw+LhI6LhosKBoODhQ8Ngg8KBA+Lhg2Fhw2IBgwJCY4IBQ4Hho6IBo8Jg46NAgSEBI2LBA2IAw6DhA4HBw6HBw6Ghw6HBw6Fhg6GBo2HhA0Kg4UEhQ+OAY0KBw4Ghw4IiI4HBw4JiQ4IiI4ICA4HBw2JBg+OAQuKAw6JAY2IAg2Lhw2MB42MCI6NBw0MCQ2MB42LBo2Hgg6JgQYFBAkHhowHgwsJBwqJiIuJCIsKCIuJCIqJiQuJBowIAwkHhgiIhg"),
        };

        public static LogoHit Find(Media media, MarkPattern[] examples, CancellationToken token)
        {
            var frames = LogoScanner.Read(media,token);
            var result = Match(frames,examples,token);
            return result ?? BadgeDetector.Find(frames,token);
        }

        public static LogoHit[] FindAll(Media media, MarkPattern[] examples, CancellationToken token)
        {
            return MatchAll(LogoScanner.Read(media,token),examples,token);
        }

        // Alternate templates and scales can match the same area. Suppress
        // nested or overlapping detections without merging nearby icons.
        internal static bool Overlap(LogoHit a, LogoHit b)
        {
            double w=Math.Min(a.X+a.W,b.X+b.W)-Math.Max(a.X,b.X);
            double h=Math.Min(a.Y+a.H,b.Y+b.H)-Math.Max(a.Y,b.Y);
            return w>0 && h>0 && w*h >= .35*Math.Min(a.W*a.H,b.W*b.H);
        }

        public static LogoHit Match(List<ScanFrame> frames, MarkPattern[] examples, CancellationToken token)
        {
            var hits = Templates(frames,examples,token);
            return hits.Length == 0 ? null : hits[0];
        }

        public static LogoHit[] MatchAll(List<ScanFrame> frames, MarkPattern[] examples, CancellationToken token)
        {
            var matches = Templates(frames,examples,token);
            // Once a known pattern is located, don't let unrelated payment
            // buttons or game controls compete with those explicit matches.
            return matches.Length>0 ? matches : BadgeDetector.FindAll(frames,token);
        }

        static LogoHit[] Templates(List<ScanFrame> frames, MarkPattern[] examples, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var results=new List<LogoHit>(3);
            if (frames == null || frames.Count == 0) return results.ToArray();
            // Skip blank fades or slates before choosing the frame for full-frame matching.
            ScanFrame candidate = null;
            foreach (var frame in frames)
            {
                int low = 255, high = 0;
                for (int i=0; i+2<frame.Rgb.Length; i+=21)
                {
                    int value = (frame.Rgb[i]+frame.Rgb[i+1]*2+frame.Rgb[i+2])/4;
                    low = Math.Min(low,value);
                    high = Math.Max(high,value);
                    if (high-low>=42) break;
                }
                if (high-low>=42) { candidate=frame; break; }
            }
            if (candidate == null) return results.ToArray();
            var first = new MarkMatcher(candidate);
            // Prefer the user's examples for overlapping detections, but keep
            // searching for known badges elsewhere in the same frame.
            foreach (var group in new[] { examples, Known })
            {
                if (group == null) continue;
                var candidates=new List<LogoHit>();
                foreach (var pattern in group)
                    candidates.AddRange(first.MatchAll(pattern,token));
                candidates.Sort((a,b)=>b.Score.CompareTo(a.Score));
                foreach (var hit in candidates)
                {
                    if (results.Exists(previous=>Overlap(previous,hit))) continue;
                    results.Add(hit);
                    if (results.Count == 3) return results.ToArray();
                }
            }
            return results.ToArray();
        }
    }
}
