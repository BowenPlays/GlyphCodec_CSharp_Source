using System;
using System.Collections.Generic;

namespace GlyphScannerTest;

// Worker-thread snapshot. Coordinates are normalized within the actual
// captured rectangle, before any display resize, crop normalization or rotation.
internal sealed class GlyphScanEvidence
{
    internal readonly float[] Points;
    internal readonly int[] Links;
    internal GlyphScanEvidence(float[] points,int[] links){Points=points;Links=links;}

    internal static GlyphScanEvidence FromGray(byte[] gray,int w,int h)
    {
        int lo=255,hi=0;
        foreach(byte b in gray){lo=Math.Min(lo,b);hi=Math.Max(hi,b);}
        int split=(lo+hi)/2;
        bool bright=gray[0]<=split;
        var bits=new bool[gray.Length];
        for(int i=0;i<bits.Length;i++)bits[i]=(gray[i]>split)==bright;
        return FromMask(bits,w,h,0,0,w,h);
    }

    internal static GlyphScanEvidence FromMask(bool[] bits,int w,int h,int left,int top,int frameW,int frameH)
    {
        var distance=new int[bits.Length];
        for(int y=1;y<h-1;y++)
        for(int x=1;x<w-1;x++)
        {
            int i=y*w+x;
            if(bits[i])
                distance[i]=Math.Min(distance[i-1]+3,Math.Min(distance[i-w]+3,
                    Math.Min(distance[i-w-1]+4,distance[i-w+1]+4)));
        }
        for(int y=h-2;y>=1;y--)
        for(int x=w-2;x>=1;x--)
        {
            int i=y*w+x;
            if(bits[i])
                distance[i]=Math.Min(distance[i],Math.Min(distance[i+1]+3,
                    Math.Min(distance[i+w]+3,Math.Min(distance[i+w-1]+4,distance[i+w+1]+4))));
        }

        int cell=Math.Max(4,Math.Max(w,h)/10);
        var samples=new List<int>();
        for(int y=1;y<h-1;y+=cell)
        for(int x=1;x<w-1;x+=cell)
        {
            int best=-1;
            double bestScore=0;
            double mx=x+cell*.5,my=y+cell*.5;
            for(int yy=y;yy<Math.Min(h-1,y+cell);yy++)
            for(int xx=x;xx<Math.Min(w-1,x+cell);xx++)
            {
                int i=yy*w+xx,d=distance[i];
                if(d<5)continue;
                bool ridge=(d>=distance[i-1]&&d>=distance[i+1])||
                           (d>=distance[i-w]&&d>=distance[i+w]);
                if(!ridge)continue;
                double score=d-.05*(Math.Abs(mx-xx)+Math.Abs(my-yy));
                if(score>bestScore){bestScore=score;best=i;}
            }
            if(best>=0)samples.Add(best);
        }
        // A bounded overlay snapshot, not a full copy of the decoder mask.
        if(samples.Count>56)
        {
            var thin=new List<int>(56);
            for(int i=0;i<56;i++)thin.Add(samples[i*samples.Count/56]);
            samples=thin;
        }
        samples.Sort();
        var points=new float[samples.Count*2];
        var links=new List<int>();
        for(int i=0;i<samples.Count;i++)
        {
            int x=samples[i]%w,y=samples[i]/w;
            points[2*i]=(x+left+.5f)/frameW;points[2*i+1]=(y+top+.5f)/frameH;
            int near=-1,second=-1,firstD=int.MaxValue,secondD=int.MaxValue;
            for(int j=i-1;j>=0;j--)
            {
                int dx=samples[j]%w-x,dy=samples[j]/w-y;
                if(dy < -cell*2)break;
                int d=dx*dx+dy*dy;
                if(d<9||d>cell*cell*4||d>=secondD)continue;
                int hops=Math.Max(Math.Abs(dx),Math.Abs(dy));
                bool sameStroke=true;
                for(int k=1;k<hops;k++)
                {
                    int xx=x+(int)Math.Round((double)dx*k/hops), yy=y+(int)Math.Round((double)dy*k/hops);
                    if(!bits[yy*w+xx]){sameStroke=false;break;}
                }
                if(!sameStroke)continue;
                if(d<firstD){second=near;secondD=firstD;near=j;firstD=d;}
                else{second=j;secondD=d;}
            }
            if(near>=0){links.Add(near);links.Add(i);}
            if(second>=0&&secondD<=firstD*1.6){links.Add(second);links.Add(i);}
        }
        return new GlyphScanEvidence(points,links.ToArray());
    }
}
