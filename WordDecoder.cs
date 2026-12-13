using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GlyphScannerTest;

// Pure managed decoder for the GlyphCodec 1.5 word lattice. Input is an
// luminance image with row zero at the top. Arbitrary in-plane orientations are estimated and tested.
internal static class WordDecoder
{
    private static readonly BigInteger[,] combinations = BuildCombinations();
    private static int fallbackCursor;
    [ThreadStatic] internal static string LastStage;
    [ThreadStatic] internal static long Deadline;
    private static bool TimedOut => Deadline!=0 && System.Diagnostics.Stopwatch.GetTimestamp()>=Deadline;

    [ThreadStatic] private static Dictionary<string,GlyphOutlineVerifier.Template> verificationCache;
    [ThreadStatic] private static string displayWord;
    [ThreadStatic] private static GlyphOutlineVerifier.Template displayTemplate;
    private static BigInteger[,] BuildCombinations()
    {
        const int max=340;
        var table=new BigInteger[max+1,max+1];
        for(int n=0;n<=max;n++)
        {
            table[n,0]=table[n,n]=BigInteger.One;
            for(int k=1;k<n;k++)table[n,k]=table[n-1,k-1]+table[n-1,k];
        }
        return table;
    }
    internal struct Edge { internal float X,Y,DX,DY; internal Edge(float x,float y,float dx,float dy) { X=x;Y=y;DX=dx;DY=dy; } }
    private sealed class Candidate { internal string Word; internal double Fit, Margin, X, Y, Pitch, PitchY; internal int N; internal int[] Chosen; }
    internal static string Decode(byte[] gray, int w, int h, out string binary, out double confidence, out GlyphOutlineVerifier.Template glyph, ScanContinuity continuity = null, int session = 0,
        Action<GlyphScanEvidence> onEvidence = null, bool isolatedDepth = false)
    {
        LastStage="input";
        continuity?.Begin(session);
        glyph = null;
        confidence = 0;
        binary = string.Empty;
        if (TimedOut || gray == null || w < 40 || h < 40 || gray.Length != w*h) return null;
        string canonical=DecodeCanonical(gray,w,h,out confidence,out glyph);
        if(canonical!=null)
        {
            LastStage="canonical outline";
            binary=BinaryPreview.Format(glyph.Pixels,w,h);
            return canonical;
        }
        if(isolatedDepth)
        {
            // This is already a binary geometry mask, not a picture. Don't
            // spend several full threshold/texture searches on the same mask.
            var depthMask=new bool[gray.Length];
            for(int i=0;i<gray.Length;i++)depthMask[i]=gray[i]>127;
            string previous=continuity?.Match(depthMask,w,h,out confidence,out glyph);
            if(previous!=null)
            {
                LastStage="isolated depth / tracked";
                binary=BinaryPreview.Format(depthMask,w,h);
                onEvidence?.Invoke(GlyphScanEvidence.FromMask(depthMask,w,h,0,0,w,h));
                return previous;
            }
            string winner=null, winningStage=null;
            foreach(int turn in ReliefTurns(depthMask,w,h))
            {
                if(TimedOut)break;
                int rw=(turn==90 || turn==270)?h:w,rh=gray.Length/rw;
                bool[] rotatedMask=depthMask;
                if(turn!=0)
                {
                    rotatedMask=new bool[depthMask.Length];
                    for(int y=0;y<h;y++)for(int x=0;x<w;x++)
                    {
                        int index=turn==90?x*h+h-1-y:
                            turn==180?(h-1-y)*w+w-1-x:(w-1-x)*h+y;
                        rotatedMask[index]=depthMask[y*w+x];
                    }
                }
                string candidate=DecodeMask(rotatedMask,rw,rh,out double fit,out var verified);
                if(candidate==null||fit<=confidence)continue;
                winner=candidate;confidence=fit;glyph=verified;
                winningStage=LastStage;
                if(fit>=.90)break;
            }
            if(winner==null)return null;
            LastStage="isolated depth / "+winningStage;
            binary=BinaryPreview.Format(depthMask,w,h);
            continuity?.Remember(depthMask,w,h,winner,confidence,glyph);
            onEvidence?.Invoke(GlyphScanEvidence.FromMask(depthMask,w,h,0,0,w,h));
            return winner;
        }
        string rescaled=DecodeRescaledCanvas(gray,w,h,true,out confidence,out glyph);
        if(rescaled!=null)
        {
            LastStage="normalized canvas";
            binary=BinaryPreview.Format(glyph.Pixels,glyph.Side,glyph.Side);
            onEvidence?.Invoke(GlyphScanEvidence.FromGray(gray,w,h));
            return rescaled;
        }
        // A quarter-turn swaps ascending/descending diagonals. Testing it
        // explicitly avoids relying on the geometric fallback's time budget.
        if(Math.Min(w,h)>=56&&Math.Min(w,h)*1.13>=Math.Max(w,h))
        {
            var turned=new byte[gray.Length];
            for(int y=0;y<h;y++)for(int x=0;x<w;x++)turned[x*h+h-1-y]=gray[y*w+x];
            rescaled=DecodeCanonical(turned,h,w,out confidence,out glyph);
            if(rescaled==null)rescaled=DecodeRescaledCanvas(turned,h,w,true,out confidence,out glyph);
            if(rescaled==null)rescaled=DecodeRescaledCanvas(turned,h,w,false,out confidence,out glyph);
            if(rescaled!=null)
            {
                LastStage="quarter-turn normalized canvas";
                binary=BinaryPreview.Format(glyph.Pixels,glyph.Side,glyph.Side);
                onEvidence?.Invoke(GlyphScanEvidence.FromGray(gray,w,h));
                return rescaled;
            }
        }
        // Local segmentation is independent of the room and dark frame around a recessed glyph.
        // The standard card path still owns normal bright-on-dark targets.
        if (TryRelief(gray,w,h,continuity,out var reliefWord,out binary,out confidence,out glyph,onEvidence))
            return reliefWord;
        rescaled=DecodeRescaledCanvas(gray,w,h,false,out confidence,out glyph);
        if(rescaled!=null)
        {
            LastStage="normalized dark canvas";
            binary=BinaryPreview.Format(glyph.Pixels,glyph.Side,glyph.Side);
            onEvidence?.Invoke(GlyphScanEvidence.FromGray(gray,w,h));
            return rescaled;
        }
        var hist=new int[256]; foreach(byte v in gray) hist[v]++;
        int lo=0,hi=255; while(lo<255 && hist[lo]==0) lo++; while(hi>0 && hist[hi]==0) hi--;
        if(hi-lo<10) { binary = BinaryPreview.Format(new bool[gray.Length], w, h); return null; }
        double sum=0; for(int i=0;i<256;i++) sum+=(double)i*hist[i];
        long count=0; double first=0,best=-1; int threshold=0;
        for(int i=0;i<255;i++) { count+=hist[i]; first+=(double)i*hist[i]; if(count==0 || count==gray.Length) continue; double d=first/count-(sum-first)/(gray.Length-count); double score=(double)count*(gray.Length-count)*d*d; if(score>best){best=score;threshold=i;} }
        int originalW=w,originalH=h;
        bool[] mask=new bool[gray.Length]; for(int i=0;i<mask.Length;i++) mask[i]=gray[i]>threshold;
        int frameW=w,frameH=h;
        if (GlyphCardIsolation.TryCrop(mask,w,h,out var card,out int cardW,out int cardH,out int cardLeft,out int cardTop))
        { mask=card; w=cardW; h=cardH; }
        else
        {
        int border=0,total=0; for(int x=0;x<w;x++){if(mask[x])border++;if(mask[(h-1)*w+x])border++;total+=2;} for(int y=1;y<h-1;y++){if(mask[y*w])border++;if(mask[y*w+w-1])border++;total+=2;}
        if(border*2>total)for(int i=0;i<mask.Length;i++)mask[i]=!mask[i];
        }
        LastStage="isolation";
        if (!GlyphIsolation.Crop(mask, w, h, out var isolated,out int cw,out int ch,out int left,out int top))
        {
            binary = BinaryPreview.Format(mask, w, h);
            return DecodeTextured(gray,originalW,originalH,threshold,out binary,out confidence,out glyph,onEvidence);
        }
        onEvidence?.Invoke(GlyphScanEvidence.FromMask(isolated,cw,ch,cardLeft+left,cardTop+top,frameW,frameH));
        mask = isolated; w = cw; h = ch;
        binary = BinaryPreview.Format(mask, w, h);
        if(continuity!=null)
        {
            string previous=continuity.Match(mask,w,h,out confidence,out glyph);
            if(previous!=null)return previous;
        }
        // Preserve the original recognition path, including its exact pixel grid.
        string upright = DecodeMask(mask,w,h,out confidence,out glyph);
        if(upright!=null){continuity?.Remember(mask,w,h,upright,confidence,glyph);return upright;}
        var angles=GlyphOrientation.Angles(mask,w,h).Where(a=>a!=0&&a%90!=0).ToArray();
        var timer=System.Diagnostics.Stopwatch.StartNew();
        int start=angles.Length==0?0:(System.Threading.Interlocked.Increment(ref fallbackCursor)&int.MaxValue)%angles.Length;
        for(int attempt=0;attempt<angles.Length+2;attempt++)
        {
            if(TimedOut || (attempt>1 && timer.ElapsedMilliseconds>=350))break;
            double angle=attempt==0?90:attempt==1?270:angles[(start+attempt-2)%angles.Length];
            var aligned = GlyphOrientation.Rotate(mask,w,h,angle,out int side);
            if(side<40)continue;
            string word=DecodeMask(aligned,side,side,out confidence,out glyph);
            if(word!=null){continuity?.Remember(mask,w,h,word,confidence,glyph);return word;}
        }
        return DecodeTextured(gray,originalW,originalH,threshold,out binary,out confidence,out glyph,onEvidence);
    }

    private static string DecodeTextured(byte[] gray,int w,int h,int threshold,out string binary,
        out double confidence,out GlyphOutlineVerifier.Template glyph,Action<GlyphScanEvidence> onEvidence)
    {
        binary=string.Empty;confidence=0;glyph=null;
        foreach(var candidate in TexturedGlyphIsolation.Candidates(gray,w,h,threshold))
        {
            if(TimedOut)break;
            if(!GlyphIsolation.Crop(candidate,w,h,out var mask,out int cw,out int ch,out int left,out int top,relief:true,expanded:true))continue;
            binary=BinaryPreview.Format(mask,cw,ch);
            foreach(int angle in ReliefTurns(mask,cw,ch))
            {
                if(TimedOut)break;
                var rotated=angle==0?mask:GlyphOrientation.Rotate(mask,cw,ch,angle,out _);
                string word=DecodeMask(rotated,cw,ch,out confidence,out glyph);
                if(word==null)continue;
                LastStage="textured silhouette / "+LastStage;
                onEvidence?.Invoke(GlyphScanEvidence.FromMask(mask,cw,ch,left,top,w,h));
                return word;
            }
        }
        confidence=0;glyph=null;return null;
    }

    // Desktop exports have a known lattice and margin. Read their exact stroke centres
    // rather than guessing alignment, then reject unless the whole outline agrees.
    private static string DecodeCanonical(byte[] gray,int w,int h,out double fit,out GlyphOutlineVerifier.Template glyph)
    {
        glyph=null;fit=0;
        const int margin=32,pitch=64;
        if(w!=h || w<193 || (w-1-2*margin)%pitch!=0)return null;
        int n=(w-1-2*margin)/pitch+1;
        int lo=255,hi=0;foreach(byte v in gray){lo=Math.Min(lo,v);hi=Math.Max(hi,v);}
        if(hi-lo<15)return null;
        int threshold=(lo+hi)/2;
        bool bright=gray[0]<=threshold;
        var edges=Edges(n);
        var indices=new List<int>();
        for(int i=0;i<edges.Count;i++)
        {
            var e=edges[i];
            int x=margin+(int)(e.X*pitch+e.DX*pitch/2),y=margin+(int)(e.Y*pitch+e.DY*pitch/2);
            if((gray[y*w+x]>threshold)==bright)indices.Add(i);
        }
        if(indices.Count!=(42*edges.Count+50)/100)return null;
        string word=DecodeIndices(n,edges.Count,indices.ToArray());
        if(word==null)return null;
        // Verify the observed orientation, not just the generator's representative.
        var expected=GlyphOutlineVerifier.Build(n,edges,indices.ToArray());
        if(expected.Side!=w)return null;
        int intersection=0,union=0;
        for(int i=0;i<gray.Length;i++)
        {
            bool seen=(gray[i]>threshold)==bright;
            if(seen||expected.Pixels[i])union++;
            if(seen&&expected.Pixels[i])intersection++;
        }
        if(union==0||(double)intersection/union<.97)return null;
        fit=(double)intersection/union;glyph=expected;
        return word;
    }

    // Power-of-two exports do not have the canonical mask's pixel dimensions.
    // Observe the same lattice in normalized coordinates and verify its whole
    // silhouette. Pixel shifts, filtering and small aspect changes are tolerated.
    private static string DecodeRescaledCanvas(byte[] gray,int w,int h,bool expectBright,
        out double fit,out GlyphOutlineVerifier.Template glyph)
    {
        fit=0;glyph=null;
        if(Math.Min(w,h)<56||Math.Min(w,h)*1.13<Math.Max(w,h))return null;
        var hist=new int[256];int total=0;
        int step=Math.Max(1,Math.Min(w,h)/112);
        for(int y=0;y<h;y+=step)
        for(int x=0;x<w;x+=step){hist[gray[y*w+x]]++;total++;}
        int lo=0,hi=255,acc=0;
        for(;lo<255;lo++){acc+=hist[lo];if(acc>total*.025)break;}
        acc=0;
        for(;hi>lo;hi--){acc+=hist[hi];if(acc>total*.025)break;}
        if(hi-lo<15)return null;
        double threshold=(lo+hi)*.5;
        int edgeBright=0,edgeCount=0;
        for(int i=0;i<24;i++)
        {
            int x=i*(w-1)/23,y=i*(h-1)/23;
            if(gray[x]>threshold)edgeBright++;
            if(gray[(h-1)*w+x]>threshold)edgeBright++;
            if(gray[y*w]>threshold)edgeBright++;
            if(gray[y*w+w-1]>threshold)edgeBright++;
            edgeCount+=4;
        }
        if(edgeBright>edgeCount*.085&&edgeBright<edgeCount*.915)return null;
        bool bright=edgeBright*2<edgeCount;
        if(bright!=expectBright)return null;
        double Read(double u,double v)
        {
            double x=Math.Max(0,Math.Min(w-1,u*w-.5)), y=Math.Max(0,Math.Min(h-1,v*h-.5));
            int ix=(int)x,iy=(int)y;
            int jx=Math.Min(ix+1,w-1),jy=Math.Min(iy+1,h-1);
            double a=x-ix,b=y-iy;
            return (1-b)*((1-a)*gray[iy*w+ix]+a*gray[iy*w+jx])+b*((1-a)*gray[jy*w+ix]+a*gray[jy*w+jx]);
        }
        bool Lit(double u,double v)=>(Read(u,v)>threshold)==bright;
        const int sampleSide=100;
        var observed=new bool[sampleSide*sampleSide];
        for(int y=0;y<sampleSide;y++)for(int x=0;x<sampleSide;x++)
            observed[y*sampleSide+x]=Lit((x+.5)/sampleSide,(y+.5)/sampleSide);
        string winner=null;
        double second=0;
        var templates=new Dictionary<string,GlyphOutlineVerifier.Template>();
        var shifts=new[]{0.0,-.006,.006,-.015,.015};
        var scales=new[]{1.0,.975,1.025,.95,1.05};
        for(int n=3;n<=16;n++)
        {
            if(TimedOut)break;
            double scale=(64.0*n+1), pitch=64/scale;
            if(pitch*Math.Min(w,h)<5)break;
            var edges=Edges(n);int count=(42*edges.Count+50)/100;
            var order=new List<int>(count);
            foreach(double zoom in scales)
            foreach(double dy in shifts)
            foreach(double dx in shifts)
            {
                order.Clear();
                bool confident=true;
                for(int i=0;i<edges.Count;i++)
                {
                    var e=edges[i];
                    double Patch(double f)
                    {
                        double u=.5+dx+zoom*((32.5+(e.X+e.DX*f)*64)/scale-.5);
                        double v=.5+dy+zoom*((32.5+(e.Y+e.DY*f)*64)/scale-.5);
                        double a=pitch*.055;
                        return (2*Read(u,v)+Read(u-a,v)+Read(u+a,v)+Read(u,v-a)+Read(u,v+a))/6;
                    }
                    bool m= (Patch(.5)>threshold)==bright;
                    bool l= (Patch(.35)>threshold)==bright;
                    bool r= (Patch(.65)>threshold)==bright;
                    if((m?1:0)+(l?1:0)+(r?1:0)>=2)order.Add(i);
                    if(order.Count>count){confident=false;break;}
                }
                if(!confident||order.Count!=count)continue;
                var chosen=order.ToArray();
                string word=DecodeIndices(n,edges.Count,chosen);
                if(word==null)continue;
                string shape=n+":"+string.Join(",",chosen);
                if(!templates.TryGetValue(shape,out var t))
                {
                    if(templates.Count>=20)continue;
                    t=GlyphOutlineVerifier.Build(n,edges,chosen);templates[shape]=t;
                }
                int intersection=0,union=0;
                for(int y=0;y<sampleSide;y++)for(int x=0;x<sampleSide;x++)
                {
                    int tx=(int)((.5+((x+.5)/sampleSide-.5-dx)/zoom)*t.Side);
                    int ty=(int)((.5+((y+.5)/sampleSide-.5-dy)/zoom)*t.Side);
                    bool expected=tx>=0&&ty>=0&&tx<t.Side&&ty<t.Side&&t.Pixels[ty*t.Side+tx];
                    bool seen=observed[y*sampleSide+x];
                    if(expected||seen)union++;
                    if(expected&&seen)intersection++;
                }
                double overlap=union==0?0:(double)intersection/union;
                if(overlap>fit)
                {
                    if(winner!=null&&word!=winner)second=Math.Max(second,fit);
                    fit=overlap;winner=word;glyph=t;
                }
                else if(word!=winner)second=Math.Max(second,overlap);
                if(overlap>=.97&&fit-second>=.06)return winner;
            }
        }
        if(fit>=.87&&fit-second>=.045)return winner;
        fit=0;glyph=null;return null;
    }

    private static bool TryRelief(byte[] gray,int w,int h,ScanContinuity continuity,
        out string word,out string binary,out double fit,out GlyphOutlineVerifier.Template glyph,Action<GlyphScanEvidence> onEvidence)
    {
        word=null;binary=string.Empty;fit=0;glyph=null;
        int side=Math.Max(24,(int)(Math.Min(w,h)*.45));
        if(side>Math.Min(w,h))return false;
        int x0=(w-side)/2,y0=(h-side)/2;
        int[] hist=new int[256];
        for(int y=y0;y<y0+side;y++)
        for(int x=x0;x<x0+side;x++)hist[gray[y*w+x]]++;
        int total=side*side,n=0,cut=0;long sum=0,below=0;double best=0,contrast=0;
        for(int i=0;i<256;i++)sum+=(long)i*hist[i];
        for(int i=0;i<255;i++)
        {
            n+=hist[i];below+=(long)i*hist[i];
            if(n<total/8||n>total*7/8)continue;
            double d=(double)(sum-below)/(total-n)-(double)below/n;
            double score=(double)n*(total-n)*d*d;
            if(score>best){best=score;cut=i;contrast=d;}
        }
        // For a bright projected card the upper class is the symbol; do not
        // spend relief search time on its dark background.
        if(contrast<16 || cut>155)return false;
        var dark=new bool[gray.Length];
        // Move below the valley to reject shallow shadows and thin frame lines.
        int threshold=cut-Math.Max(3,(int)Math.Round(contrast*.17));
        for(int i=0;i<dark.Length;i++)dark[i]=gray[i]<=threshold;
        bool[] previous=null;
        foreach(bool expanded in new[]{false,true})
        {
            if(!GlyphIsolation.Crop(dark,w,h,out var m,out int mw,out int mh,out int left,out int top,relief:true,expanded:expanded))continue;
            if(previous!=null&&previous.SequenceEqual(m))continue;
            previous=m;
            onEvidence?.Invoke(GlyphScanEvidence.FromMask(m,mw,mh,left,top,w,h));
            word=continuity?.Match(m,mw,mh,out fit,out glyph);
            if(word!=null){binary=BinaryPreview.Format(m,mw,mh);return true;}
            foreach(int angle in ReliefTurns(m,mw,mh))
            {
                if(TimedOut)return false;
                var rotated=GlyphOrientation.Rotate(m,mw,mh,angle,out int size);
                word=DecodeMask(rotated,size,size,out fit,out glyph,maxN:6);
                if(word!=null)
                {
                    LastStage=(expanded?"relief cluster ":"relief ")+angle+" "+LastStage;
                    continuity?.Remember(m,mw,mh,word,fit,glyph);
                    binary=BinaryPreview.Format(m,mw,mh);
                    return true;
                }
            }
        }
        word=null;fit=0;glyph=null;return false;
    }

    private static int[] ReliefTurns(bool[] mask,int w,int h)
    {
        // The canonical lattice uses descending diagonals. Prefer the turns
        // consistent with the dominant diagonal, but still try the others.
        int acrossDescending=0,acrossAscending=0;
        const int d=2;
        for(int y=d;y<h-d;y++)
        for(int x=d;x<w-d;x++)
        {
            int k=y*w+x;
            if(mask[k-d*w-d]!=mask[k+d*w+d])acrossAscending++;
            if(mask[k-d*w+d]!=mask[k+d*w-d])acrossDescending++;
        }
        return acrossAscending>acrossDescending*1.05
            ? new[]{90,270,0,180} : new[]{0,180,90,270};
    }

    private static string DecodeMask(bool[] mask, int w, int h, out double confidence,
        out GlyphOutlineVerifier.Template glyph,int maxN=12)
    {
        confidence = 0;
        glyph = null;
        int bx=w,by=h,ex=-1,ey=-1,observedCount=0;
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)if(mask[y*w+x])
        {bx=Math.Min(bx,x);by=Math.Min(by,y);ex=Math.Max(ex,x);ey=Math.Max(ey,y);observedCount++;}

        if(ex<bx || ey<by || ex-bx<20 || ey-by<20)return null;
        var candidates=new List<Candidate>();
        // All placements interrogate the same 3×3 vote window. Compute it once.
        var votes=new byte[w*h];
        for(int row=1;row<h-1;row++)
        for(int col=1;col<w-1;col++)
        {
            int k=row*w+col;
            votes[k]=(byte)((mask[k-w-1]?1:0)+(mask[k-w]?1:0)+(mask[k-w+1]?1:0)
                +(mask[k-1]?1:0)+(mask[k]?1:0)+(mask[k+1]?1:0)
                +(mask[k+w-1]?1:0)+(mask[k+w]?1:0)+(mask[k+w+1]?1:0));
        }
        double estimatedPitch=LatticeRegistration.EstimatePitch(mask,w,h);
        LastStage="lattice search";
        for(int n=3;n<=maxN;n++)
        {
            if(TimedOut)return null;
            var edges=Edges(n); int active=(42*edges.Count+50)/100;
            var words=new Dictionary<string,string>();
            // Search full image and a centered square at several margins. This
            // handles a square texture surrounded by a small amount of scenery.
            double glyphWidth=ex-bx+1, glyphHeight=ey-by+1;
            double basePitch=Math.Max(glyphWidth,glyphHeight)/(n-1+28.0/64.0);
            var placements=new List<double[]>();
            double framePitch=(Math.Min(w,h)-1.0)/(n-1+1.0);
            placements.Add(new[]{(w-1-(n-1)*framePitch)/2,(h-1-(n-1)*framePitch)/2,framePitch,framePitch});
            for(int ip=-3;ip<=3;ip++) {
                double p=basePitch*(1+ip*.04); if(p<7)continue;
                for(int ix=0;ix<=4;ix++)for(int iy=0;iy<=4;iy++) {
                    double x=bx+p*(.12+ix*.055), y=by+p*(.12+iy*.055);
                    if(x+(n-1)*p>w+p*.2 || y+(n-1)*p>h+p*.2)continue;
                    placements.Add(new[]{x,y,p,p});
                }
            }
            // Reference codec supports independent axis scales for a square seen obliquely.
            double px=(ex-bx)/(n-1+28.0/64),py=(ey-by)/(n-1+28.0/64);
            if(px>=7&&py>=7&&px/py>.83&&px/py<1.20)
            for(int k=-1;k<=1;k++)for(int ix=0;ix<5;ix+=2)for(int iy=0;iy<5;iy+=2)
            {
                double a=px*(1+k*.035),b=py*(1+k*.035);
                placements.Add(new[]{bx+a*(.12+ix*.055),by+b*(.12+iy*.055),a,b});
            }
            placements.AddRange(LatticeRegistration.Propose(n,estimatedPitch,bx,by,ex,ey));
            // Each edge is three 3×3 samples: its score is an integer in [0,27].
            // A histogram gives the same ordering and margin without sorting or
            // allocating an array for every trial placement on Unity's Mono runtime.
            const int possible=27;
            var scores=new byte[edges.Count];
            var buckets=new int[possible+1];
            int allowed=possible*edges.Count;
            foreach(var z in placements)
            {
                if(TimedOut)return null;
                double x=z[0],y=z[1],p=z[2],q=z[3]; if(Math.Min(p,q)<7)continue;
                Array.Clear(buckets,0,buckets.Length);
                int upper=0,total=0;
                for(int i=0;i<edges.Count;i++)
                {
                    var e=edges[i];
                    double ax=x+e.X*p,ay=y+e.Y*q,dx=e.DX*p,dy=e.DY*q;
                    int score=SampleVotes(votes,w,h,ax+dx*.34,ay+dy*.34)
                        +SampleVotes(votes,w,h,ax+dx*.50,ay+dy*.50)
                        +SampleVotes(votes,w,h,ax+dx*.66,ay+dy*.66);
                    scores[i]=(byte)score;
                    buckets[score]++;
                    total+=score;
                    upper+=Math.Max(score,possible-score);
                }
                if(upper<.84*allowed)continue;
                int cutoff=possible,selected=0,ink=0;
                while(cutoff>=0&&selected<active)
                {
                    selected+=buckets[cutoff];
                    ink+=buckets[cutoff]*cutoff;
                    if(selected<active)cutoff--;
                }
                if(selected!=active)continue; // a tie at the boundary was not a match before either
                int runner=cutoff-1;
                while(runner>=0&&buckets[runner]==0)runner--;
                double margin=(cutoff-runner)/(double)possible;
                double fit=(2*ink+possible*(edges.Count-active)-total)/(double)allowed;
                if(margin<.10||fit<.84)continue;
                int[] chosen=new int[active];
                for(int i=0,j=0;i<scores.Length;i++)if(scores[i]>=cutoff)chosen[j++]=i;
                string key=string.Join(",",chosen);
                if(!words.TryGetValue(key,out string word))
                {
                    word=DecodeIndices(n,edges.Count,chosen);
                    words[key]=word;
                }
                if(word==null)continue;
                candidates.Add(new Candidate{Word=word,Fit=fit,Margin=margin,X=x,Y=y,Pitch=p,PitchY=q,N=n,Chosen=chosen});
            }
        }
        LastStage="lattice candidates="+candidates.Count+" pitch="+estimatedPitch.ToString("F1");
        if(candidates.Count==0)return null;
        var verified=new List<Candidate>();
        foreach(var group in candidates.OrderByDescending(c=>c.Fit+.15*c.Margin).GroupBy(c=>c.Word).Take(24))
        {
            if(TimedOut)return null;
            var firstCandidate=group.First();
            if(verificationCache==null)verificationCache=new Dictionary<string,GlyphOutlineVerifier.Template>();
            if(!verificationCache.TryGetValue(firstCandidate.Word,out var template))
            {
                if(verificationCache.Count>=48)verificationCache.Clear();
                template=GlyphOutlineVerifier.Build(firstCandidate.N,Edges(firstCandidate.N),firstCandidate.Chosen, decorate:false);
                verificationCache[firstCandidate.Word]=template;
            }
            Candidate strongest=null;double bestOverlap=0;
            foreach(var c in group.Take(4))
            {
                if(c.Margin<.18)continue;
                double overlap=GlyphOutlineVerifier.Compare(template,mask,w,h,c.X,c.Y,c.Pitch,c.PitchY,bx,by,ex,ey,observedCount);
                if(overlap>bestOverlap){bestOverlap=overlap;strongest=c;}
            }
            if(strongest!=null && bestOverlap>=.78){strongest.Fit=bestOverlap;verified.Add(strongest);}
        }
        LastStage+=" verified="+verified.Count;
        if(verified.Count==0)return null;
        verified.Sort((a,b)=>b.Fit.CompareTo(a.Fit));var bestCandidate=verified[0];
        if(verified.Any(c=>c.Word!=bestCandidate.Word && bestCandidate.Fit-c.Fit<.04)){LastStage+=" ambiguous";return null;}
        if(displayWord!=bestCandidate.Word || displayTemplate==null)
        {
            displayTemplate=GlyphOutlineVerifier.Build(bestCandidate.N,Edges(bestCandidate.N),bestCandidate.Chosen);
            displayWord=bestCandidate.Word;
        }
        glyph=displayTemplate;
        confidence=bestCandidate.Fit;
        return bestCandidate.Word;
    }
    private static int SampleVotes(byte[] votes,int w,int h,double x,double y)
    {
        int ix=(int)Math.Round(x),iy=(int)Math.Round(y);
        return (uint)ix<(uint)w&&(uint)iy<(uint)h?votes[iy*w+ix]:0;
    }

    internal static List<Edge> Edges(int n)
    {
        var e=new List<Edge>(); for(int y=0;y<n;y++)for(int x=0;x<n;x++) {if(x<n-1)e.Add(new Edge(x,y,1,0)); if(y<n-1)e.Add(new Edge(x,y,0,1));}
        for(int y=0;y<n-1;y++)for(int x=0;x<n-1;x++)if((x+y)%2==0)e.Add(new Edge(x,y,1,1)); return e;
    }
    internal static BigInteger Choose(int n,int k) {if(k<0||k>n)return BigInteger.Zero;if(n<combinations.GetLength(0))return combinations[n,k];k=Math.Min(k,n-k);BigInteger x=1;for(int i=1;i<=k;i++)x=x*(n-k+i)/i;return x;}
    internal static string DecodeIndices(int n,int size,int[] chosen) => GlyphRotationCodebook.Decode(n,size,chosen);
}
