using System;
using System.Collections.Generic;

namespace GlyphScannerTest;

// Isolate foreground strokes before lattice fitting; retain separate strokes
// in the same local region instead of requiring a connected glyph.
internal static class GlyphIsolation
{
    private sealed class Blob
    {
        internal int X0, Y0, X1, Y1, Count, Id;
        internal bool Border;
        internal int Width => X1-X0+1;
        internal int Height => Y1-Y0+1;
    }

    internal static bool Crop(bool[] mask,int w,int h,out bool[] cropped,out int cw,out int ch,
        bool relief=false,bool expanded=false) =>
        Crop(mask,w,h,out cropped,out cw,out ch,out _,out _,relief,expanded);

    internal static bool Crop(bool[] mask,int w,int h,out bool[] cropped,out int cw,out int ch,
        out int left,out int top,bool relief=false,bool expanded=false)
    {
        cropped=mask;cw=w;ch=h;left=0;top=0;
        var labels = new int[mask.Length];
        var queue = new int[mask.Length];
        var blobs = new List<Blob>();
        for (int i=0;i<mask.Length;i++)
        {
            if (!mask[i] || labels[i]!=0) continue;
            int id=blobs.Count+1, head=0, tail=0;
            var b=new Blob{Id=id,X0=i%w,X1=i%w,Y0=i/w,Y1=i/w};
            queue[tail++]=i; labels[i]=id;
            while(head<tail)
            {
                int j=queue[head++], x=j%w, y=j/w;
                b.Count++;
                b.X0=Math.Min(b.X0,x); b.X1=Math.Max(b.X1,x);
                b.Y0=Math.Min(b.Y0,y); b.Y1=Math.Max(b.Y1,y);
                b.Border |= x==0 || y==0 || x==w-1 || y==h-1;
                for(int yy=Math.Max(0,y-1);yy<=Math.Min(h-1,y+1);yy++)
                for(int xx=Math.Max(0,x-1);xx<=Math.Min(w-1,x+1);xx++)
                {
                    int k=yy*w+xx;
                    if(mask[k] && labels[k]==0){labels[k]=id;queue[tail++]=k;}
                }
            }
            blobs.Add(b);
        }
        Blob seed=null; double best=0;
        foreach(var b in blobs)
        {
            if(b.Border || b.Count<24 || Math.Max(b.Width,b.Height)<20) continue;
            if(relief && ((double)b.Count/(b.Width*b.Height)<.14 ||
                b.X0> w*.65 || b.X1<w*.35 || b.Y0>h*.65 || b.Y1<h*.35)) continue;
            double aspect=(double)Math.Min(b.Width,b.Height)/Math.Max(b.Width,b.Height);
            double dx=(b.X0+b.X1+1.0-w)/w,dy=(b.Y0+b.Y1+1.0-h)/h;
            double score=Math.Sqrt(b.Count)*(.25+.75*aspect)/(1+.65*(dx*dx+dy*dy));
            if(score>best){seed=b;best=score;}
        }
        if(seed==null)return false;
        var keep=new bool[blobs.Count+1]; keep[seed.Id]=true;
        int x0=seed.X0,y0=seed.Y0,x1=seed.X1,y1=seed.Y1;
        int span=Math.Max(seed.Width,seed.Height);
        int gap=Math.Max(3,span/4);
        if(relief && expanded)
        {
            // A recessed word can have separate islands. Follow nearby, aligned
            // pieces transitively instead of dropping everything beyond the first
            // component. Reject rim fragments that overlap and surround a stroke.
            var pending=new Queue<Blob>();
            pending.Enqueue(seed);
            while(pending.Count!=0)
            {
                var other=pending.Dequeue();
                foreach(var b in blobs)
                {
                    if(keep[b.Id]||b.Border||b.Count<Math.Max(8,seed.Count/25)||
                        (double)b.Count/(b.Width*b.Height)<.14)continue;
                    int dx=Math.Max(0,Math.Max(other.X0-b.X1,b.X0-other.X1));
                    int dy=Math.Max(0,Math.Max(other.Y0-b.Y1,b.Y0-other.Y1));
                    int reach=Math.Max(3,Math.Max(Math.Max(span,Math.Max(other.Width,other.Height)),Math.Max(b.Width,b.Height))/4);
                    if(dx==0&&dy==0)
                    {
                        int slack=Math.Max(3,span/8);
                        if(b.X0<other.X0-slack||b.X1>other.X1+slack||
                           b.Y0<other.Y0-slack||b.Y1>other.Y1+slack)continue;
                    }
                    else
                    {
                        int alignX=Math.Min(other.X1,b.X1)-Math.Max(other.X0,b.X0)+1;
                        int alignY=Math.Min(other.Y1,b.Y1)-Math.Max(other.Y0,b.Y0)+1;
                        if(Math.Max(dx,dy)>reach||
                           (alignX<Math.Min(other.Width,b.Width)*.18 &&
                            alignY<Math.Min(other.Height,b.Height)*.18))continue;
                    }
                    // Enclosing scenery does not belong to the foreground cluster.
                    if(b.X0<seed.X0-span*1.45||b.X1>seed.X1+span*1.45||
                       b.Y0<seed.Y0-span*1.45||b.Y1>seed.Y1+span*1.45)continue;
                    keep[b.Id]=true;pending.Enqueue(b);
                    x0=Math.Min(x0,b.X0);y0=Math.Min(y0,b.Y0);
                    x1=Math.Max(x1,b.X1);y1=Math.Max(y1,b.Y1);
                }
            }
        }
        else foreach(var b in blobs)
        {
            if(b.Id==seed.Id||b.Border||b.Count<Math.Max(8,seed.Count/80))continue;
            int dx=Math.Max(0,Math.Max(seed.X0-b.X1,b.X0-seed.X1));
            int dy=Math.Max(0,Math.Max(seed.Y0-b.Y1,b.Y0-seed.Y1));
            if(dx*dx+dy*dy>gap*gap)continue;
            if(relief)
            {
                int slack=Math.Max(3,span/8);
                if(b.Count<seed.Count/25 || (double)b.Count/(b.Width*b.Height)<.14 ||
                    (dx==0 && (b.X0<seed.X0-slack || b.X1>seed.X1+slack)) ||
                    (dy==0 && (b.Y0<seed.Y0-slack || b.Y1>seed.Y1+slack)))continue;
            }
            keep[b.Id]=true;
            x0=Math.Min(x0,b.X0);y0=Math.Min(y0,b.Y0);
            x1=Math.Max(x1,b.X1);y1=Math.Max(y1,b.Y1);
        }
        int side=Math.Max(x1-x0+1,y1-y0+1);
        if(side<21)return false;
        // Keep a proportional blank margin, including when the crop is off-centre.
        int pad=Math.Max(3,(int)Math.Round(side*.10));
        cw=ch=side+2*pad;
        cropped=new bool[cw*ch];
        int ox=pad+(side-(x1-x0+1))/2,oy=pad+(side-(y1-y0+1))/2;
        left=x0-ox;top=y0-oy;
        for(int y=y0;y<=y1;y++)
        for(int x=x0;x<=x1;x++)
            if(keep[labels[y*w+x]])cropped[(y-y0+oy)*cw+x-x0+ox]=true;
        return true;
    }
}

