using System.Buffers.Binary;
namespace GimDvr.AndroidApp;
public sealed class NativePcm
{
    readonly double ratio;
    double weighted,weight;
    int offset;
    byte[] frame=new byte[320];
    byte? pending;
    public NativePcm(int inputRate){if(inputRate<8000||inputRate>192000)throw new ArgumentOutOfRangeException(nameof(inputRate));ratio=inputRate/8000d;}
    public void Feed(ReadOnlySpan<byte> bytes,Action<byte[]> emit)
    {
        var i=0;
        if(pending is {} low&&bytes.Length>0){Sample((short)(low|bytes[0]<<8),emit);pending=null;i=1;}
        for(;i+1<bytes.Length;i+=2)Sample(BinaryPrimitives.ReadInt16LittleEndian(bytes.Slice(i,2)),emit);
        if(i<bytes.Length)pending=bytes[i];
    }
    void Sample(short sample,Action<byte[]> emit)
    {
        var left=1d;
        while(left>1e-9)
        {
            var part=Math.Min(left,ratio-weight);weighted+=sample*part;weight+=part;left-=part;
            if(weight>=ratio-1e-9)
            {
                var output=(short)Math.Clamp((int)Math.Round(weighted/ratio),short.MinValue,short.MaxValue);
                BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(offset,2),output);offset+=2;weighted=weight=0;
                if(offset==frame.Length){emit(frame);frame=new byte[320];offset=0;}
            }
        }
    }
}
