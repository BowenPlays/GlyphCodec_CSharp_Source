using System;
using System.Collections.Generic;

namespace GlyphScannerTest;

// Reconstruct the undecorated lattice silhouette, then register and compare
// it with the complete observed foreground, including background penalties.
internal static class GlyphOutlineVerifier
{
    private struct P
    {
        internal double X,Y;
        internal P(double x,double y){X=x;Y=y;}
        public static P operator +(P a,P b)=>new P(a.X+b.X,a.Y+b.Y);
        public static P operator -(P a,P b)=>new P(a.X-b.X,a.Y-b.Y);
        public static P operator *(P a,double k)=>new P(a.X*k,a.Y*k);
    }
    private const int Pitch=64, Margin=32, Half=14;
    private static double Cross(P a,P b)=>a.X*b.Y-a.Y*b.X;
    private static P Normal(P v)=>new P(-v.Y,v.X)*(v.X!=0&&v.Y!=0?10:Half);
    private static int Angle(P v)=>(int)Math.Round(Math.Atan2(v.Y,v.X)*4/Math.PI+8)%8;
    private static P Node(int x,int y)=>new P(Margin+x*Pitch,Margin+y*Pitch);
    private static void Paint(bool[] mask,int side,bool value,params P[] points)
    {
        double minX=side,minY=side,maxX=0,maxY=0;
        foreach(var p in points){minX=Math.Min(minX,p.X);minY=Math.Min(minY,p.Y);maxX=Math.Max(maxX,p.X);maxY=Math.Max(maxY,p.Y);}
        for(int y=Math.Max(0,(int)Math.Ceiling(minY));y<=Math.Min(side-1,(int)Math.Floor(maxY));y++)
        for(int x=Math.Max(0,(int)Math.Ceiling(minX));x<=Math.Min(side-1,(int)Math.Floor(maxX));x++)
        {
            var p=new P(x,y); bool inside=false,on=false;
            for(int i=0,j=points.Length-1;i<points.Length;j=i++)
            {
                P a=points[j],b=points[i],d=b-a,q=p-a;
                if(Math.Abs(Cross(d,q))<.0001 && q.X*d.X+q.Y*d.Y>=-.0001 && q.X*d.X+q.Y*d.Y<=d.X*d.X+d.Y*d.Y+.0001){on=true;break;}
                if((a.Y>y)!=(b.Y>y) && x<(b.X-a.X)*(y-a.Y)/(b.Y-a.Y)+a.X)inside=!inside;
            }
            if(on||inside)mask[y*side+x]=value;
        }
    }
    internal sealed class Template
    {
        internal bool[] Pixels;
        internal int Side,X0,Y0,X1,Y1;
    }
    internal static Template Build(int n,IList<WordDecoder.Edge> edges,int[] chosen, bool decorate = true)
    {
        int side=2*Margin+(n-1)*Pitch+1;
        var mask=new bool[side*side];
        var rays=new List<P>[n*n];
        var horizontal=new bool[n*n];var vertical=new bool[n*n];
        foreach(int index in chosen)
        {
            var e=edges[index];int x=(int)e.X,y=(int)e.Y,dx=(int)e.DX,dy=(int)e.DY;
            int a=y*n+x,b=(y+dy)*n+x+dx;
            if(rays[a]==null)rays[a]=new List<P>();if(rays[b]==null)rays[b]=new List<P>();
            var v=new P(dx,dy);rays[a].Add(v);rays[b].Add(v*(-1));
            P start=Node(x,y),end=Node(x+dx,y+dy),t=Normal(v);
            Paint(mask,side,true,start+t,end+t,end-t,start-t);
            if(dy==0)horizontal[a]=true;if(dx==0)vertical[a]=true;
        }
        var caps=new List<(P Centre,P Outward)>();
        for(int i=0;i<rays.Length;i++)
        {
            var list=rays[i];if(list==null)continue;P c=Node(i%n,i/n);
            list.Sort((a,b)=>Angle(a).CompareTo(Angle(b)));
            if(list.Count==1)
            {
                P v=list[0],t=Normal(v),cap=v*(-(v.X!=0&&v.Y!=0?10:Half));
                Paint(mask,side,true,c+t,c+t+cap,c-t+cap,c-t);continue;
            }
            if(decorate && list.Count==2)
            {
                P first=list[0],second=list[1];
                int gap=(Angle(second)-Angle(first)+8)%8;
                // Two rays at 45 degrees meet like a fork. Use the cardinal
                // stem's full width to cap the outside of that junction.
                if(gap==1||gap==7)
                {
                    P stem=first.X==0||first.Y==0?first:second;
                    caps.Add((c,stem*(-1)));
                }
            }
            for(int j=0;j<list.Count;j++)
            {
                P a=list[j],b=list[(j+1)%list.Count];
                if((Angle(b)-Angle(a)+8)%8<=4)continue;
                P u=Normal(a),v=Normal(b)*(-1);
                double cross=Cross(a,b);if(Math.Abs(cross)<.001)continue;
                P m=u+a*(Cross(v-u,b)/cross);
                var poly=new List<P>{new P(0,0),u,m,v};
                bool useX=Math.Abs(m.X)>=Math.Abs(m.Y);
                double axis=useX?m.X:m.Y;
                if(Math.Abs(axis)>2*Half)
                {
                    double sign=Math.Sign(axis),limit=2*Half;
                    var clip=new List<P>();
                    for(int k=0;k<poly.Count;k++)
                    {
                        P s=poly[k],t=poly[(k+1)%poly.Count];
                        double av=(useX?s.X:s.Y)*sign,bv=(useX?t.X:t.Y)*sign;
                        bool si=av<=limit,ti=bv<=limit;
                        if(si)clip.Add(s);
                        if(si!=ti)clip.Add(s+(t-s)*((limit-av)/(bv-av)));
                    }
                    poly=clip;
                }
                for(int k=0;k<poly.Count;k++)poly[k]=c+new P(Math.Round(poly[k].X),Math.Round(poly[k].Y));
                Paint(mask,side,true,poly.ToArray());
            }
        }
        var triangles=new List<P[]>();
        foreach(int index in chosen)
        {
            var e=edges[index];if(e.DX==0||e.DY==0)continue;
            int x=(int)e.X,y=(int)e.Y,a=y*n+x;
            P p=Node(x,y),q=Node(x+1,y+1);
            if(horizontal[a]&&vertical[a+1])triangles.Add(new[]{p,q,Node(x+1,y)});
            if(vertical[a]&&horizontal[a+n])triangles.Add(new[]{p,q,Node(x,y+1)});
        }
        foreach(var t in triangles)Paint(mask,side,true,t);
        if(decorate)GlyphJunctions.Apply(mask,side);
        // Match the protected triangular opening in the reference generator.
        foreach(var t in triangles)
        {
            P p=t[0],q=t[1],c=t[2],u=(p-c)*(1.0/Pitch),v=(q-c)*(1.0/Pitch);
            for(int span=16;span>=12;span--)
            {
                var opening=new List<int>();bool blocked=false;int high=12+span-1;
                for(int a=12;a<=high&&!blocked;a++)
                for(int b=12;b<=high;b++)
                {
                    if(a+b>Math.Min(2*high-span/2,47))continue;
                    P z=c+u*a+v*b;
                    foreach(int index in chosen)
                    {
                        var e=edges[index];P s=Node((int)e.X,(int)e.Y),d=new P(e.DX*Pitch,e.DY*Pitch);
                        for(int k=0;k<3;k++){P delta=z-(s+d*(.34+.16*k));if(delta.X*delta.X+delta.Y*delta.Y<=25){blocked=true;break;}}
                        bool tri=OnTriangle(s,s+d,t);
                        if(!tri && DistanceSquared(z,s,s+d)<=Half*Half)blocked=true;
                        if(blocked)break;
                    }
                    if(blocked)break;
                    opening.Add((int)z.Y*side+(int)z.X);
                }
                if(!blocked&&opening.Count>=128){foreach(int i in opening)mask[i]=false;break;}
            }
        }
        // The diagonal's normal has 10 pixels on each axis. Place the flat
        // end where its 45-degree edge meets the opposite side of the straight
        // stroke: 2*10 - Half. Only edit the tiny region behind the node;
        // the word-carrying samples are well inside the outgoing segments.
        foreach(var cap in caps)
        {
            const int diagonalHalf=10, capDepth=2*diagonalHalf-Half;
            P across=Normal(cap.Outward)*(1.0/Half);
            for(int q=0;q<=2*Half;q++)
            for(int d=-Half;d<=Half;d++)
            {
                P at=cap.Centre+cap.Outward*q+across*d;
                mask[(int)at.Y*side+(int)at.X]=q<=capDepth;
            }
        }
        if(decorate)GlyphDecorations.Apply(mask,side,n,edges,chosen);
        FillSmallGaps(mask,side,edges);
        var result=new Template{Pixels=mask,Side=side,X0=side,Y0=side,X1=-1,Y1=-1};
        for(int y=0;y<side;y++)for(int x=0;x<side;x++)if(mask[y*side+x])
        {result.X0=Math.Min(result.X0,x);result.Y0=Math.Min(result.Y0,y);result.X1=Math.Max(result.X1,x);result.Y1=Math.Max(result.Y1,y);}
        return result;
    }
    private static bool Same(P a,P b)=>a.X==b.X&&a.Y==b.Y;
    private static bool OnTriangle(P a,P b,P[] t)
    {
        bool aa=false,bb=false;foreach(P p in t){aa|=Same(a,p);bb|=Same(b,p);}return aa&&bb;
    }
    private static double DistanceSquared(P p,P a,P b)
    {
        P d=b-a,q=p-a;double l=d.X*d.X+d.Y*d.Y;
        double t=Math.Max(0,Math.Min(1,(q.X*d.X+q.Y*d.Y)/l));q=q-d*t;return q.X*q.X+q.Y*q.Y;
    }
    private static void FillSmallGaps(bool[] mask,int side,IList<WordDecoder.Edge> edges)
    {
        var seen=new bool[mask.Length];var queue=new int[mask.Length];var protect=new bool[mask.Length];
        foreach(var e in edges)for(int k=0;k<3;k++)
        {
            int cx=(int)Math.Round(Margin+(e.X+e.DX*(.34+.16*k))*Pitch),cy=(int)Math.Round(Margin+(e.Y+e.DY*(.34+.16*k))*Pitch);
            for(int dy=-5;dy<=5;dy++)for(int dx=-5;dx<=5;dx++)if(dx*dx+dy*dy<=25)protect[(cy+dy)*side+cx+dx]=true;
        }
        for(int i=0;i<mask.Length;i++)
        {
            if(mask[i]||seen[i])continue;
            int head=0,tail=0,x0=side,y0=side,x1=-1,y1=-1;bool blocked=false;
            queue[tail++]=i;seen[i]=true;
            while(head<tail)
            {
                int j=queue[head++],x=j%side,y=j/side;
                x0=Math.Min(x0,x);y0=Math.Min(y0,y);x1=Math.Max(x1,x);y1=Math.Max(y1,y);
                blocked|=protect[j]||x==0||y==0||x==side-1||y==side-1;
                for(int yy=Math.Max(0,y-1);yy<=Math.Min(side-1,y+1);yy++)
                for(int xx=Math.Max(0,x-1);xx<=Math.Min(side-1,x+1);xx++)
                {int z=yy*side+xx;if(!mask[z]&&!seen[z]){seen[z]=true;queue[tail++]=z;}}
            }
            if(!blocked&&(Math.Min(x1-x0+1,y1-y0+1)<16||tail<128))for(int j=0;j<tail;j++)mask[queue[j]]=true;
        }
    }
    internal static double Compare(Template t,bool[] observed,int w,int h,double x,double y,double pitch,double pitchY,int bx,int by,int ex,int ey,int observedCount)
    {
        double s=pitch/Pitch, tY=pitchY/Pitch;
        double best=Overlap(t,observed,w,h,x-Margin*s,y-Margin*tY,s,tY,observedCount);
        double sx=(double)(ex-bx)/Math.Max(1,t.X1-t.X0),sy=(double)(ey-by)/Math.Max(1,t.Y1-t.Y0);
        if(sx/sy>.83&&sx/sy<1.20&&sx/s>.83&&sx/s<1.20&&sy/tY>.83&&sy/tY<1.20)
            best=Math.Max(best,Overlap(t,observed,w,h,bx-t.X0*sx,by-t.Y0*sy,sx,sy,observedCount));
        return best;
    }
    private static double Overlap(Template t,bool[] observed,int w,int h,double ox,double oy,double sx,double sy,int observedCount)
    {
        int overlap=0,expectedCount=0;
        // Project the foreground bounds only. Observed ink outside these bounds
        // is still counted in the union. Cache horizontal projection per column.
        int x0=(int)Math.Floor(ox+(t.X0-.5)*sx),y0=(int)Math.Floor(oy+(t.Y0-.5)*sy);
        int x1=(int)Math.Ceiling(ox+(t.X1+.5)*sx),y1=(int)Math.Ceiling(oy+(t.Y1+.5)*sy);
        var columns=new int[x1-x0+1];
        for(int x=x0;x<=x1;x++)
        {
            int tx=(int)Math.Round((x-ox)/sx);
            columns[x-x0]=tx>=t.X0&&tx<=t.X1?tx:-1;
        }
        for(int y=y0;y<=y1;y++)
        {
            int ty=(int)Math.Round((y-oy)/sy);
            if(ty<t.Y0||ty>t.Y1)continue;
            int expectedRow=ty*t.Side, observedRow=y*w;
            bool visibleRow=(uint)y<(uint)h;
            for(int i=0;i<columns.Length;i++)
            {
                int tx=columns[i];
                if(tx<0||!t.Pixels[expectedRow+tx])continue;
                expectedCount++;
                int x=x0+i;
                if(visibleRow&&(uint)x<(uint)w&&observed[observedRow+x])overlap++;
            }
        }
        int union=expectedCount+observedCount-overlap;
        return union==0?0:(double)overlap/union;
    }
}
