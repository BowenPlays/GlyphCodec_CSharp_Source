using System;
using System.Collections.Generic;
using System.Linq;
namespace GlyphScannerTest;

// Managed raster equivalents of GlyphCodec 1.5.13 decorative_extensions.py.
// Decorations never intentionally alter protected lattice samples.
internal static class GlyphDecorations
{
    private const int Pitch=64, Margin=32, Half=14, Extension=5;
    private static int X(double x)=>(int)Math.Round(Margin+x*Pitch);
    private static bool At(bool[] m,int s,int x,int y)=>x>=0&&y>=0&&x<s&&y<s&&m[y*s+x];
    private static bool[] Protected(int side,IList<WordDecoder.Edge> edges)
    {
        var mask=new bool[side*side];
        foreach(var e in edges)for(int k=0;k<3;k++)
        {
            int x=X(e.X+e.DX*(.34+.16*k)),y=X(e.Y+e.DY*(.34+.16*k));
            for(int j=-5;j<=5;j++)for(int i=-5;i<=5;i++)
                if(i*i+j*j<=25&&x+i>=0&&y+j>=0&&x+i<side&&y+j<side)mask[(y+j)*side+x+i]=true;
        }
        return mask;
    }
    internal static void Apply(bool[] mask,int side,int n,IList<WordDecoder.Edge> edges,int[] chosen)
    {
        if(chosen.Length<3)return;
        var rays=new List<(int X,int Y)>[n*n];
        var rows=new HashSet<int>();
        long signature=0;
        for(int i=0;i<chosen.Length;i++)
        {
            var e=edges[chosen[i]];
            int x=(int)e.X,y=(int)e.Y,dx=(int)e.DX,dy=(int)e.DY;
            int a=y*n+x,b=(y+dy)*n+x+dx;
            if(rays[a]==null)rays[a]=new List<(int,int)>();
            if(rays[b]==null)rays[b]=new List<(int,int)>();
            rays[a].Add((dx,dy));rays[b].Add((-dx,-dy));
            if(dy==0)rows.Add(X(y));
            signature+=(long)(i+1)*(x*17+y*31+(x+dx)*43+(y+dy)*59);
        }
        int added=0;
        // Python sorts lattice coordinates by x then y.
        for(int x=0;x<n&&added<2;x++)for(int y=0;y<n&&added<2;y++)
        {
            var r=rays[y*n+x];if(r==null||r.Count!=2)continue;
            var horizontal=r.FirstOrDefault(v=>v.X!=0&&v.Y==0);
            if(horizontal.X==0||!r.Any(v=>v.X==0&&v.Y!=0))continue;
            int cx=X(x),cy=X(y),end=cx-horizontal.X*(Half+Extension);
            int x0=Math.Min(cx,end),x1=Math.Max(cx,end);bool changed=false;
            if(x0<0||x1>=side||cy-Half<0||cy+Half>=side)continue;
            for(int yy=cy-Half;yy<=cy+Half;yy++)for(int xx=x0;xx<=x1;xx++)
                if(!mask[yy*side+xx])changed=true;
            if(!changed)continue;
            for(int yy=cy-Half;yy<=cy+Half;yy++)for(int xx=x0;xx<=x1;xx++)mask[yy*side+xx]=true;
            added++;
        }
        var protect=Protected(side,edges);
        AddTab(mask,protect,side,rows);
        if(signature%4==0)CutCorner(mask,protect,side);
    }
    private static void AddTab(bool[] m,bool[] protect,int s,HashSet<int> rows)
    {
        var candidates=new List<(int Priority,int Y,int X0,int Y0,int X1,int Y1)>();
        for(int x=1;x<s-1;x++)foreach(int direction in new[]{-1,1})
        {
            int y=1;
            while(y<s-1)
            {
                if(!At(m,s,x,y)||At(m,s,x+direction,y)){y++;continue;}
                int low=y;while(y<s-1&&At(m,s,x,y)&&!At(m,s,x+direction,y))y++;
                int high=y-1;
                if(high-low<4*Half)continue;
                int mid=(low+high)/2;
                var ys=rows.Where(r=>r>=low+2*Half&&r<=high-2*Half).OrderBy(r=>Math.Abs(r-mid)).ThenBy(r=>r).ToList();
                if(!ys.Contains(mid))ys.Add(mid);
                foreach(int cy in ys)
                {
                    int x0=Math.Min(x,x+direction*Extension),x1=Math.Max(x,x+direction*Extension);
                    int y0=cy-Half,y1=cy+Half;
                    if(x0<1||x1>=s-1||y0<1||y1>=s-1)continue;
                    bool valid=true;
                    for(int yy=y0-1;yy<=y1+1&&valid;yy++)
                    for(int d=1;d<=Extension+1;d++)if(At(m,s,x+direction*d,yy)){valid=false;break;}
                    for(int yy=y0;yy<=y1&&valid;yy++)
                    {
                        if(!At(m,s,x-direction,yy)){valid=false;break;}
                        for(int xx=x0;xx<=x1;xx++)if(protect[yy*s+xx]){valid=false;break;}
                    }
                    if(!valid)continue;
                    candidates.Add((rows.Contains(cy)?0:1,cy,x0,y0,x1,y1));break;
                }
            }
        }
        if(candidates.Count==0)return;
        var a=candidates.OrderBy(c=>c.Priority).ThenBy(c=>c.Y).ThenBy(c=>c.X0).ThenBy(c=>c.Y0).ThenBy(c=>c.X1).First();
        for(int y=a.Y0;y<=a.Y1;y++)for(int x=a.X0;x<=a.X1;x++)m[y*s+x]=true;
    }
    private static void CutCorner(bool[] m,bool[] protect,int s)
    {
        const int amount=7, minLength=35;
        // Exposed convex square corner, with two long orthogonal boundary runs.
        for(int y=1;y<s-1;y++)for(int x=1;x<s-1;x++)
        {
            if(!At(m,s,x,y))continue;
            foreach(int dx in new[]{-1,1})foreach(int dy in new[]{-1,1})
            {
                if(At(m,s,x-dx,y)||At(m,s,x,y-dy))continue;
                bool valid=true;
                for(int k=0;k<=minLength;k++)
                    if(!At(m,s,x+dx*k,y)||At(m,s,x+dx*k,y-dy)||
                       !At(m,s,x,y+dy*k)||At(m,s,x-dx,y+dy*k)){valid=false;break;}
                if(!valid)continue;
                for(int j=0;j<=amount&&valid;j++)for(int i=0;i+j<=amount;i++)
                {
                    int xx=x+dx*i,yy=y+dy*j;
                    if(!At(m,s,xx,yy)||protect[yy*s+xx]){valid=false;break;}
                }
                if(!valid)continue;
                for(int j=0;j<=amount;j++)for(int i=0;i+j<=amount;i++)m[(y+dy*j)*s+x+dx*i]=false;
                return;
            }
        }
    }
}
