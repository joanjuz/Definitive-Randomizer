using System.IO;
using pk3DS.Core.CTR;
using ThreeDS.Progressive.Services;

/// <summary>The fast codec and the in-memory archives against the reference implementation, and the safety net for unexpected errors.</summary>
internal static class CodecChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var random=new Random(20261226);
        bool same=true,packed=true;int valid=0,broken=0;
        for(int n=0;n<400;n++)
        {
            byte[] plain=Sample(random,n%5,1+random.Next(n%10==0?90000:5000));
            using var stream=new MemoryStream();LZSS.Compress(new MemoryStream(plain),plain.Length,stream,original:true);byte[] encoded=stream.ToArray();
            packed&=encoded.AsSpan().SequenceEqual(SlowCompress(plain));
            same&=Same(encoded)&&LZSS.TryDecompress(encoded)!.AsSpan().SequenceEqual(plain);valid++;
            // Cut, padded and corrupted files: both must accept or refuse the same ones.
            byte[] cut=encoded[..random.Next(encoded.Length)],padded=[..encoded,..new byte[random.Next(9)]],bad=(byte[])encoded.Clone();
            for(int k=0;k<3;k++)bad[random.Next(bad.Length)]^=(byte)(1<<random.Next(8));
            foreach(var data in new[]{cut,padded,bad}){same&=Same(data);broken++;}
        }
        for(int n=0;n<3000;n++){byte[] noise=new byte[random.Next(40)];random.NextBytes(noise);if(noise.Length>0)noise[0]=0x11;if(noise.Length>3&&n%2==0)noise[1]=noise[2]=noise[3]=0;if(noise.Length>7)noise[6]=noise[7]=0;same&=Same(noise);broken++;}
        check(packed,"PERF: the compressor writes the same bytes as the original search");
        check(same,$"PERF: the in-memory decoder matches the stream one ({valid} complete and {broken} damaged files)");
        foreach(int version in new[]{0x0400,0x0600})
        {
            byte[][] files=Enumerable.Range(0,40).Select(i=>Sample(random,i%5,i==7?0:1+random.Next(3000))).ToArray();
            for(int i=0;i<files.Length;i+=3)if(files[i].Length>0){using var s=new MemoryStream();LZSS.Compress(new MemoryStream(files[i]),files[i].Length,s,original:true);files[i]=s.ToArray();}
            foreach(var f in files)if(f.Length>0&&f[0]==0x11&&LZSS.TryDecompress(f) is null)f[0]=0x12;
            var archive=GARC.PackGARC(files,version,4);
            var read=new GARC.MemGARC(Bytes(archive)).Files;
            check(read.Zip(files).All(p=>p.First.AsSpan().SequenceEqual(p.Second)),$"PERF: archive {version:X4} keeps every file");
            byte[] source=Bytes(archive);
            var one=new GARC.LazyGARC((byte[])source.Clone());var many=new GARC.LazyGARC((byte[])source.Clone());
            many.Preload(Enumerable.Range(-1,files.Length+2));
            check(Enumerable.Range(0,files.Length).All(i=>one[i].AsSpan().SequenceEqual(many[i])),$"PERF: archive {version:X4} read at once is the same as one by one");
            check(one.Save().AsSpan().SequenceEqual(source),$"PERF: archive {version:X4} without edits is saved unchanged");
            foreach(var lazy in new[]{one,many}){byte[] edited=(byte[])lazy[9].Clone();edited[0]^=1;lazy[9]=edited;}
            check(one.Save().AsSpan().SequenceEqual(many.Save()),$"PERF: archive {version:X4} edited the same way gives the same bytes");
        }
        Errors(check);
    }
    private static void Errors(Action<bool,string> check)
    {
        string folder=Path.Combine(Path.GetTempPath(),"dr-errors-"+Guid.NewGuid().ToString("N"));
        try
        {
            var now=new DateTime(2026,12,26,10,0,0);var errors=new UnexpectedErrors(Path.Combine(folder,"logs","errors.log"),()=>now);
            var failure=new InvalidOperationException("fallo de prueba");
            check(errors.Log("ventana",failure)&&File.ReadAllText(errors.FilePath).Contains("fallo de prueba",StringComparison.Ordinal),"ERRORS: an unexpected error is written to the local log");
            check(errors.Describe(failure,true).Contains(errors.FilePath,StringComparison.Ordinal)&&!errors.Describe(failure,false).Contains(errors.FilePath,StringComparison.Ordinal),"ERRORS: the message names the log only when it was written");
            check(Enumerable.Range(0,3).All(_=>errors.CanContinue(failure))&&!errors.CanContinue(failure),"ERRORS: an error that keeps coming back closes the program");
            now=now.AddMinutes(1);
            check(errors.CanContinue(failure)&&!errors.CanContinue(new OutOfMemoryException()),"ERRORS: a later isolated error goes on; running out of memory does not");
        }
        finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
    }
    private static byte[] Bytes(GARC.MemGARC archive)=>(byte[])typeof(GARC.MemGARC).GetField("Data",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(archive)!;
    private static byte[] Sample(Random random,int kind,int length)
    {
        byte[] data=new byte[length];
        switch(kind)
        {
            case 0:random.NextBytes(data);break;
            case 1:break;
            case 2:for(int i=0;i<length;i++)data[i]=(byte)random.Next(3);break;
            case 3:for(int i=0;i<length;i++)data[i]=(byte)(i%37);break;
            default:for(int i=0;i<length;i++)data[i]=i>50&&random.Next(20)>0?data[i-1-random.Next(50)]:(byte)random.Next(256);break;
        }
        return data;
    }
    private static bool Same(byte[] data)
    {
        byte[]? expected;
        try{using var output=new MemoryStream();LZSS.Decompress(new MemoryStream(data),data.Length,output);expected=output.ToArray();}
        catch(Exception){expected=null;}
        byte[]? actual=LZSS.TryDecompress(data);
        return expected is null?actual is null:actual is not null&&expected.AsSpan().SequenceEqual(actual);
    }
    /// <summary>The original exhaustive search, written plainly: the first longest block at 1 to 4096 bytes back.</summary>
    private static byte[] SlowCompress(byte[] data)
    {
        var output=new List<byte>{0x11,(byte)data.Length,(byte)(data.Length>>8),(byte)(data.Length>>16)};
        int at=0;
        while(at<data.Length)
        {
            int flags=output.Count;output.Add(0);
            for(int block=0;block<8&&at<data.Length;block++)
            {
                int window=Math.Min(at,0x1000),limit=Math.Min(data.Length-at,0x10110),best=0,back=0;
                for(int i=0;i<window-1;i++)
                {
                    int n=0;while(n<limit&&data[at-window+i+n]==data[at+n])n++;
                    if(n>best){best=n;back=window-i;if(n==limit)break;}
                }
                if(best<3){output.Add(data[at++]);continue;}
                at+=best;output[flags]|=(byte)(0x80>>block);int d=back-1;
                if(best>0x110){int l=best-0x111;output.Add((byte)(0x10|(l>>12&15)));output.Add((byte)(l>>4));output.Add((byte)(l<<4&0xF0|d>>8));}
                else if(best>0x10){int l=best-0x11;output.Add((byte)(l>>4));output.Add((byte)(l<<4&0xF0|d>>8));}
                else output.Add((byte)(best-1<<4|d>>8));
                output.Add((byte)d);
            }
        }
        return output.ToArray();
    }
}
