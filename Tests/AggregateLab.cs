using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;

// Standalone read-only harness. No instances of the organizer are started or contacted.
class AggregateLab {
    static int checks;
    static void Check(bool ok,string name){
        if(!ok)throw new InvalidOperationException(name);
        checks++;
    }
    static FieldInfo Field(string name){return typeof(Telemetry).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance);}
    static void Add(IntPtr block,int i,string tag,double value,int status=0){
        var row=IntPtr.Add(block,24*i);
        Marshal.WriteIntPtr(row,Marshal.StringToHGlobalUni(tag));
        Marshal.WriteInt32(row,8,status);
        Marshal.WriteInt64(row,16,BitConverter.DoubleToInt64Bits(value));
    }
    static void Engines(){
        var type=typeof(Telemetry).GetNestedType("CounterSet",BindingFlags.NonPublic);
        var read=type.GetMethod("Busiest",BindingFlags.Static|BindingFlags.NonPublic);
        var block=Marshal.AllocHGlobal(24*10);
        const string id="_luid_0x00000000_0x00000001_phys_0_eng_0_engtype_3D";
        Add(block,0,"_Total",100);
        Add(block,1,"pid_1"+id,100,3);
        Add(block,2,"pid_1"+id,double.NaN);
        Add(block,3,"pid_1"+id,-5);
        Add(block,4,"pid_1"+id,30);
        Add(block,5,"pid_1"+id+"#1",24);
        Add(block,6,"pid_2"+id,20,1);
        Add(block,7,"pid_3"+id.Replace("_eng_0","_eng_1"),44);
        Add(block,8,"pid_1"+id.Replace("00000001","00000002"),47);
        Add(block,9,"pid_4"+id,60);
        Func<uint,double> peak=n=>(double)read.Invoke(null,new object[]{block,n});
        try{
            Check(double.IsNaN(peak(4)),"missing GPU values remain NaN");
            Check(peak(6)==30,"duplicate client and engine");
            Check(peak(7)==50,"sum clients on same engine");
            Check(peak(8)==50,"do not add concurrent engines");
            Check(peak(9)==50,"do not add adapters");
            Check(peak(10)==100,"engine bounded at capacity");
        }finally{for(int i=0;i<10;i++)Marshal.FreeHGlobal(Marshal.ReadIntPtr(block,24*i));Marshal.FreeHGlobal(block);}
    }
    static bool Warming(MachineSample s){
        return double.IsNaN(s.Cpu)&&double.IsNaN(s.Gpu)&&double.IsNaN(s.Down)&&double.IsNaN(s.Up)&&double.IsNaN(s.ReadRate)&&double.IsNaN(s.WriteRate);
    }
    static IntPtr Query(Telemetry feed,string field){
        object source=Field(field).GetValue(feed);
        return (IntPtr)source.GetType().GetField("query",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(source);
    }
    static void Masks(Telemetry feed,bool gpu,bool disk,bool network){
        var off=feed.Read(0);
        Check(Warming(off)&&double.IsNaN(off.MemoryTotal)&&double.IsNaN(off.DiskTotal)&&off.Drive=="","mask zero");
        Check(Query(feed,"disk")==IntPtr.Zero&&Query(feed,"gpu")==IntPtr.Zero,"mask zero closes both PDH queries");
        var ram=feed.Read(2);
        Check(F(ram.Memory)&&Warming(ram)&&ram.Drive==""&&double.IsNaN(ram.DiskTotal),"RAM only");
        var capacity=feed.Read(32);
        Check(Warming(capacity)&&F(capacity.DiskFree)&&double.IsNaN(capacity.MemoryUsed),"capacity only");
        var timer=Stopwatch.StartNew();
        var cpu=feed.Read(1);
        Check(Warming(cpu)&&double.IsNaN(cpu.Memory),"CPU starts cold");
        for(int i=0;i<100;i++)feed.Read(3);
        timer.Stop();Console.WriteLine("CPU + RAM mean {0:F4}ms",timer.Elapsed.TotalMilliseconds/101);
        Thread.Sleep(180);cpu=feed.Read(1);
        Check(F(cpu.Cpu)&&double.IsNaN(cpu.Memory),"CPU only");
        Check(Query(feed,"disk")==IntPtr.Zero&&Query(feed,"gpu")==IntPtr.Zero&&Field("previous").GetValue(feed)==null,"CPU only has no other counters");
        Thread.Sleep(200);var net=feed.Read(9);
        Check(F(net.Cpu)&&double.IsNaN(net.Up),"adding network keeps CPU");
        Thread.Sleep(500);net=feed.Read(8);
        Check((!network||F(net.Up))&&double.IsNaN(net.Cpu)&&net.Drive=="","network only");
        Check(Warming(feed.Read(16)),"disk warmup");
        Check(Query(feed,"gpu")==IntPtr.Zero&&Field("previous").GetValue(feed)==null,"no graphics or network when disk only");
        Thread.Sleep(650);var io=feed.Read(16);
        Check((!disk||F(io.ReadRate)&&F(io.WriteRate))&&double.IsNaN(io.Gpu),"disk only");
        Check(Warming(feed.Read(4))&&Query(feed,"disk")==IntPtr.Zero,"GPU warmup closes disk");
        Thread.Sleep(650);var graphics=feed.Read(4);
        Check((!gpu||F(graphics.Gpu))&&double.IsNaN(graphics.ReadRate),"GPU only");
        Thread.Sleep(200);var all=feed.Read();
        Check((!gpu||F(all.Gpu))&&double.IsNaN(all.ReadRate)&&double.IsNaN(all.Cpu)&&double.IsNaN(all.Down)&&F(all.Memory)&&F(all.DiskFree),"default read and independent warmup");
    }
    static bool F(double n){return n>=0&&!double.IsInfinity(n);}
    static int Main(){
        Engines();
        using(var partialFeed=new Telemetry()){
            var cancel=partialFeed.Read(63,()=>true);
            Check(Warming(cancel)&&double.IsNaN(cancel.Memory)&&double.IsNaN(cancel.DiskFree),"cancel before sampling");
            Check(Query(partialFeed,"disk")==IntPtr.Zero&&Query(partialFeed,"gpu")==IntPtr.Zero,"no PDH handles after immediate cancel");
            int steps=0;
            var early=partialFeed.Read(63,()=>++steps>1);
            Check(F(early.Memory)&&double.IsNaN(early.DiskFree)&&Warming(early),"cancel between channels prevents remaining reads");
            Check(Warming(partialFeed.Read(1)),"first fresh sample warms up after cancellation");
        }
        var watch=new Stopwatch();
        var costs=new List<double>();
        bool gotGpu=false, gotDisk=false, gotNetwork=false;
        var feed=new Telemetry();
        using(feed){
            int[] schedule={0,1,1,1,1,1,2,2,5,1,1,1};
            foreach(int step in schedule){
                if(step!=0)Thread.Sleep(step*1000);
                watch.Restart();var m=feed.Read();watch.Stop();
                Console.WriteLine("{0:HH:mm:ss} CPU {1:F2} MEM {2:F2} GPU {3:F2} MEM-GiB {4:F2}/{5:F2} system {6} GiB {7:F2}/{8:F2} disk B/s {9:F0}/{10:F0} net B/s {11:F0}/{12:F0} cost {13:F2}ms",m.At,m.Cpu,m.Memory,m.Gpu,m.MemoryUsed/1073741824,m.MemoryTotal/1073741824,m.Drive,m.DiskFree/1073741824,m.DiskTotal/1073741824,m.ReadRate,m.WriteRate,m.Down,m.Up,watch.Elapsed.TotalMilliseconds);
                Check(m.Memory>=0&&m.Memory<=100&&m.MemoryTotal>=m.MemoryUsed&&m.MemoryUsed>0,"physical RAM");
                Check(m.DiskFree>=0&&m.DiskTotal>=m.DiskFree&&m.Drive.Length==2&&new DriveInfo(m.Drive).TotalSize==m.DiskTotal,"capacity in bytes");
                if(step==0){Check(Warming(m),"warmup");continue;}
                Check(m.Cpu>=0&&m.Cpu<=100,"CPU after warmup");
                Check(double.IsNaN(m.Gpu)||m.Gpu>=0&&m.Gpu<=100,"GPU or unavailable");
                if(!double.IsNaN(m.Gpu))gotGpu=true;
                if(F(m.ReadRate)&&F(m.WriteRate))gotDisk=true;
                if(F(m.Down)&&F(m.Up))gotNetwork=true;
                costs.Add(watch.Elapsed.TotalMilliseconds);
            }
            costs.RemoveAt(0);costs.Sort();
            Console.WriteLine("Warm calls median {0:F3}ms max {1:F3}ms; GPU={2}, Disk={3}, Network={4}",costs[costs.Count/2],costs[costs.Count-1],gotGpu,gotDisk,gotNetwork);
            Field("lastTime").SetValue(feed,Stopwatch.GetTimestamp()-20*Stopwatch.Frequency);
            Check(Warming(feed.Read()),"long gap resets rates");
            Thread.Sleep(1000);Check(F(feed.Read().Cpu),"rates resume");
            Field("awake").SetValue(feed,ulong.MaxValue);
            Check(Warming(feed.Read()),"clock discontinuity resets");
            Field("kernel").SetValue(feed,ulong.MaxValue);
            var previous=(IDictionary)Field("previous").GetValue(feed);
            if(previous!=null){
                object id=null;foreach(object current in previous.Keys){id=current;break;}
                var link=previous[id].GetType();
                previous[id]=Activator.CreateInstance(link,new object[]{ulong.MaxValue,ulong.MaxValue});
            }
            Thread.Sleep(200);
            var reset=feed.Read();
            Check(double.IsNaN(reset.Cpu),"CPU counter reset");
            if(previous!=null)Check(double.IsNaN(reset.Down)&&double.IsNaN(reset.Up),"network reset");
            Thread.Sleep(500);
            var resumed=feed.Read();
            Check(F(resumed.Cpu)&&(!gotNetwork||F(resumed.Down)&&F(resumed.Up)),"rates resume after reset");
            Masks(feed,gotGpu,gotDisk,gotNetwork);
        }
        feed.Dispose();var empty=feed.Read();
        Check(Warming(empty)&&double.IsNaN(empty.Memory)&&double.IsNaN(empty.DiskFree),"safe disposal");
        Console.WriteLine("PASS "+checks+" assertions");
        return 0;
    }
}
