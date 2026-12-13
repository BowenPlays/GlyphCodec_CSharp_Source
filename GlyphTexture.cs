using System;
namespace GlyphScannerTest;

// Reconstruct straight subpixel contour segments from the shared lattice mask,
// then store pixel coverage. Do not magnify the source mask with nearest-neighbor.
internal static class GlyphTexture
{
    internal const int ExportSide=1024;

    internal static byte[] Render(GlyphOutlineVerifier.Template glyph,int size,byte foreground=255,byte background=159)
    {
        if(size<1||size>4096)throw new ArgumentOutOfRangeException(nameof(size));
        int n=glyph.Side;var result=new byte[size*size];
        const int samples=4;
        double step=(double)n/size;
        for(int y=0;y<size;y++)
        for(int x=0;x<size;x++)
        {
            double x0=x*step-.5,y0=y*step-.5;
            int coverage=0;
            for(int j=0;j<samples;j++)
            for(int i=0;i<samples;i++)
                if(Inside(glyph.Pixels,n,x0+(i+.5)*step/samples,y0+(j+.5)*step/samples))coverage++;
            result[y*size+x]=(byte)((background*(samples*samples-coverage)+foreground*coverage+samples*samples/2)/(samples*samples));
        }
        return result;
    }

    // Marching squares at half coverage. One- and three-corner cases use
    // straight diagonals, and saddle cases keep disconnected strokes separate.
    private static bool Inside(bool[] pixels,int n,double x,double y)
    {
        int X=(int)Math.Floor(x),Y=(int)Math.Floor(y);
        if(X<0||Y<0||X>=n-1||Y>=n-1)return false;
        int a=Y*n+X;double u=x-X,v=y-Y;
        int corners=(pixels[a]?1:0)|(pixels[a+1]?2:0)|(pixels[a+n]?4:0)|(pixels[a+n+1]?8:0);
        switch(corners)
        {
            case 0:return false;
            case 1:return u+v<=.5;
            case 2:return 1-u+v<=.5;
            case 3:return v<=.5;
            case 4:return u+1-v<=.5;
            case 5:return u<=.5;
            case 6:return Math.Abs(u-v)>=.5;
            case 7:return 2-u-v>=.5;
            case 8:return 2-u-v<=.5;
            case 9:return Math.Abs(u+v-1)>=.5;
            case 10:return u>=.5;
            case 11:return u+1-v>=.5;
            case 12:return v>=.5;
            case 13:return 1-u+v>=.5;
            case 14:return u+v>=.5;
            default:return true;
        }
    }
}
