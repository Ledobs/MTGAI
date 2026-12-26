using System.Numerics;

namespace DeckLab.Domain;

// Camera and reference images use the same luminance plane. A summed-area table makes
// every sample independent of preview resolution, including small expansion symbols.
public sealed class ScanFrame
{
    readonly int[] sums;
    public int Width { get; }
    public int Height { get; }

    public ScanFrame(int width,int height,ReadOnlySpan<int> argb)
    {
        if (width<40 || height<40 || (long)width*height>8000000 || argb.Length!=width*height)
            throw new ArgumentOutOfRangeException(nameof(width));
        Width=width;
        Height=height;
        sums=new int[(width+1)*(height+1)];
        int p=0;
        for(int y=1;y<=height;y++)
        {
            int total=0, offset=y*(width+1);
            for(int x=1;x<=width;x++)
            {
                int c=argb[p++];
                total+=(((c>>16)&255)*77+((c>>8)&255)*150+(c&255)*29)>>8;
                sums[offset+x]=sums[offset+x-width-1]+total;
            }
        }
    }

    internal float Sample(float x,float y,int r)
    {
        int cx=(int)MathF.Round(x),cy=(int)MathF.Round(y);
        int l=Math.Clamp(cx-r,0,Width-1),right=Math.Clamp(cx+r+1,l+1,Width);
        int top=Math.Clamp(cy-r,0,Height-1),bottom=Math.Clamp(cy+r+1,top+1,Height);
        int a=top*(Width+1),b=bottom*(Width+1);
        return (float)(sums[b+right]-sums[b+l]-sums[a+right]+sums[a+l])/((right-l)*(bottom-top));
    }
}

public record VisualHit(Guid Id,float Art,float Symbol,float Margin)
{
    // Similar art is reused across printings. Confirmation remains a user action.
    public bool ArtMatch => Art>=.84f && Margin>=.055f || Art>=.77f && Symbol>=.68f && Margin>=.025f;
    public bool SymbolMatch => ArtMatch && Symbol>=.67f;
}

// A reference is a contrast-normalized signature of the illustration and the small
// area to the right of the type line. No source photographs are stored in the index.
public sealed class CardVision
{
    const int W=12,H=10,SW=14,SH=12;
    const float Ratio=680f/488;
    readonly List<Reference> cards=[];
    public int Count => cards.Count;
    record Reference(Guid Id,float[] Art,float[] Coarse,float[] Symbol);
    readonly record struct Pose(float X,float Y,float Width,float Angle)
    {
        public (float X,float Y) Transform(float dx,float dy)
            => (X+Width*(dx-Angle*dy),Y+Width*(dy+Angle*dx));
    }

    static float Normalize(Span<float> v)
    {
        float sum=0;
        foreach(float x in v) sum+=x;
        float mean=sum/v.Length, energy=0;
        for(int i=0;i<v.Length;i++) { v[i]-=mean; energy+=v[i]*v[i]; }
        float norm=MathF.Sqrt(energy);
        if (norm>0) for(int i=0;i<v.Length;i++) v[i]/=norm;
        return norm/MathF.Sqrt(v.Length);
    }

    static float Dot(ReadOnlySpan<float> a,ReadOnlySpan<float> b)
    {
        int i=0;
        float score=0;
        for(;i<=a.Length-Vector<float>.Count;i+=Vector<float>.Count)
            score+=Vector.Dot(new Vector<float>(a[i..]),new Vector<float>(b[i..]));
        for(;i<a.Length;i++) score+=a[i]*b[i];
        return score;
    }

    static float Region(ScanFrame f,Pose p,Span<float> dest,int cols,int rows,float width,float height)
    {
        float dx=width/cols,dy=height/rows;
        int r=(int)(Math.Min(dx,dy)*p.Width*.48f);
        for(int y=0,k=0;y<rows;y++)
        for(int x=0;x<cols;x++)
        {
            var (u,v)=p.Transform((x+.5f-cols*.5f)*dx,(y+.5f-rows*.5f)*dy);
            dest[k++]=f.Sample(u,v,r);
        }
        // Suppress the broad cast shadow of a phone or lamp on the illustration.
        // Keep the symbol patch untouched, including its metallic highlight.
        if (width>.5f)
        {
            for(int x=0;x<cols;x++)
            {
                float mean=0;
                for(int i=x;i<dest.Length;i+=cols) mean+=dest[i];
                mean/=rows;
                float gain=160/(mean+60);
                for(int i=x;i<dest.Length;i+=cols) dest[i]=(dest[i]-.85f*mean)*gain;
            }
        }
        return Normalize(dest);
    }

    static float Art(ScanFrame f,Pose p,Span<float> dest,bool coarse=false) =>
        Region(f,p,dest,coarse?W/2:W,coarse?H/2:H,.73f,.54f);
    static float Symbol(ScanFrame f,Pose p,Span<float> dest) =>
        Region(f,p,dest,SW,SH,.062f,.051f);

    public void AddClassic(Guid id,ScanFrame f)
    {
        var pose=new Pose(f.Width*.5f,f.Height*.32f,f.Width,0);
        float[] art=new float[W*H],coarse=new float[W*H/4],symbol=new float[SW*SH];
        Art(f,pose,art);
        Art(f,pose,coarse,true);
        Symbol(f,pose with { X=f.Width*.86f,Y=f.Height*.573f },symbol);
        cards.Add(new(id,art,coarse,symbol));
    }

    public void Save(Stream output)
    {
        using var writer=new BinaryWriter(output,System.Text.Encoding.UTF8,true);
        writer.Write("RPL-V1");
        writer.Write(cards.Count);
        foreach(var c in cards)
        {
            writer.Write(c.Id.ToByteArray());
            foreach(float value in c.Art.Concat(c.Coarse).Concat(c.Symbol))
                writer.Write((sbyte)Math.Clamp(MathF.Round(value*260),-127,127));
        }
    }

    public static CardVision Load(Stream input)
    {
        using var reader=new BinaryReader(input,System.Text.Encoding.UTF8,true);
        if(reader.ReadString()!="RPL-V1") throw new InvalidDataException();
        int count=reader.ReadInt32();
        if(count is <1 or >5000) throw new InvalidDataException();
        float[] Read(int size)
        {
            var values=new float[size];
            for(int i=0;i<size;i++) values[i]=reader.ReadSByte();
            Normalize(values);
            return values;
        }
        var index=new CardVision();
        for(int i=0;i<count;i++)
            index.cards.Add(new(new Guid(reader.ReadBytes(16)),Read(W*H),Read(W*H/4),Read(SW*SH)));
        return index;
    }

    public VisualHit? Find(ScanFrame frame,CancellationToken token=default)
    {
        if(cards.Count==0) return null;
        float max=Math.Min(frame.Width,frame.Height/Ratio);
        var best=new (float Score,Pose Pose)[cards.Count];
        Span<float> grid=stackalloc float[W*H/4];
        // Search over size, translation and slight rotation. The card can occupy
        // as little as half the guide. Optimize only the strongest short list.
        for(float width=max*1.07f;width>=max*.42f;width*=.87f)
        {
            token.ThrowIfCancellationRequested();
            float step=width*.065f;
            float xRange=Math.Min(frame.Width*.28f,Math.Max(step,(frame.Width-width)*.5f+step));
            float yRange=Math.Min(frame.Height*.24f,Math.Max(step,(frame.Height-width*Ratio)*.5f+step));
            for(int i=-(int)(xRange/step);i<=(int)(xRange/step);i++)
            for(int j=-(int)(yRange/step);j<=(int)(yRange/step);j++)
            {
                var pose=new Pose(frame.Width*.5f+i*step,frame.Height*.5f-width*.18f*Ratio+j*step,width,0);
                if(Art(frame,pose,grid,true)<6) continue;
                for(int k=0;k<cards.Count;k++)
                {
                    float score=Dot(grid,cards[k].Coarse);
                    if(score>best[k].Score) best[k]=(score,pose);
                }
            }
        }

        float first=0,second=0;
        Reference? winner=null;
        Pose location=default;
        foreach(int k in Enumerable.Range(0,cards.Count).OrderByDescending(k=>best[k].Score).Take(10))
        {
            token.ThrowIfCancellationRequested();
            if(best[k].Score<.54f) break;
            var (score,pose)=Refine(frame,cards[k],best[k].Pose);
            if(score>first) { second=first;first=score;winner=cards[k];location=pose; }
            else second=Math.Max(second,score);
        }
        if(winner==null || first<.68f) return null;
        float icon=FindSymbol(frame,winner,location);
        return new(winner.Id,first,icon,first-second);
    }

    static (float,Pose) Refine(ScanFrame f,Reference c,Pose start)
    {
        float high=0;
        Pose best=start;
        Span<float> buffer=stackalloc float[W*H];
        for(float step=.032f;step>.003f;step*=.5f)
        {
            Pose p=best;
            for(int i=-1;i<=1;i++)
            for(int j=-1;j<=1;j++)
            for(int s=-1;s<=1;s++)
            for(int a=-1;a<=1;a++)
            {
                var test=new Pose(p.X+i*p.Width*step,p.Y+j*p.Width*step,p.Width*(1+s*step*2),p.Angle+a*step*2.5f);
                if(Art(f,test,buffer)<6) continue;
                float value=Dot(buffer,c.Art);
                if(value>high) { high=value;best=test; }
            }
        }
        return (high,best);
    }

    static float FindSymbol(ScanFrame f,Reference c,Pose p)
    {
        var (x,y)=p.Transform(.36f,.253f*Ratio);
        float best=0;
        Span<float> sample=stackalloc float[SW*SH];
        for(int i=-9;i<=9;i++)
        for(int j=-9;j<=9;j++)
        for(int s=-1;s<=1;s++)
        {
            var test=new Pose(x+i*p.Width*.003f,y+j*p.Width*.003f,p.Width*(1+.07f*s),p.Angle);
            if(Symbol(f,test,sample)>=14) best=Math.Max(best,Dot(sample,c.Symbol));
        }
        return best;
    }
}
