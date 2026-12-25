using System;
using System.Collections.Generic;
using System.Threading;

namespace FrameMark
{
    // A small colour-layout signature is enough to recognize a repeated logo at other sizes.
    // Descriptors do not contain frame coordinates or filenames.
    internal sealed class MarkPattern
    {
        public double Ratio;
        public byte[] Values;
        public string Name;
        public bool Learned;

        public MarkPattern(string name, double ratio, string data)
        {
            Name = name; Ratio = ratio; Values = Convert.FromBase64String(data);
        }
    }

    internal sealed class MarkMatcher
    {
        const int Cols = 12, Rows = 8;
        const int Count = Cols * Rows;
        readonly int[] table;
        readonly int stride, width, height;
        // Visit informative central cells before any easily occluded corner cells.
        static readonly int[] Order = BuildOrder();
        static int[] BuildOrder()
        {
            int[] order = new int[Count];
            for (int k = 0; k < Count; k++) order[k] = (k*37+29) % Count;
            return order;
        }

        public MarkMatcher(ScanFrame frame)
        {
            width = frame.Width; height = frame.Height;
            stride = (width+1)*3;
            table = new int[(height+1)*stride];
            for (int y=0; y<height; y++)
            for (int x=0; x<width; x++)
            {
                int pos = (y*width+x)*3, n=(y+1)*stride+(x+1)*3;
                for (int c=0;c<3;c++)
                    table[n+c] = frame.Rgb[pos+c] + table[n+c-3] + table[n+c-stride] - table[n+c-3-stride];
            }
        }

        // Spatial pooling with integral sums makes each evaluated cell constant cost.
        sealed class Grid
        {
            public int W,H;
            public readonly int[] A = new int[Count], B = new int[Count], C = new int[Count], D = new int[Count];
            public readonly double[] Unit = new double[Count];
            public readonly int[] Weight = new int[Count];
            public int Total;
            public Grid(int w,int h,int stride,bool useEdges=false)
            {
                W=w; H=h;
                for (int k=0;k<Count;k++)
                {
                    int i=k%Cols,j=k/Cols;
                    int l=(int)Math.Round(i*w/(double)Cols), t=(int)Math.Round(j*h/(double)Rows);
                    int r=(int)Math.Round((i+1)*w/(double)Cols), b=(int)Math.Round((j+1)*h/(double)Rows);
                    A[k]=t*stride+l*3; B[k]=t*stride+r*3; C[k]=b*stride+l*3; D[k]=b*stride+r*3;
                    Unit[k]=1.0/((r-l)*(b-t));
                    int edge=Math.Min(i,Cols-1-i)+Math.Min(j,Rows-1-j);
                    Weight[k]=edge<=2 ? (useEdges ? 3 : 0) : edge<=4 ? 3 : 5;
                    Total+=Weight[k];
                }
            }
        }

        public MarkPattern Learn(int x,int y,int w,int h)
        {
            if (w<Cols || h<Rows || x<0 || y<0 || x+w>width || y+h>height)
                throw new ArgumentException("请在画面内框选清晰的旧标。");
            var grid = new Grid(w,h,stride);
            byte[] parts = new byte[Count*3];
            int min = 255, max = 0;
            for (int i=0;i<Count;i++)
            for (int c=0;c<3;c++)
            {
                int p=y*stride+x*3+c;
                double value = (table[p+grid.D[i]]-table[p+grid.C[i]]-table[p+grid.B[i]]+table[p+grid.A[i]])*grid.Unit[i];
                parts[3*i+c] = (byte)Math.Min(255,Math.Round(value/8)*8);
                if (c==2) {
                    int grey=(parts[3*i]+2*parts[3*i+1]+parts[3*i+2])/4;
                    min=Math.Min(min,grey); max=Math.Max(max,grey);
                }
            }
            if (max-min<36) throw new ArgumentException("所选区域的细节不足，请框住完整的旧 Logo。");
            return new MarkPattern("相似旧标", (double)w/h, Convert.ToBase64String(parts)) { Learned=true };
        }

        double Distance(Grid grid,int x,int y,byte[] want,double cutoff,int skip)
        {
            double sum=0;
            int pos=y*stride+x*3;
            double limit=cutoff*(3*grid.Total)/skip;
            for (int j=0;j<Count;j+=skip)
            {
                int k=Order[j],p=pos;
                if (grid.Weight[k] == 0) continue;
                double unit=grid.Unit[k];
                int a=p+grid.A[k],b=p+grid.B[k],c=p+grid.C[k],d=p+grid.D[k];
                double e0=(table[d]-table[c]-table[b]+table[a])*unit-want[k*3];
                double e1=(table[d+1]-table[c+1]-table[b+1]+table[a+1])*unit-want[k*3+1];
                double e2=(table[d+2]-table[c+2]-table[b+2]+table[a+2])*unit-want[k*3+2];
                sum+=grid.Weight[k]*(Math.Abs(e0)+Math.Abs(e1)+Math.Abs(e2));
                if (sum>limit) return double.MaxValue;
            }
            return sum*skip/(3*grid.Total);
        }

        public LogoHit Match(MarkPattern pattern, CancellationToken token)
        {
            var matches = MatchAll(pattern,token);
            return matches.Count == 0 ? null : matches[0];
        }

        // Keep separate minima for physically distinct occurrences of a pattern.
        // A single threshold set by the best hit would reject the same icon at
        // another scale before it had the chance to be refined.
        sealed class Candidate
        {
            public int X,Y,W,H;
            public double Error;
            public bool Near(int x,int y,int w,int h)
            {
                return Math.Abs(2*(X-x)+W-w) <= Math.Max(W,w) &&
                    Math.Abs(2*(Y-y)+H-h) <= Math.Max(H,h);
            }
        }
        const int SeedLimit = 6;
        static void Consider(List<Candidate> seeds,int x,int y,int w,int h,double error)
        {
            int insert=0;
            while (insert<seeds.Count && seeds[insert].Error<=error)
            {
                if (seeds[insert].Near(x,y,w,h)) return;
                insert++;
            }
            for (int i=seeds.Count-1; i>=insert; i--)
                if (seeds[i].Near(x,y,w,h)) seeds.RemoveAt(i);
            seeds.Insert(insert,new Candidate { X=x,Y=y,W=w,H=h,Error=error });
            if (seeds.Count>SeedLimit) seeds.RemoveAt(SeedLimit);
        }

        public List<LogoHit> MatchAll(MarkPattern pattern, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var want=pattern.Values;
            bool learned=pattern.Learned;
            var seeds=new List<Candidate>(SeedLimit+1);
            double best=42;
            double upper=Math.Min(width*.63,height*.49*pattern.Ratio);
            int min = Math.Max(Cols,Math.Max((int)Math.Ceiling(Rows*pattern.Ratio),Math.Min(width,height)/16));
            for (int w=min;w<=upper;w=Math.Max(w+1,(int)Math.Round(w*(learned ? 1.06 : 1.14))))
            {
                token.ThrowIfCancellationRequested();
                int h=(int)Math.Round(w/pattern.Ratio);
                if (h<Rows || h>height) continue;
                var g=new Grid(w,h,stride,learned);
                int dx=Math.Max(2,w/15), dy=Math.Max(2,h/12);
                if (learned) { dx = Math.Max(2,w/30); dy=Math.Max(2,h/18); }
                for (int y=0;; y=Math.Min(y+dy,height-h))
                {
                    for (int x=0;; x=Math.Min(x+dx,width-w))
                    {
                        if (Distance(g,x,y,want,best+12,4) < best+12)
                        {
                            double distance=Distance(g,x,y,want,best,1);
                            if (distance<best)
                            {
                                Consider(seeds,x,y,w,h,distance);
                                best=seeds.Count<SeedLimit ? 42 : seeds[SeedLimit-1].Error;
                            }
                        }
                        if (x==width-w) break;
                    }
                    if (y==height-h) break;
                }
            }
            var hits = new List<LogoHit>();
            foreach (var seed in seeds)
            {
                token.ThrowIfCancellationRequested();
                var hit=Refine(pattern,seed);
                if (hit!=null) hits.Add(hit);
            }
            hits.Sort((a,b)=>b.Score.CompareTo(a.Score));
            return hits;
        }

        LogoHit Refine(MarkPattern pattern,Candidate seed)
        {
            var want=pattern.Values;
            bool learned=pattern.Learned;
            int x0=seed.X,y0=seed.Y,w0=seed.W,h0=seed.H;
            double best=seed.Error;
            int cx=x0+w0/2,cy=y0+h0/2, radius=Math.Max(2,w0/9);
            int step=Math.Max(1,w0/32);
            for (int pass=0;pass<2;pass++)
            {
                int initial=w0, rangeX=Math.Max(2,initial/15),rangeY=Math.Max(2,h0/12);
                for (int w=Math.Max(Cols,initial-radius);w<=Math.Min(width,initial+radius);w+=step)
                {
                    int h=(int)Math.Round(w/pattern.Ratio);
                    if (h<Rows||h>height) continue;
                    var g=new Grid(w,h,stride,learned);
                    for (int y=Math.Max(0,cy-h/2-rangeY);y<=Math.Min(height-h,cy-h/2+rangeY);y+=step)
                    for (int x=Math.Max(0,cx-w/2-rangeX);x<=Math.Min(width-w,cx-w/2+rangeX);x+=step)
                    {
                        double score=Distance(g,x,y,want,best,1);
                        if (score<best) { best=score; w0=w; h0=h; x0=x; y0=y; }
                    }
                }
                if (step==1) break;
                cx=x0+w0/2; cy=y0+h0/2; radius=step; step=1;
            }
            if (best > (pattern.Name == "SPIN" || pattern.Name == "Double Spin" ? 18 : 21)) return null;
            return new LogoHit { X=(double)x0/width,Y=(double)y0/height,W=(double)w0/width,H=(double)h0/height,
                Score=1-best/100, Method=pattern.Name };
        }
    }
}
