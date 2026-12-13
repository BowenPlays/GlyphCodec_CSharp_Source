using System;
using System.Collections.Generic;
namespace GlyphScannerTest;

// Trace eight-connected raster contours and apply the reference short-step
// junction correction in both directions. Hole boundaries are retained.
internal static class GlyphJunctions
{
    private static readonly int[] DX={1,1,0,-1,-1,-1,0,1}, DY={0,1,1,1,0,-1,-1,-1};
    private struct Point
    {
        internal int X,Y;
        internal Point(int x,int y){X=x;Y=y;}
        public static Point operator -(Point a,Point b)=>new Point(a.X-b.X,a.Y-b.Y);
        public static Point operator +(Point a,Point b)=>new Point(a.X+b.X,a.Y+b.Y);
        public static Point operator *(Point a,int k)=>new Point(a.X*k,a.Y*k);
    }
    private static int Length(Point p)=>Math.Max(Math.Abs(p.X),Math.Abs(p.Y));
    private static int Dot(Point a,Point b)=>a.X*b.X+a.Y*b.Y;
    private static Point Sign(Point a)=>new Point(Math.Sign(a.X),Math.Sign(a.Y));
    private static bool Axis(Point a)=>a.X==0||a.Y==0;
    private static bool Same(Point a,Point b)=>a.X==b.X&&a.Y==b.Y;
    private static bool At(bool[] m,int s,int x,int y)=>x>=0&&y>=0&&x<s&&y<s&&m[y*s+x];
    private static bool Lengthen(List<Point> points)
    {
        bool changed=false;int count=points.Count;
        for(int i=0;i<count;i++)
        {
            Point a=points[(i+count-1)%count],b=points[i],c=points[(i+1)%count],d=points[(i+2)%count];
            Point before=b-a,step=c-b,after=d-c;int length=Length(step);
            if(length<=0||length>=28||!Axis(step)||!Axis(before)||after.X==0||
               Math.Abs(after.X)!=Math.Abs(after.Y)||Dot(before,step)!=0||Dot(step,after)<=0)continue;
            int ext=28-length;
            if(Length(before)<=ext||Length(after)<=ext)continue;
            points[i]=b-Sign(before)*ext;points[(i+1)%count]=c+Sign(after)*ext;changed=true;
        }
        return changed;
    }
    internal static void Apply(bool[] mask,int side)
    {
        // Boundary tracing with an oriented background neighbour. Each
        // directed boundary edge is visited once, including hole borders.
        var visited=new byte[mask.Length];
        var changes=new List<(List<Point> Before,List<Point> After)>();
        for(int y=1;y<side-1;y++)for(int x=1;x<side-1;x++)
        {
            if(!mask[y*side+x])continue;
            foreach(int startDir in new[]{0,4})
            {
                if(At(mask,side,x+DX[startDir],y+DY[startDir])||
                   (visited[y*side+x]&(1<<startDir))!=0)continue;
                var contour=new List<Point>();
                int cx=x,cy=y,back=startDir;
                bool closed=false;
                for(int steps=0;steps<mask.Length*2;steps++)
                {
                    int index=cy*side+cx;
                    if((visited[index]&(1<<back))!=0)
                    {closed=cx==x&&cy==y&&back==startDir;break;}
                    visited[index]|=(byte)(1<<back);
                    contour.Add(new Point(cx,cy));
                    int found=-1;
                    for(int j=1;j<=8;j++)
                    {
                        int dir=(back+j)%8;
                        if(At(mask,side,cx+DX[dir],cy+DY[dir])){found=dir;break;}
                        visited[index]|=(byte)(1<<dir);
                    }
                    if(found<0)break;
                    int prev=(found+7)%8;
                    int nx=cx+DX[found],ny=cy+DY[found];
                    int bx=cx+DX[prev]-nx,by=cy+DY[prev]-ny;
                    back=0;while(back<8&&(DX[back]!=bx||DY[back]!=by))back++;
                    if(back==8)break;
                    cx=nx;cy=ny;
                }
                if(!closed||contour.Count<4)continue;
                var simple=new List<Point>();
                for(int i=0;i<contour.Count;i++)
                {
                    var a=Sign(contour[i]-contour[(i+contour.Count-1)%contour.Count]);
                    var b=Sign(contour[(i+1)%contour.Count]-contour[i]);
                    if(!Same(a,b))simple.Add(contour[i]);
                }
                if(simple.Count<4)continue;
                var corrected=new List<Point>(simple);
                bool changed=Lengthen(corrected);
                corrected.Reverse();changed|=Lengthen(corrected);corrected.Reverse();
                if(changed)changes.Add((simple,corrected));
            }
        }
        // Apply only the polygon difference rather than re-rasterizing every
        // contour. This preserves untouched foreground and hole pixels.
        foreach(var change in changes)
        {
            int x0=side,y0=side,x1=0,y1=0;
            foreach(var poly in new[]{change.Before,change.After})foreach(var p in poly)
            {x0=Math.Min(x0,p.X);y0=Math.Min(y0,p.Y);x1=Math.Max(x1,p.X);y1=Math.Max(y1,p.Y);}
            long area=0;for(int i=0;i<change.Before.Count;i++)
            {var a=change.Before[i];var b=change.Before[(i+1)%change.Before.Count];area+=(long)a.X*b.Y-(long)a.Y*b.X;}
            // This clockwise search traces exterior foreground in positive
            // screen-space winding and hole contours in negative winding.
            bool foreground=area>0;
            for(int y=Math.Max(0,y0);y<=Math.Min(side-1,y1);y++)
            for(int x=Math.Max(0,x0);x<=Math.Min(side-1,x1);x++)
            {
                // Traced hole contours run on foreground pixels. The boundary
                // is not part of the hole, otherwise an expanded hole retains
                // the old boundary as a one-pixel outline inside it.
                bool before=Inside(change.Before,x,y,foreground),after=Inside(change.After,x,y,foreground);
                if(before!=after)mask[y*side+x]=after?foreground:!foreground;
            }
        }
    }
    private static bool Inside(List<Point> p,int x,int y,bool includeBoundary)
    {
        bool inside=false;
        for(int i=0,j=p.Count-1;i<p.Count;j=i++)
        {
            Point a=p[j],b=p[i],d=b-a,q=new Point(x-a.X,y-a.Y);
            if(Same(a,b))continue;
            if((long)d.X*q.Y==(long)d.Y*q.X&&Dot(d,q)>=0&&Dot(d,q)<=Dot(d,d))return includeBoundary;
            if((a.Y>y)!=(b.Y>y)&&x<(double)(b.X-a.X)*(y-a.Y)/(b.Y-a.Y)+a.X)inside=!inside;
        }
        return inside;
    }
}
