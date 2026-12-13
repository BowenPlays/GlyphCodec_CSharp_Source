using System;
using System.Collections.Generic;
using System.Linq;
namespace GlyphScannerTest;

// Estimate stroke width with a two-pass chamfer distance transform, then
// propose lattice placements including unused outer rows and columns.
internal static class LatticeRegistration
{
    internal static double EstimatePitch(bool[] mask,int w,int h)
    {
        var d=new int[mask.Length];
        for(int i=0;i<d.Length;i++)d[i]=mask[i]?1000000:0;
        for(int y=1;y<h-1;y++)for(int x=1;x<w-1;x++)
        {
            int i=y*w+x;if(!mask[i])continue;
            d[i]=Math.Min(d[i],Math.Min(Math.Min(d[i-1]+3,d[i-w]+3),Math.Min(d[i-w-1]+4,d[i-w+1]+4)));
        }
        for(int y=h-2;y>0;y--)for(int x=w-2;x>0;x--)
        {
            int i=y*w+x;if(!mask[i])continue;
            d[i]=Math.Min(d[i],Math.Min(Math.Min(d[i+1]+3,d[i+w]+3),Math.Min(d[i+w-1]+4,d[i+w+1]+4)));
        }
        var ridge=new List<int>();
        for(int y=1;y<h-1;y++)for(int x=1;x<w-1;x++)
        {
            int i=y*w+x,v=d[i];if(v<=0||v>=1000000)continue;
            if((v>=d[i-1]&&v>=d[i+1]&&(v>d[i-1]||v>d[i+1]))||
               (v>=d[i-w]&&v>=d[i+w]&&(v>d[i-w]||v>d[i+w])))ridge.Add(v);
        }
        if(ridge.Count==0)return 0;
        ridge.Sort();return ridge[ridge.Count/2]*64.0/45.0;
    }
    internal static IEnumerable<double[]> Propose(int n,double pitch,int bx,int by,int ex,int ey)
    {
        if(pitch<7)yield break;
        var pitches=new HashSet<int>();
        for(int k=-4;k<=4;k++)pitches.Add((int)Math.Round(pitch*(1+k*.045)*10));
        foreach(int dim in new[]{ex-bx,ey-by})
        for(int span=Math.Max(1,n-3);span<n;span++)
        foreach(int ext in new[]{20,28,34,40,48,56})
        {
            double p=dim/(span+ext/64.0);
            if(p>=pitch*.8&&p<=pitch*1.22)pitches.Add((int)Math.Round(p*10));
        }
        foreach(int pp in pitches.OrderBy(k=>Math.Abs(k-pitch*10)).Take(16))
        {
            double p=pp/10.0;if(p<7)continue;
            int kx=Math.Max(1,(int)Math.Round((ex-bx)/p-34.0/64));
            int ky=Math.Max(1,(int)Math.Round((ey-by)/p-34.0/64));
            int missingX=n-1-kx,missingY=n-1-ky;
            if(missingX<0||missingX>2||missingY<0||missingY>2)continue;
            for(int ix=0;ix<=missingX;ix++)for(int iy=0;iy<=missingY;iy++)
            foreach(double ox in new[]{.125,.22,.31,.40})
            foreach(double oy in new[]{.125,.22,.31,.40})
                yield return new[]{bx+(ox-ix)*p,by+(oy-iy)*p,p,p};
        }
    }
}
