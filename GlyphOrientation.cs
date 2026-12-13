using System;
using System.Collections.Generic;
using System.Linq;

namespace GlyphScannerTest;

// Estimate the shared stroke axes from projected boundary coordinates.
// Straight horizontal/vertical/diagonal edges all vote modulo 45 degrees.
internal static class GlyphOrientation
{
    internal static IEnumerable<double> Angles(bool[] mask, int w, int h)
    {
        var boundary = new List<int>();
        for(int y=1;y<h-1;y++)
        for(int x=1;x<w-1;x++)
        {
            int i=y*w+x;
            if(mask[i] && (!mask[i-1] || !mask[i+1] || !mask[i-w] || !mask[i+w]))
                boundary.Add(i);
        }
        // Projection concentration is high when boundary points align along
        // a stroke normal. Combine orthogonal projections and retain the
        // strongest orientation modulo 45 degrees.
        double best=-1, angle=0;
        for(int deg=0;deg<45;deg++)
        {
            double t=deg*Math.PI/180, c=Math.Cos(t), s=Math.Sin(t);
            int radius=(int)Math.Ceiling(Math.Sqrt((double)w*w+(double)h*h))+2;
            var a=new int[2*radius+1];
            var b=new int[2*radius+1];
            foreach(int i in boundary)
            {
                double x=i%w-(w-1)*.5, y=i/w-(h-1)*.5;
                a[radius+(int)Math.Round(x*c+y*s)]++;
                b[radius+(int)Math.Round(-x*s+y*c)]++;
            }
            double score=0;
            for(int i=0;i<a.Length;i++)score+=(double)a[i]*a[i]+(double)b[i]*b[i];
            if(score>best){best=score;angle=deg;}
        }
        // The 45-degree alternative is necessary when diagonal strokes dominate.
        // Always include cardinal orientations, even with a noisy estimate.
        var seen=new HashSet<int>();
        foreach(double basis in new[]{0.0, -angle, 45-angle})
        foreach(int delta in basis==0.0?new[]{0}:new[]{0,-2,2})
        for(int turn=0;turn<4;turn++)
        {
            int d=((int)Math.Round(basis+delta+turn*90)%360+360)%360;
            if(seen.Add(d))yield return d;
        }
    }

    internal static bool[] Rotate(bool[] mask,int w,int h,double degrees,out int side)
    {
        if(w==h && degrees%90==0)
        {
            side=w;
            int turns=((int)(degrees/90)%4+4)%4;
            if(turns==0)return mask;
            var exact=new bool[mask.Length];
            for(int y=0;y<h;y++)for(int x=0;x<w;x++)
            {
                int dx=turns==1?w-1-y:turns==2?w-1-x:y;
                int dy=turns==1?x:turns==2?h-1-y:h-1-x;
                exact[dy*w+dx]=mask[y*w+x];
            }
            return exact;
        }
        double t=degrees*Math.PI/180,c=Math.Cos(t),s=Math.Sin(t);
        // Compute tight rotated foreground bounds, so the decoder receives
        // the same proportional margin as its normal isolation path.
        double cx=(w-1)*.5,cy=(h-1)*.5;
        double minX=double.PositiveInfinity,minY=double.PositiveInfinity;
        double maxX=double.NegativeInfinity,maxY=double.NegativeInfinity;
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)
        {
            if(!mask[y*w+x])continue;
            double u=(x-cx)*c-(y-cy)*s,v=(x-cx)*s+(y-cy)*c;
            minX=Math.Min(minX,u);maxX=Math.Max(maxX,u);
            minY=Math.Min(minY,v);maxY=Math.Max(maxY,v);
        }
        if(double.IsInfinity(minX)){side=0;return new bool[0];}
        int span=(int)Math.Ceiling(Math.Max(maxX-minX,maxY-minY))+1;
        int pad=Math.Max(3,(int)Math.Round(span*.10));
        side=span+2*pad;
        var result=new bool[side*side];
        double ox=(minX+maxX)*.5,oy=(minY+maxY)*.5,mid=(side-1)*.5;
        for(int y=0;y<side;y++)for(int x=0;x<side;x++)
        {
            double u=x-mid+ox,v=y-mid+oy;
            int sx=(int)Math.Round(u*c+v*s+cx),sy=(int)Math.Round(-u*s+v*c+cy);
            if(sx>=0&&sx<w&&sy>=0&&sy<h)result[y*side+x]=mask[sy*w+sx];
        }
        return result;
    }
}
