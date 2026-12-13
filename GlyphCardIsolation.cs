using System;
namespace GlyphScannerTest;

// A dark test card has its own background, independent of the bright scenery
// around it. Find the enclosed card before choosing foreground polarity.
internal static class GlyphCardIsolation
{
    internal static bool TryCrop(bool[] bright,int w,int h,out bool[] mask,out int cw,out int ch) =>
        TryCrop(bright,w,h,out mask,out cw,out ch,out _,out _);

    internal static bool TryCrop(bool[] bright,int w,int h,out bool[] mask,out int cw,out int ch,
        out int frameLeft,out int frameTop)
    {
        mask=bright;cw=w;ch=h;frameLeft=0;frameTop=0;
        var visited = new bool[bright.Length];
        var queue = new int[bright.Length];
        double best = 0;
        int bx=0, by=0, bw=0, bh=0;
        for (int i=0; i<bright.Length; i++)
        {
            if (bright[i] || visited[i]) continue;
            int head=0, tail=0, x0=w, y0=h, x1=-1, y1=-1;
            bool border=false;
            queue[tail++]=i; visited[i]=true;
            while(head<tail)
            {
                int j=queue[head++], x=j%w, y=j/w;
                x0=Math.Min(x0,x); y0=Math.Min(y0,y);
                x1=Math.Max(x1,x); y1=Math.Max(y1,y);
                border |= x==0 || y==0 || x==w-1 || y==h-1;
                for(int yy=Math.Max(0,y-1);yy<=Math.Min(h-1,y+1);yy++)
                for(int xx=Math.Max(0,x-1);xx<=Math.Min(w-1,x+1);xx++)
                {
                    int k=yy*w+xx;
                    if(!bright[k]&&!visited[k]) { visited[k]=true; queue[tail++]=k; }
                }
            }
            int width=x1-x0+1, height=y1-y0+1;
            if(border || width<40 || height<40)continue;
            double aspect=(double)Math.Min(width,height)/Math.Max(width,height);
            double fill=(double)tail/(width*height);
            if(aspect<.75 || fill<.35 || fill>.92)continue;
            // Require a dark rectangular rim on all four sides, rather than
            // treating a closed hole inside a glyph as a card.
            int top=0,bottom=0,left=0,right=0;
            int band=Math.Max(2,(int)Math.Ceiling(Math.Min(width,height)*.10));
            for(int x=x0;x<=x1;x++)
            {
                bool t=false,b=false;
                for(int d=0;d<band;d++){t|=!bright[(y0+d)*w+x];b|=!bright[(y1-d)*w+x];}
                if(t)top++;if(b)bottom++;
            }
            for(int y=y0;y<=y1;y++)
            {
                bool l=false,r=false;
                for(int d=0;d<band;d++){l|=!bright[y*w+x0+d];r|=!bright[y*w+x1-d];}
                if(l)left++;if(r)right++;
            }
            if(top<width*.65||bottom<width*.65||left<height*.65||right<height*.65)continue;
            double dx=(x0+x1+1.0-w)/w,dy=(y0+y1+1.0-h)/h;
            double score=width*height*aspect/(1+4*(dx*dx+dy*dy));
            if(score>best){best=score;bx=x0;by=y0;bw=width;bh=height;}
        }
        if(best==0)return false;
        // Preserve the bounding rim: GlyphIsolation rejects bright scenery
        // touching the crop boundary, including perspective-slanted edges.
        int pad=0;
        cw=bw;ch=bh;frameLeft=bx+pad;frameTop=by+pad;
        mask=new bool[cw*ch];
        for(int y=0;y<ch;y++)
            Array.Copy(bright,(by+pad+y)*w+bx+pad,mask,y*cw,cw);
        return true;
    }
}

