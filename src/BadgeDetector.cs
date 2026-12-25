using System;
using System.Collections.Generic;
using System.Threading;

namespace FrameMark
{
    // Finds candidate badges without knowing the brand. Motion isolation is stronger
    // evidence than any still-image cue, so ambiguous pictures can return no hit.
    internal static class BadgeDetector
    {
        enum Cue { Motion, Isolated, Texture }

        sealed class Tile
        {
            public int Pixels, Fixed, Sharp, FixedSharp, Detail, Hue;
            public int X0 = int.MaxValue, Y0 = int.MaxValue, X1, Y1;
            public void Edge(int x, int y)
            {
                X0 = Math.Min(X0,x); Y0 = Math.Min(Y0,y);
                X1 = Math.Max(X1,x+1); Y1 = Math.Max(Y1,y+1);
            }

            public void Add(Tile t)
            {
                Pixels += t.Pixels; Fixed += t.Fixed; Sharp += t.Sharp;
                Detail += t.Detail; Hue += t.Hue;
            }
        }

        static int Delta(byte[] rgb, int i, int j)
        {
            return Math.Abs(rgb[i] - rgb[j]) + Math.Abs(rgb[i+1] - rgb[j+1]) + Math.Abs(rgb[i+2] - rgb[j+2]);
        }

        static int Span(int a, int b, int c)
        {
            return Math.Max(a,Math.Max(b,c)) - Math.Min(a,Math.Min(b,c));
        }

        static bool ColorEdge(byte[] rgb, int i, int j)
        {
            return Span(rgb[j],rgb[j+1],rgb[j+2]) >= 68 &&
                Span(rgb[i]-rgb[j],rgb[i+1]-rgb[j+1],rgb[i+2]-rgb[j+2]) >= 140;
        }

        static bool Stable(List<ScanFrame> frames, int pos)
        {
            int spread = 0;
            for (int c = pos; c < pos+3; c++)
            {
                int low = 255, high = 0;
                for (int k = 0; k < frames.Count; k++)
                {
                    int value = frames[k].Rgb[c];
                    low = Math.Min(low,value); high = Math.Max(high,value);
                }
                spread += high - low;
            }
            return spread <= 54;
        }

        public static LogoHit Find(List<ScanFrame> frames, CancellationToken token)
        {
            return Detect(frames,token,null,null);
        }

        // With no template, similar confidence alone is not enough to add
        // another overlay. Require a matching patch in another corner or two
        // stable badges isolated from a moving background.
        static bool Similar(ScanFrame frame, LogoHit a, LogoHit b)
        {
            double ratio = (a.W*b.H)/(a.H*b.W);
            if (ratio < .85 || ratio > 1.18 || LogoFinder.Overlap(a,b)) return false;
            if (Math.Abs(a.X-b.X)<.42 && Math.Abs(a.Y-b.Y)<.42) return false;
            int difference=0;
            for (int y=0;y<8;y++)
            for (int x=0;x<12;x++)
            {
                double u=(x+.5)/12, v=(y+.5)/8;
                int ia=(int)((a.X+a.W*u)*frame.Width)+(int)((a.Y+a.H*v)*frame.Height)*frame.Width;
                int ib=(int)((b.X+b.W*u)*frame.Width)+(int)((b.Y+b.H*v)*frame.Height)*frame.Width;
                difference+=Delta(frame.Rgb,ia*3,ib*3);
            }
            return difference <= 12*8*3*15;
        }

        internal static LogoHit[] FindAll(List<ScanFrame> frames, CancellationToken token)
        {
            var corners = new List<LogoHit>();
            var stationary = new List<LogoHit>();
            var single = Detect(frames,token,corners,stationary);
            var hits = new List<LogoHit>();
            if (single!=null) hits.Add(single);
            corners.Sort((a,b)=>b.Score.CompareTo(a.Score));
            foreach (var hit in corners)
            {
                if (hits.Exists(prev=>LogoFinder.Overlap(prev,hit))) continue;
                if (!stationary.Contains(hit) && !corners.Exists(other=>Similar(frames[0],hit,other))) continue;
                hits.Add(hit);
                if (hits.Count==3) break;
            }
            return hits.ToArray();
        }

        static LogoHit Detect(List<ScanFrame> frames, CancellationToken token, List<LogoHit> corners, List<LogoHit> stationary)
        {
            token.ThrowIfCancellationRequested();
            if (frames == null || frames.Count == 0) return null;
            int w = frames[0].Width, h = frames[0].Height;
            if (w < 64 || h < 64) return null;
            // Four-pixel cells at the scanner's 640 px working resolution.
            int block = Math.Max(2,(Math.Max(w,h)+80)/160);
            int cols = (w+block-1)/block, rows = (h+block-1)/block;
            var tiles = new Tile[rows*cols];
            for (int i = 0; i < tiles.Length; i++) tiles[i] = new Tile();
            byte[] rgb = frames[0].Rgb;
            int stride = 3*w;
            for (int y = 1; y < h-1; y++)
            {
                token.ThrowIfCancellationRequested();
                if (y > h*.37 && y < h*.63) continue;
                for (int x = 1; x < w-1; x++)
                {
                    var tile = tiles[x/block + y/block*cols];
                    int p = y*stride + x*3;
                    tile.Pixels++;
                    bool steady = frames.Count > 1 && Stable(frames,p);
                    if (steady) tile.Fixed++;
                    int difference = Math.Max(Delta(rgb,p-3,p+3),Delta(rgb,p-stride,p+stride));
                    if (difference >= 195)
                    {
                        tile.Sharp++;
                        tile.Edge(x,y);
                        if (steady) tile.FixedSharp++;
                    }
                    tile.Detail += Math.Max(Delta(rgb,p,p+3),Delta(rgb,p,p+stride));
                    if (x < w-3 && y < h-3 && Span(rgb[p],rgb[p+1],rgb[p+2]) >= 68 &&
                        (ColorEdge(rgb,p,p+9) || ColorEdge(rgb,p,p+stride*3))) tile.Hue++;
                }
            }

            LogoHit best = null;
            double competingScore = 0;
            foreach (Cue cue in new[] { Cue.Motion, Cue.Isolated, Cue.Texture })
            {
                if (cue == Cue.Motion && frames.Count < 2) continue;
                bool[] map = new bool[tiles.Length];
                for (int i = 0; i < tiles.Length; i++)
                {
                    var t = tiles[i];
                    map[i] = t.Pixels > 0 && (cue == Cue.Motion ?
                        t.Fixed*2 >= t.Pixels && t.FixedSharp > 0 :
                        cue == Cue.Isolated ? t.Sharp > 0 :
                        t.Hue * 16 >= t.Pixels * 5 && t.Sharp > 0);
                }

                // Group adjacent tiles, bridging the gaps between individual letters.
                var members = new List<int>();
                for (int i = 0; i < tiles.Length; i++)
                {
                    if (!map[i]) continue;
                    token.ThrowIfCancellationRequested();
                    members.Clear();
                    members.Add(i);
                    map[i] = false;
                    int left = w, top = h, right = 0, bottom = 0;
                    for (int next = 0; next < members.Count; next++)
                    {
                        int pos = members[next], cx = pos%cols, cy = pos/cols;
                        var t = tiles[pos];
                        left = Math.Min(left,t.X0); top = Math.Min(top,t.Y0);
                        right = Math.Max(right,t.X1); bottom = Math.Max(bottom,t.Y1);
                        int reach = cue == Cue.Texture ? 1 : 2;
                        for (int y = Math.Max(0,cy-reach); y <= Math.Min(rows-1,cy+reach); y++)
                        for (int x = Math.Max(0,cx-reach); x <= Math.Min(cols-1,cx+reach); x++)
                        {
                            int n = y*cols+x;
                            if (!map[n]) continue;
                            members.Add(n); map[n] = false;
                        }
                    }
                    int width = right-left, height = bottom-top;
                    double dx = Math.Min(left,w-right)/(double)w, dy = Math.Min(top,h-bottom)/(double)h;
                    if (dx > .18 || dy > .21 || width < .055*w || width > .31*w ||
                        height < .02*h || height > .17*h || width < height*.7 || width > height*5.5) continue;
                    var inside = new Tile();
                    var outside = new Tile();
                    int x0 = left/block, x1 = (right-1)/block, y0 = top/block, y1 = (bottom-1)/block;
                    for (int y = Math.Max(0,y0-3); y <= Math.Min(rows-1,y1+3); y++)
                    for (int x = Math.Max(0,x0-3); x <= Math.Min(cols-1,x1+3); x++)
                    {
                        bool inner = x >= x0 && x <= x1 && y >= y0 && y <= y1;
                        (inner ? inside : outside).Add(tiles[y*cols+x]);
                    }
                    double count = inside.Pixels, outer = outside.Pixels;
                    if (outer == 0 || count == 0) continue;
                    double stable = inside.Fixed/count, nearby = outside.Fixed/outer;
                    double edges = inside.Sharp/count, ring = outside.Sharp/outer;
                    double energy = inside.Detail/count, around = outside.Detail/outer;
                    double hue = inside.Hue/count, ambient = outside.Hue/outer;
                    // Measure the candidate against its surrounding ring. A stationary
                    // scoreboard on a stationary interface is not a motion-isolated mark.
                    double score;
                    int pad = 0;
                    if (cue == Cue.Motion)
                    {
                        if (stable < .28 || stable-nearby < .22 || edges < .09 || energy < 45) continue;
                        score = .80 + .12*(stable-nearby) + .08*edges;
                        pad = block/2;
                    }
                    else
                    {
                        // Do not promote a single-frame detail from a moving scene.
                        if (frames.Count > 1 && stable < .70) continue;
                        if (cue == Cue.Isolated)
                        {
                            if (dx*w < 2 || dy*h < 2 || ring > .045 || edges < .17 ||
                                energy < 55 || energy < 3.2*around || width < w*.065) continue;
                            score = .66 + .14*edges + .06*(1-ring/.045);
                        }
                        else
                        {
                            // Dense changes between saturated colours can reveal an
                            // outlined brand on top of another bright, static graphic.
                            if (hue < .17 || hue < 5*ambient || edges < .31 ||
                                energy < 100 || energy < 1.3*around) continue;
                            score = .69 + .16*(hue-ambient) + .10*edges;
                            pad = block;
                        }
                    }
                    score -= .15*(dx+dy);
                    left = Math.Max(0,left-pad); right = Math.Min(w,right+pad);
                    top = Math.Max(0,top-pad); bottom = Math.Min(h,bottom+pad);
                    var hit = new LogoHit {
                        X = (double)left/w, Y = (double)top/h, W = (double)(right-left)/w, H = (double)(bottom-top)/h,
                        Score = score, Method = frames.Count > 1 ? "多帧定位" : "图像定位"
                    };
                    if (corners!=null)
                    {
                        corners.Add(hit);
                        if (cue==Cue.Motion && stable-nearby>=.38 && edges>=.14 && score>=.84)
                            stationary.Add(hit);
                    }
                    if (best != null && (best.X+best.W < hit.X || hit.X+hit.W < best.X ||
                        best.Y+best.H < hit.Y || hit.Y+hit.H < best.Y))
                        competingScore = Math.Max(competingScore,Math.Min(best.Score,score));
                    if (best == null || score > best.Score) best = hit;
                }
            }
            return best != null && best.Score > competingScore + .04 ? best : null;
        }
    }
}
