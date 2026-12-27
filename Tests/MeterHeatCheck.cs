// Build as a standalone .NET Framework console check together with MeterHeat.cs.
// Default tests use a private anonymous memory mapping, not any device. Pass
// --live to sample only the local machine's already-available read interfaces.
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal static class MeterHeatCheck
{
    static int checks;
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern IntPtr GetModuleHandleW(string name);
    static void Check(bool ok,string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        checks++;
    }

    static void Filters()
    {
        var r=new MeterHeat.Readings(192);
        foreach (string id in new[]{"/lpc/0/temperature/1","/acpi/0/temperature/0","/intelcpu/0/load/0",
                                   "/mainboard/0/temperature/0","/intelcpu/x/temperature/0","/intelcpu/0/temperature/0/extra"})
            r.WmiSensor(id,"CPU Package",72);
        foreach (double bad in new[]{0,-1,131,Double.NaN,Double.PositiveInfinity,Double.NegativeInfinity})
            r.WmiSensor("/amdcpu/0/temperature/0","Core (Tctl/Tdie)",bad);
        r.WmiSensor("/intelcpu/0/temperature/4","CPU Core #1 Distance to TjMax",51);
        r.WmiSensor("/gpu-nvidia/0/temperature/1","GPU Hot Spot",89);
        r.WmiSensor("/gpu-amd/0/temperature/1","GPU Memory Junction",95);
        Check(Double.IsNaN(r.CpuValue) && Double.IsNaN(r.GpuValue),"reject unrelated and invalid sensors");
        r.WmiSensor("/intelcpu/0/temperature/3","CPU Core #2",68);
        r.WmiSensor("/intelcpu/0/temperature/4","CPU Core #3",73);
        Check(r.CpuValue==73,"maximum of matching cores");
        r.WmiSensor("/intelcpu/0/temperature/5","CPU Package",58.25);
        r.WmiSensor("/intelcpu/0/temperature/3","CPU Core #2",95);
        Check(r.CpuValue==58.25,"prefer package over one core");
        r.WmiSensor("/amdcpu/0/temperature/0","Core (Tctl/Tdie)",67.5);
        r.WmiSensor("/gpu-amd/0/temperature/0","GPU Core",49.25);
        r.WmiSensor("/nvidiagpu/0/temperature/0","GPU Core",58.5);
        Check(r.CpuValue==67.5 && r.GpuValue==58.5 && r.Missing==0,"AMD and NVIDIA sensor selection");
        var gpu=new MeterHeat.Readings(128);
        gpu.Add("cpu","CPU Package",69);
        Check(gpu.Missing==128 && Double.IsNaN(gpu.CpuValue),"CPU disabled");
        var separated=new MeterHeat.Readings(448);
        foreach(string id in new[]{"/acpi/0/temperature/0","/ec/0/temperature/0","/ectz/0/temperature/0"})
            separated.WmiSensor(id,"CPU Package",87);
        separated.Add("ec","CPU Package",87);
        separated.Add("acpi","GPU Core",87);
        Check(Double.IsNaN(separated.CpuValue)&&Double.IsNaN(separated.GpuValue)&&separated.Missing==192,
            "thermal zones cannot stand in for missing package or GPU sensors");
    }

    static void Text(MemoryMappedViewAccessor view,int at,string s)
    {
        byte[] data=Encoding.ASCII.GetBytes(s+"\0");
        view.WriteArray(at,data,0,data.Length);
    }

    static void Mapping()
    {
        const int a=48,b=720,step=380;
        const long now=1720000000;
        using (var file=MemoryMappedFile.CreateNew(null,2048))
        using (var v=file.CreateViewAccessor())
        using (var input=file.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read)) {
            v.Write(0,0x53695748u);v.Write(4,2);v.Write(12,now);
            v.Write(20,a);v.Write(24,320);v.Write(28,2);v.Write(32,b);v.Write(36,step);v.Write(40,2);
            Text(v,a+8,"CPU [#0]: Test");Text(v,a+320+8,"GPU [#0]: Test");
            for (int i=0;i<2;i++) {
                int p=b+i*step;
                v.Write(p,1);v.Write(p+4,i);
                Text(v,p+12,i==0?"CPU (Tctl/Tdie)":"GPU Temperature");
                v.Write(p+268,(byte)0xb0);Text(v,p+269,"C");
                v.Write(p+284,65.5+i);
            }
            Func<MeterHeat.Readings> read=delegate {
                var row=new MeterHeat.Readings(192);
                MeterHeat.ReadShared(input,now,row,null);
                return row;
            };
            var pair=read();
            Check(pair.CpuValue==65.5 && pair.GpuValue==66.5,"shared readings with advertised strides");
            var cancelled=new MeterHeat.Readings(192);
            MeterHeat.ReadShared(input,now,cancelled,()=>true);
            Check(cancelled.Missing==192,"cancel shared read");
            v.Write(12,now-30); Check(read().Missing==192,"reject stale producer");
            v.Write(12,now+33); Check(read().Missing==192,"reject future timestamp");
            v.Write(12,now);v.Write(0,0x44414544u); Check(read().Missing==192,"reject inactive mapping");
            v.Write(0,0x53695748u);v.Write(40,Int32.MaxValue); Check(read().Missing==192,"reject impossible count");
            v.Write(40,2);v.Write(32,Int32.MaxValue); Check(read().Missing==192,"reject impossible offset");
            v.Write(32,b);v.Write(b+4,17); Check(read().Missing==64,"invalid sensor index");
            v.Write(b+4,0);Text(v,b+269,"F"); Check(read().Missing==64,"reject Fahrenheit");
            Text(v,b+269,"C");Text(v,a+8,"Motherboard"); Check(read().Missing==64,"ignore misleading board reading");
        }
    }

    static void Lifetime()
    {
        bool resident=GetModuleHandleW("nvml.dll")!=IntPtr.Zero;
        double cpu,gpu;
        var h=new MeterHeat();
        h.Read(63,null,out cpu,out gpu);
        Check(Double.IsNaN(cpu)&&Double.IsNaN(gpu),"temperature toggles off");
        int touched=0;
        h.Read(256,()=>{touched++;return true;},out cpu,out gpu);
        Check(touched==0&&Double.IsNaN(cpu)&&Double.IsNaN(gpu),"EC-only mask bypasses CPU and GPU discovery");
        h.Read(192,()=>true,out cpu,out gpu);
        Check(Double.IsNaN(cpu)&&Double.IsNaN(gpu),"cancel before discovery");
        h.Dispose();h.Dispose();
        h.Read(192,null,out cpu,out gpu);
        Check(Double.IsNaN(cpu)&&Double.IsNaN(gpu),"disposed provider stays inactive");
        Check(resident || GetModuleHandleW("nvml.dll")==IntPtr.Zero,"disabled path never loads NVML");
    }

    static string Degrees(double v)
    {
        return Double.IsNaN(v)?"n/a":v.ToString("0.0",CultureInfo.InvariantCulture)+" C";
    }
    static void Live()
    {
        bool resident=GetModuleHandleW("nvml.dll")!=IntPtr.Zero;
        using (var h=new MeterHeat()) {
            foreach (int mask in new[]{64,128,192,192,0}) {
                if (mask==192) Thread.Sleep(1000);
                double cpu,gpu;
                var timer=Stopwatch.StartNew();
                h.Read(mask,null,out cpu,out gpu);
                timer.Stop();
                Console.WriteLine("mask={0} CPU={1} GPU={2} NVML={3} time={4:0.###}ms",
                   mask,Degrees(cpu),Degrees(gpu),GetModuleHandleW("nvml.dll")!=IntPtr.Zero,timer.Elapsed.TotalMilliseconds);
                Check(Double.IsNaN(cpu) || ((mask & 64)!=0 && cpu>0 && cpu<=130),"live CPU validity");
                Check(Double.IsNaN(gpu) || ((mask & 128)!=0 && gpu>0 && gpu<=130),"live GPU validity");
                if (mask==64) Check(resident || GetModuleHandleW("nvml.dll")==IntPtr.Zero,"CPU-only never loads NVML");
                if (mask==0) {
                    // An independent NVIDIA driver component may keep a DLL reference.
                    // Check our owner rather than another component's module count.
                    var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
                    Check(typeof(MeterHeat).GetField("nv",flags).GetValue(h)==null,"native owner released");
                }
            }
        }
    }
    public static int Main(string[] args)
    {
        try {
            Filters(); Mapping(); Lifetime();
            if (args.Length==1 && args[0]=="--live") Live();
            Console.WriteLine("MeterHeat checks passed: {0}",checks);
            return 0;
        } catch(Exception e) {
            Console.Error.WriteLine("MeterHeat check failed: "+e.GetType().Name+" / "+e.Message);
            return 1;
        }
    }
}
