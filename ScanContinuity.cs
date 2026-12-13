using System;
namespace GlyphScannerTest;

// One worker at a time owns this state. A new aim session never reuses it.
internal sealed class ScanContinuity
{
    private int session;
    private bool[] reference;
    private string word;
    private double fit;
    private GlyphOutlineVerifier.Template glyph;
    private const int Side=96;
    internal void Begin(int id)
    {
        if(session==id)return;
        session=id;reference=null;word=null;glyph=null;
    }
    private static bool[] Signature(bool[] mask,int w,int h)
    {
        var result=new bool[Side*Side];
        for(int y=0;y<Side;y++)for(int x=0;x<Side;x++)
            result[y*Side+x]=mask[Math.Min(h-1,(int)((y+.5)*h/Side))*w+Math.Min(w-1,(int)((x+.5)*w/Side))];
        return result;
    }
    internal string Match(bool[] mask,int w,int h,out double confidence,out GlyphOutlineVerifier.Template template)
    {
        confidence=0;template=null;
        if(reference==null)return null;
        var current=Signature(mask,w,h);
        int intersection=0,union=0;
        for(int i=0;i<current.Length;i++)
        {if(current[i]||reference[i])union++;if(current[i]&&reference[i])intersection++;}
        if(union==0||(double)intersection/union<.94)return null;
        confidence=fit;template=glyph;return word;
    }
    internal void Remember(bool[] mask,int w,int h,string result,double confidence,GlyphOutlineVerifier.Template template)
    {
        reference=Signature(mask,w,h);word=result;fit=confidence;glyph=template;
    }
}
