using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;

namespace FrameMark
{
    internal static class MultiFindChecks
    {
        static readonly CancellationToken Token = CancellationToken.None;

        static ScanFrame Frame(int background)
        {
            var pixels=new byte[640*360*3];
            for (int i=0; i<pixels.Length; i++) pixels[i]=(byte)background;
            return new ScanFrame { Width=640, Height=360, Rgb=pixels };
        }

        // Render a test chart of pooled colours, not a branded source image.
        static void Chart(ScanFrame frame, MarkPattern pattern, int left, int top, int width)
        {
            int height=(int)Math.Round(width/pattern.Ratio);
            for (int j=0;j<8;j++)
            for (int i=0;i<12;i++)
            for (int y=(int)Math.Round(j*height/8.0);y<(int)Math.Round((j+1)*height/8.0);y++)
            for (int x=(int)Math.Round(i*width/12.0);x<(int)Math.Round((i+1)*width/12.0);x++)
                Buffer.BlockCopy(pattern.Values,3*(j*12+i),frame.Rgb,3*((top+y)*640+left+x),3);
        }

        static void Badge(ScanFrame frame,int left,int top)
        {
            for (int y=0;y<28;y++)
            for (int x=0;x<76;x++)
            {
                int pos=((top+y)*640+left+x)*3;
                bool light = y<6 || y>=22 || x<5 || x>=71 || x%10>=5;
                frame.Rgb[pos]=(byte)(light ? 225 : 30);
                frame.Rgb[pos+1]=(byte)(light ? 252 : 20);
                frame.Rgb[pos+2]=(byte)(light ? 200 : 40);
            }
        }

        static void Check(bool ok,string label)
        {
            if (!ok) throw new Exception("Multiple logo detection: "+label);
        }

        static void ExpectThree(LogoHit[] hits)
        {
            Check(hits.Length==3,"three distinct marks");
            Check(hits.Any(x=>Math.Abs(x.X*640)<3 && Math.Abs(x.W*640-51)<4),"small flush mark");
            Check(hits.Any(x=>Math.Abs(x.X*640-456)<4 && Math.Abs(x.W*640-102)<6),"larger duplicate");
            Check(hits.Any(x=>Math.Abs(x.X*640-215)<4 && Math.Abs(x.Y*360-235)<4),"another brand");
        }

        public static void Run(string root)
        {
            var frame=Frame(20);
            var frames=new List<ScanFrame> { frame };
            var square=LogoFinder.Known[2];
            Chart(frame,square,0,0,51);
            Chart(frame,square,456,30,102);
            Chart(frame,LogoFinder.Known[0],215,235,91);
            ExpectThree(LogoFinder.MatchAll(frames,null,Token));
            var example=new MarkMatcher(frame).Learn(0,0,51,50);
            var hits=LogoFinder.MatchAll(frames,new[]{example,example},Token);
            ExpectThree(hits);
            Check(hits[0].Method==example.Name, "learned examples take precedence");
            var learned=Frame(20);
            Badge(learned,130,120); Badge(learned,360,290);
            var novel=new MarkMatcher(learned).Learn(130,120,76,28);
            hits=LogoFinder.MatchAll(new List<ScanFrame>{learned},new[]{novel},Token);
            Check(hits.Length==2 && hits.All(h=>h.Method==novel.Name),"learned mark at two locations");
            var unknown=Frame(20);
            Badge(unknown,20,18); Badge(unknown,544,18);
            Check(LogoFinder.MatchAll(new List<ScanFrame>{unknown},null,Token).Length==2,"repeated isolated corners");
            Check(LogoFinder.MatchAll(new List<ScanFrame>{Frame(0)},null,Token).Length==0,"no blank overlays");
            bool cancelled=false;
            try { LogoFinder.MatchAll(frames,null,new CancellationToken(true)); }
            catch (OperationCanceledException) { cancelled=true; }
            Check(cancelled,"cancellation");

            string dir=Directory.CreateDirectory(Path.Combine(root,"多标识别")).FullName;
            string png=Path.Combine(dir,"标记.png"), video=Path.Combine(dir,"短片.mp4");
            using (var image=new Bitmap(640,360))
            {
                for(int y=0; y<360; y++)
                for(int x=0; x<640; x++)
                {
                    int p=(y*640+x)*3;
                    image.SetPixel(x,y,Color.FromArgb(frame.Rgb[p],frame.Rgb[p+1],frame.Rgb[p+2]));
                }
                image.Save(png,ImageFormat.Png);
            }
            ExpectThree(LogoFinder.FindAll(Probe.Read(png,Token),null,Token));
            Cli.Ffmpeg(new[]{"-loop","1","-i",png,"-t","1","-pix_fmt","yuv420p","-c:v","libx264",video},Token);
            ExpectThree(LogoFinder.FindAll(Probe.Read(video,Token),null,Token));
            Chart(frame,square,332,94,51);
            Check(LogoFinder.MatchAll(frames,null,Token).Length==3,"limit automatic marks");
        }
    }
}
