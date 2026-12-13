using System;
using System.Collections.Generic;

namespace GlyphScannerTest;

// Suppress shallow engraving and texture gaps without filling the glyph's
// large negative spaces. Work on luminance, independently of illumination hue.
internal static class TexturedGlyphIsolation
{
    internal static IEnumerable<bool[]> Candidates(byte[] gray,int w,int h,int threshold)
    {
        int radius=Math.Max(1,(int)Math.Round(Math.Min(w,h)*4.0/1248));
        foreach(int delta in new[]{-20,-12,-6,0,6,12})
        {
            int cut=Math.Max(0,Math.Min(254,threshold+delta));
            var mask=new bool[gray.Length];
            for(int i=0;i<mask.Length;i++)mask[i]=gray[i]>cut;
            // Separable square dilation then erosion, O(width*height).
            mask=Pass(Pass(mask,w,h,radius,true,true),w,h,radius,true,false);
            mask=Pass(Pass(mask,w,h,radius,false,true),w,h,radius,false,false);
            FillSmallHoles(mask,w,h);
            yield return mask;
        }
    }

    // Enclosed engraving holes are small relative to the whole image.
    // Never fill connected background or larger intentional lattice openings.
    private static void FillSmallHoles(bool[] mask,int w,int h)
    {
        int limit=Math.Max(4,(int)(mask.Length*.006));
        var seen=new bool[mask.Length];
        var queue=new int[mask.Length];
        for(int i=0;i<mask.Length;i++)
        {
            if(mask[i]||seen[i])continue;
            int head=0,tail=1;bool border=false;
            queue[0]=i;seen[i]=true;
            while(head<tail)
            {
                int k=queue[head++],x=k%w,y=k/w;
                if(x==0||y==0||x==w-1||y==h-1)border=true;
                if(x>0)Visit(k-1);
                if(x<w-1)Visit(k+1);
                if(y>0)Visit(k-w);
                if(y<h-1)Visit(k+w);
            }
            if(!border&&tail<=limit)
                for(int j=0;j<tail;j++)mask[queue[j]]=true;
            void Visit(int k)
            {
                if(mask[k]||seen[k])return;
                seen[k]=true;queue[tail++]=k;
            }
        }
    }

    private static bool[] Pass(bool[] src,int w,int h,int radius,bool dilate,bool horizontal)
    {
        var dst=new bool[src.Length];
        int length=horizontal?w:h, lines=horizontal?h:w;
        int stride=horizontal?1:w, lineStride=horizontal?w:1;
        for(int line=0;line<lines;line++)
        {
            int offset=line*lineStride,count=0;
            for(int k=0;k<=Math.Min(radius,length-1);k++)
                if(src[offset+k*stride])count++;
            for(int k=0;k<length;k++)
            {
                int size=Math.Min(length-1,k+radius)-Math.Max(0,k-radius)+1;
                dst[offset+k*stride]=dilate?count>0:count==size;
                int remove=k-radius,add=k+radius+1;
                if(remove>=0&&src[offset+remove*stride])count--;
                if(add<length&&src[offset+add*stride])count++;
            }
        }
        return dst;
    }
}
