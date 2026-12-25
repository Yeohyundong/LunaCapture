using System.IO;
using System.Numerics;

namespace LunaCapture.Imaging;

// Straight BGRA in memory and on the pipe. WPF only premultiplies for display.
internal sealed partial record Pixels(int W, int H, byte[] Data)
{
    public const int Limit = 33_554_432;
    public static int Bytes(int w, int h)
    {
        if (w is < 1 or > 32767 || h is < 1 or > 32767 || (long)w * h > Limit)
            throw new InvalidDataException(T("이미지가 너무 커요. 한 변 32,767px, 전체 3,355만 픽셀까지 열 수 있어요.", "The image is too large. Up to 32,767 px per side and 33.55 million pixels in total."));
        return w * h * 4;
    }

    public static byte Byte(float v) => (byte)Math.Clamp((int)(v+0.5f),0,255);

    // High quality bicubic interpolation. Filter premultiplied colors to keep translucent edges clean.
    public Pixels Resize(int w, int h)
    {
        if (w == W && h == H) return this;
        var result = new byte[Bytes(w,h)];
        ResizeWeights[] xs = Axis(W,w), ys = Axis(H,h);
        // Reuse horizontal rows for consecutive scanlines. Avoid a potentially large W x h buffer.
        var cache = new Dictionary<int,float[]>();
        var pool = new Stack<float[]>();
        var sum = new float[w*4];
        for (int y=0;y<h;y++)
        {
            var (start,weights) = ys[y];
            foreach (int old in cache.Keys)
                if (old < start) { pool.Push(cache[old]); cache.Remove(old); }
            Array.Clear(sum);
            for (int j=0;j<weights.Length;j++)
            {
                int row = start+j;
                if (!cache.TryGetValue(row, out var filtered))
                {
                    filtered = pool.Count > 0 ? pool.Pop() : new float[w*4];
                    for (int x=0;x<w;x++)
                    {
                        var (left,taps) = xs[x];
                        float b=0,g=0,r=0,a=0;
                        int pos=(row*W+left)*4;
                        foreach(float weight in taps)
                        {
                            float alpha=Data[pos+3]*weight;
                            b+=alpha*Data[pos]; g+=alpha*Data[pos+1]; r+=alpha*Data[pos+2]; a+=alpha;
                            pos+=4;
                        }
                        filtered[4*x]=b; filtered[4*x+1]=g; filtered[4*x+2]=r; filtered[4*x+3]=a;
                    }
                    if (y+1 < h && row >= ys[y+1].Start) cache[row]=filtered;
                    else pool.Push(filtered);
                }
                float f=weights[j];
                for(int i=0;i<sum.Length;i++) sum[i]+=filtered[i]*f;
            }
            for(int i=0;i<sum.Length;i+=4)
            {
                int offset=y*w*4+i;
                float a=sum[i+3];
                result[offset+3]=Byte(a);
                if (a<=.49f) continue;
                for (int c=0;c<3;c++) result[offset+c]=Byte(sum[i+c]/a);
            }
        }
        return new(w,h,result);
    }

    // 확대한 결과의 윤곽과 질감을 밝기에서만 약하게 살린다. 잔잔한 노이즈는 거의 건드리지 않는다.
    public void Sharpen(int scale)
    {
        const int band=256;
        // 4배 결과 기준의 흐림 크기, 세기, 노이즈 기준
        (float[] Taps,float Amount,float Core)[] passes=
            [(Gauss(1.8f*scale/4),.225f,3),(Gauss(5f*scale/4),.25f,2)];
        var luma=new byte[W*H];
        for(int i=0;i<luma.Length;i++)
            luma[i]=Byte(.114f*Data[i*4]+.587f*Data[i*4+1]+.299f*Data[i*4+2]);
        int most=passes.Max(p=>p.Taps.Length/2);
        var rows=new float[(band+2*most)*W];
        var padded=new float[W+2*most];
        var sum=new float[W];
        var change=new float[band*W];
        for(int top=0;top<H;top+=band)
        {
            int count=Math.Min(band,H-top);
            Array.Clear(change);
            foreach(var (taps,amount,core) in passes)
            {
                int radius=taps.Length/2;
                for(int k=0;k<count+2*radius;k++)
                {
                    int row=Math.Clamp(top-radius+k,0,H-1)*W;
                    for(int x=0;x<W+2*radius;x++) padded[x]=luma[row+Math.Clamp(x-radius,0,W-1)];
                    var line=rows.AsSpan(k*W,W);
                    line.Clear();
                    for(int j=0;j<taps.Length;j++) AddScaled(line,padded.AsSpan(j,W),taps[j]);
                }
                for(int y=0;y<count;y++)
                {
                    Array.Clear(sum);
                    for(int j=0;j<taps.Length;j++) AddScaled(sum,rows.AsSpan((y+j)*W,W),taps[j]);
                    int at=(top+y)*W;
                    for(int x=0;x<W;x++)
                    {
                        float edge=luma[at+x]-sum[x], power=edge*edge;
                        // 윤곽 양쪽의 테두리가 두드러지지 않도록 변화량에 상한을 둔다.
                        change[y*W+x]+=12*MathF.Tanh(edge*power/(power+core*core)*amount/12);
                    }
                }
            }
            for(int i=0;i<count*W;i++)
            {
                int pos=(top*W+i)*4;
                if(Data[pos+3]==0) continue;
                for(int c=0;c<3;c++) Data[pos+c]=Byte(Data[pos+c]+change[i]);
            }
        }
    }

    static float[] Gauss(float sigma)
    {
        int radius=(int)MathF.Ceiling(3*sigma);
        var taps=new float[2*radius+1];
        for(int i=0;i<taps.Length;i++) taps[i]=MathF.Exp(-(i-radius)*(i-radius)/(2*sigma*sigma));
        float sum=taps.Sum();
        for(int i=0;i<taps.Length;i++) taps[i]/=sum;
        return taps;
    }

    static void AddScaled(Span<float> target,ReadOnlySpan<float> source,float weight)
    {
        int i=0, step=Vector<float>.Count;
        for(;i<=target.Length-step;i+=step)
            (new Vector<float>(target[i..])+new Vector<float>(source[i..])*weight).CopyTo(target[i..]);
        for(;i<target.Length;i++) target[i]+=source[i]*weight;
    }

    readonly record struct ResizeWeights(int Start, float[] Taps);
    static ResizeWeights[] Axis(int source,int dest)
    {
        var result = new ResizeWeights[dest];
        double scale=(double)source/dest, kernel=Math.Max(1,scale);
        for(int i=0;i<dest;i++)
        {
            double pos=(i+.5)*scale-.5;
            int start=Math.Max(0,(int)Math.Ceiling(pos-2*kernel));
            int end=Math.Min(source-1,(int)Math.Floor(pos+2*kernel));
            float[] taps=new float[end-start+1];
            float sum=0;
            for(int k=0;k<taps.Length;k++)
            {
                double x=Math.Abs((start+k-pos)/kernel);
                double f=x<1 ? (1.5*x-2.5)*x*x+1 : ((-.5*x+2.5)*x-4)*x+2;
                sum+=taps[k]=(float)f;
            }
            for(int k=0;k<taps.Length;k++) taps[k]/=sum;
            result[i]=new(start,taps);
        }
        return result;
    }
}
