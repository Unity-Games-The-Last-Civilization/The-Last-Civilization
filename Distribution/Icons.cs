using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Linq;
using System.Drawing;

class Icons {
    delegate bool NameProc(IntPtr m, int type, IntPtr name, IntPtr data);
    delegate bool LangProc(IntPtr m, int type, IntPtr name, ushort lang, IntPtr data);
    const string K = "kernel32.dll";
    [DllImport(K,CharSet=CharSet.Unicode)] static extern IntPtr LoadLibraryEx(string file,IntPtr reserved,uint flags);
    [DllImport(K)] static extern bool FreeLibrary(IntPtr m);
    [DllImport(K,CharSet=CharSet.Unicode)] static extern bool EnumResourceNames(IntPtr m,int type,NameProc cb,IntPtr data);
    [DllImport(K,CharSet=CharSet.Unicode)] static extern bool EnumResourceLanguages(IntPtr m,int type,IntPtr id,LangProc cb,IntPtr data);
    [DllImport(K,CharSet=CharSet.Unicode)] static extern IntPtr BeginUpdateResource(string file,bool clear);
    [DllImport(K,CharSet=CharSet.Unicode)] static extern bool UpdateResource(IntPtr h,int type,IntPtr id,ushort lang,byte[] data,int len);
    [DllImport(K,CharSet=CharSet.Unicode)] static extern bool EndUpdateResource(IntPtr h,bool discard);
    [DllImport(K,CharSet=CharSet.Unicode)] static extern IntPtr FindResourceEx(IntPtr m,int type,IntPtr id,ushort lang);
    [DllImport(K)] static extern IntPtr LoadResource(IntPtr m,IntPtr r);
    [DllImport(K)] static extern IntPtr LockResource(IntPtr h);
    [DllImport(K)] static extern int SizeofResource(IntPtr m,IntPtr r);
    static void Check(bool ok) { if(!ok) throw new InvalidDataException("PE / icon verification failed"); }
    static byte[] Read(IntPtr m,int type,IntPtr id,ushort lang) {
        var r=FindResourceEx(m,type,id,lang);
        Check(r!=IntPtr.Zero);
        byte[] b=new byte[SizeofResource(m,r)];
        Marshal.Copy(LockResource(LoadResource(m,r)),b,0,b.Length);
        return b;
    }
    static void Main(string[] args) {
        string file=args[1];
        using(var pe=new BinaryReader(File.OpenRead(file))) {
            pe.BaseStream.Position=0x3c;
            pe.BaseStream.Position=pe.ReadInt32();
            Check(pe.ReadUInt32()==0x4550 && pe.ReadUInt16()==0x8664);
        }
        var ico=File.ReadAllBytes(args[0]);
        Check(BitConverter.ToUInt16(ico,4)==6);
        var images=new Dictionary<int,byte[]>();
        var group=new MemoryStream();
        var writer=new BinaryWriter(group);
        writer.Write(ico,0,6);
        for(int i=0;i<6;i++) {
            int o=6+i*16;
            images.Add(ico[o],ico.Skip(BitConverter.ToInt32(ico,o+12)).Take(BitConverter.ToInt32(ico,o+8)).ToArray());
            writer.Write(ico,o,12);
            writer.Write((ushort)(300+i));
        }
        foreach(int size in new[]{16,32,48,64,128,256}){
            using(var frame=new Bitmap(new MemoryStream(images[size%256]))){
                Check(frame.Width==size && frame.Height==size && Image.IsAlphaPixelFormat(frame.PixelFormat));
                int clear=0,edge=0,solid=0;
                for(int y=0;y<size;y++)for(int x=0;x<size;x++){
                    int alpha=frame.GetPixel(x,y).A;
                    if(alpha==0)clear++;else if(alpha==255)solid++;else edge++;
                }
                Check(clear>0 && solid>0 && edge>0 && frame.GetPixel(0,0).A==0);
                Console.WriteLine("{0}px alpha transparent={1}, partial={2}, opaque={3}",size,clear,edge,solid);
            }
        }
        bool replace=args.Length==3 && args[2]=="embed";
        do {
            var m=LoadLibraryEx(file,IntPtr.Zero,2);
            Check(m!=IntPtr.Zero);
            var groups=new List<Tuple<IntPtr,ushort>>();
            Check(EnumResourceNames(m,14,(module,type,id,d) => {
                if(id.ToInt64()>65535)return false;
                return EnumResourceLanguages(module,type,id,(mm,tt,ii,l,dd)=>{
                    groups.Add(Tuple.Create(ii,l));return true;
                },IntPtr.Zero);
            },IntPtr.Zero) && groups.Count>0);
            if(!replace){
                foreach(var g in groups){
                    var data=Read(m,14,g.Item1,g.Item2);
                    Check(BitConverter.ToUInt16(data,4)==6);
                    var seen=new HashSet<int>();
                    for(int i=0;i<6;i++){
                        int off=6+i*14, n=data[off];
                        Check(seen.Add(n==0?256:n) && n==data[off+1]);
                        Check(Read(m,3,(IntPtr)BitConverter.ToUInt16(data,off+12),g.Item2).SequenceEqual(images[n]));
                    }
                    Console.WriteLine("PE x64 {0} group {1} language {2} byte match: {3}",file,g.Item1,g.Item2,string.Join(",",seen));
                }
                FreeLibrary(m);
                using(var icon=Icon.ExtractAssociatedIcon(file)){
                    Check(icon!=null);
                    using(var bitmap=icon.ToBitmap()){
                        Check(bitmap.GetPixel(0,0).A==0 && bitmap.GetPixel(bitmap.Width/2,bitmap.Height/2).A>200);
                        Console.WriteLine("Windows Shell icon {0} alpha OK",icon.Size);
                    }
                }
                return;
            }
            FreeLibrary(m);
            var handle=BeginUpdateResource(file,false);
            Check(handle!=IntPtr.Zero);
            try {
                foreach(var g in groups) {
                    for(int i=0;i<6;i++){
                        var bytes=images[ico[6+i*16]];
                        Check(UpdateResource(handle,3,(IntPtr)(300+i),g.Item2,bytes,bytes.Length));
                    }
                    Check(UpdateResource(handle,14,g.Item1,g.Item2,group.ToArray(),(int)group.Length));
                }
            } catch {EndUpdateResource(handle,true);throw;}
            Check(EndUpdateResource(handle,false));
            replace=false;
        } while(true);
    }
}
