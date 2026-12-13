using System;
using System.Collections.Generic;
using System.Numerics;

namespace GlyphScannerTest;

// Rotation-safe codebook. The lattice has descending diagonals only, and
// a codeword must include one. A quarter-turn can therefore only be read
// after it is turned back to a descending-diagonal view. The remaining
// two views are paired and share one dense rank.
internal static class GlyphRotationCodebook
{
    private const int Required = 31; // left, right, top, bottom and a diagonal
    private static readonly object gate = new object();
    private static readonly Dictionary<int, Grid> grids = new Dictionary<int, Grid>();
    private static readonly BigInteger[] powers = new BigInteger[65];
    private static readonly BigInteger[] totals = new BigInteger[65];
    private static readonly int[] gridByLength = new int[65];

    static GlyphRotationCodebook()
    {
        powers[0] = BigInteger.One;
        for (int i=1;i<powers.Length;i++)
        {
            powers[i] = powers[i-1]*26;
            totals[i] = totals[i-1]+powers[i];
        }
    }

    private static Grid At(int n)
    {
        if (!grids.TryGetValue(n,out var grid)) grids.Add(n,grid=new Grid(n));
        return grid;
    }

    private static int GridFor(int length)
    {
        int known=gridByLength[length];
        if(known!=0)return known;
        int n=3;
        while(At(n).Capacity<totals[length])n++;
        return gridByLength[length]=n;
    }

    internal static int[] Encode(string word,out int n)
    {
        if(string.IsNullOrEmpty(word)||word.Length>64)throw new ArgumentException("Expected 1 to 64 uppercase letters.");
        BigInteger raw=0;
        foreach(char c in word)
        {
            if(c<'A'||c>'Z')throw new ArgumentException("Expected uppercase A-Z.");
            raw=raw*26+c-'A';
        }
        lock(gate)
        {
            n=GridFor(word.Length);
            var g=At(n);
            return g.Unrank(((raw+totals[word.Length-1])*g.Multiplier+g.Offset)%g.Capacity);
        }
    }

    internal static string Decode(int n,int size,int[] chosen)
    {
        if(n<3||n>16||chosen==null)return null;
        lock(gate)
        {
            var g=At(n);
            if(size!=g.Edges||chosen.Length!=g.Ink)return null;
            if(!g.TryRank(chosen,out var rank))return null;
            rank=((rank-g.Offset)*g.Inverse%g.Capacity+g.Capacity)%g.Capacity;
            int length=1;
            while(length<totals.Length && rank>=totals[length])length++;
            if(length==totals.Length||GridFor(length)!=n)return null;
            rank-=totals[length-1];
            var text=new char[length];
            for(int i=length-1;i>=0;i--)
            {
                rank=BigInteger.DivRem(rank,26,out var digit);
                text[i]=(char)('A'+(int)digit);
            }
            return new string(text);
        }
    }

    // For deterministic verification and unit tests. No decoder heuristics.
    internal static BigInteger Capacity(int n) { lock(gate)return At(n).Capacity; }
    internal static int[] HalfTurn(int n,int[] indices)
    {
        lock(gate)
        {
            var g=At(n);
            var result=new int[indices.Length];
            for(int i=0;i<indices.Length;i++)result[i]=g.Rotated[indices[i]];
            Array.Sort(result);
            return result;
        }
    }

    private sealed class Grid
    {
        private struct Pair
        {
            internal int A,B;
            internal int AFlags,BFlags;
        }
        private readonly Pair[] pairs;
        private readonly int[] available,countSize;
        private readonly Dictionary<int,BigInteger> memo=new Dictionary<int,BigInteger>();
        internal readonly int[] Rotated;
        internal readonly int Edges,Ink;
        internal readonly BigInteger Capacity,Multiplier,Offset,Inverse;
        private readonly int remainingWidth;

        internal Grid(int n)
        {
            var edges=WordDecoder.Edges(n);
            Edges=edges.Count;
            Ink=(42*Edges+50)/100;
            remainingWidth=Ink+1;
            Rotated=new int[Edges];
            var byEndpoints=new Dictionary<int,int>();
            int Key(int i,int j) => Math.Min(i,j)*n*n+Math.Max(i,j);
            int Point(float x,float y)=>(int)y*n+(int)x;
            int[] flags=new int[Edges];
            for(int i=0;i<Edges;i++)
            {
                var e=edges[i];
                int x=(int)e.X,y=(int)e.Y,u=x+(int)e.DX,v=y+(int)e.DY;
                byEndpoints.Add(Key(Point(x,y),Point(u,v)),i);
                flags[i]=(x==0||u==0?1:0)|(x==n-1||u==n-1?2:0)|
                    (y==0||v==0?4:0)|(y==n-1||v==n-1?8:0)|(u!=x&&v!=y?16:0);
            }
            var seen=new bool[Edges];
            var list=new List<Pair>();
            for(int i=0;i<Edges;i++)
            {
                var e=edges[i];
                int j=byEndpoints[Key(Point(n-1-e.X,n-1-e.Y),Point(n-1-e.X-e.DX,n-1-e.Y-e.DY))];
                Rotated[i]=j;
                if(seen[i])continue;
                seen[i]=seen[j]=true;
                list.Add(new Pair { A=i,B=j==i?-1:j,AFlags=flags[i],BFlags=j==i?0:flags[j] });
            }
            pairs=list.ToArray();
            available=new int[pairs.Length+1];
            countSize=new int[pairs.Length+1];
            for(int i=pairs.Length-1;i>=0;i--)
            {
                var p=pairs[i];
                available[i]=available[i+1]|p.AFlags|p.BFlags;
                countSize[i]=countSize[i+1]+(p.B<0?1:2);
            }
            Capacity=Count(0,Ink,Required,false);
            if(Capacity<=1)throw new InvalidOperationException("Insufficient rotation-safe glyphs.");
            BigInteger m=Capacity*61803398875L/100000000000L;
            while(BigInteger.GreatestCommonDivisor(m,Capacity)!=1)m++;
            Multiplier=m;
            Offset=Capacity*3141592653L/100000000000L;
            Inverse=ModInverse(Multiplier,Capacity);
        }

        private static bool Allowed(Pair p,int state,bool chosenSide) =>
            p.B<0 ? state<2 : chosenSide||state!=2;
        private static int Cost(int state) => state==3?2:state==0?0:1;
        private static int Flags(Pair p,int state)=>((state&1)!=0?p.AFlags:0)|((state&2)!=0?p.BFlags:0);
        private static bool Side(Pair p,int state,bool previous)=>previous||(p.B>=0&&(state==1||state==2));

        private BigInteger Count(int i,int ink,int needed,bool side)
        {
            if(ink<0||ink>countSize[i]||(needed&~available[i])!=0)return BigInteger.Zero;
            if(ink==0)return needed==0?BigInteger.One:BigInteger.Zero;
            // Once the representative and whole footprint are fixed, the
            // tail is an ordinary combination, not an enumerated shape set.
            if(needed==0&&side)return WordDecoder.Choose(countSize[i],ink);
            if(i==pairs.Length)return BigInteger.Zero;
            int key=(((i*remainingWidth+ink)*32+needed)<<1)|(side?1:0);
            if(memo.TryGetValue(key,out var cached))return cached;
            var p=pairs[i];
            BigInteger total=0;
            for(int s=0;s<4;s++)
                if(Allowed(p,s,side))total+=Count(i+1,ink-Cost(s),needed&~Flags(p,s),Side(p,s,side));
            memo.Add(key,total);
            return total;
        }

        internal int[] Unrank(BigInteger rank)
        {
            int availableInk=Ink,needed=Required;
            bool side=false;
            var selected=new List<int>(Ink);
            for(int i=0;i<pairs.Length;i++)
            {
                var p=pairs[i];
                for(int s=0;s<4;s++)
                {
                    if(!Allowed(p,s,side))continue;
                    int ink=availableInk-Cost(s),next=needed&~Flags(p,s);
                    bool selectedSide=Side(p,s,side);
                    BigInteger group=Count(i+1,ink,next,selectedSide);
                    if(rank>=group){rank-=group;continue;}
                    if((s&1)!=0)selected.Add(p.A);
                    if((s&2)!=0)selected.Add(p.B);
                    availableInk=ink;needed=next;side=selectedSide;
                    break;
                }
            }
            if(availableInk!=0||needed!=0||rank!=0)throw new InvalidOperationException("Rotation-safe glyph rank out of range.");
            selected.Sort();
            return selected.ToArray();
        }

        internal bool TryRank(int[] chosen,out BigInteger rank)
        {
            rank=0;
            var set=new bool[Edges];
            foreach(int e in chosen)
            {
                if((uint)e>=(uint)Edges||set[e])return false;
                set[e]=true;
            }
            bool flip=false;
            foreach(var p in pairs)
            {
                if(p.B<0||set[p.A]==set[p.B])continue;
                flip=set[p.B];
                break;
            }
            int ink=Ink,needed=Required;
            bool side=false;
            for(int i=0;i<pairs.Length;i++)
            {
                var p=pairs[i];
                int x=flip&&p.B>=0?p.B:p.A,y=flip&&p.B>=0?p.A:p.B;
                int state=(set[x]?1:0)|(y>=0&&set[y]?2:0);
                for(int s=0;s<state;s++)
                    if(Allowed(p,s,side))rank+=Count(i+1,ink-Cost(s),needed&~Flags(p,s),Side(p,s,side));
                ink-=Cost(state);needed&=~Flags(p,state);side=Side(p,state,side);
            }
            return ink==0&&needed==0;
        }
    }

    private static BigInteger ModInverse(BigInteger a,BigInteger modulus)
    {
        BigInteger t=0,nextT=1,r=modulus,nextR=a;
        while(nextR!=0)
        {
            var q=r/nextR;
            var oldT=t; t=nextT; nextT=oldT-q*nextT;
            var oldR=r; r=nextR; nextR=oldR-q*nextR;
        }
        return (t%modulus+modulus)%modulus;
    }
}
