using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

// Owned by Telemetry's sampling worker. Never opens a device or starts a timer
// in the constructor. A missing, disabled or stale source is always NaN.
internal sealed class MeterHeat : IDisposable
{
    const int Cpu = 64, Gpu = 128;
    readonly long[] retry = new long[4];
    Nvml nv;
    bool disposed;

    static bool Stop(Func<bool> cancelled) { return cancelled != null && cancelled(); }
    public void Read(int mask, Func<bool> cancelled, out double cpu, out double gpu)
    {
        cpu = gpu = double.NaN;
        if (disposed) return;
        int need = mask & (Cpu | Gpu);
        if ((need & Gpu) == 0) CloseNv();
        if (need == 0 || Stop(cancelled)) return;

        var found = new Readings(need);
        long now = Stopwatch.GetTimestamp();
        if ((need & Gpu) != 0 && now >= retry[0]) {
            try {
                if (nv == null) nv = new Nvml();
                if (!Stop(cancelled)) found.GpuValue = nv.Sample(cancelled);
            } catch (Exception) { }
            if (Double.IsNaN(found.GpuValue)) {
                CloseNv();
                retry[0] = now + 60L * Stopwatch.Frequency;
            }
        }

        // Poll only missing readings. Negative discovery is intentionally slow
        // so a missing optional monitor does not trigger WMI on every tick.
        for (int i = 1; i <= 3; i++) {
            if (Stop(cancelled)) return;
            int missing = found.Missing;
            if (missing == 0) break;
            if (now < retry[i]) continue;
            var next = new Readings(missing);
            try {
                if (i == 1) Shared(next, cancelled);
                else Wmi(i == 2 ? @"root\LibreHardwareMonitor" : @"root\OpenHardwareMonitor", next, cancelled);
                if (Stop(cancelled)) return;
                if (next.Missing != missing) {
                    if (!Double.IsNaN(next.CpuValue)) found.CpuValue = next.CpuValue;
                    if (!Double.IsNaN(next.GpuValue)) found.GpuValue = next.GpuValue;
                    continue;
                }
            } catch (Exception) { }
            retry[i] = now + (i == 1 ? 15L : 60L) * Stopwatch.Frequency;
        }
        if (!Stop(cancelled)) { cpu = found.CpuValue; gpu = found.GpuValue; }
    }

    void CloseNv() { if (nv != null) { nv.Dispose(); nv = null; } }
    public void Dispose() { disposed = true; CloseNv(); }

    // The group must be an actual CPU/GPU, never an ACPI or board sensor
    // whose user-defined label happens to contain "CPU". Prefer a package
    // sensor to per-core readings. At equal priority report the hottest.
    internal sealed class Readings
    {
        internal double CpuValue = double.NaN, GpuValue = double.NaN;
        readonly int enabled;
        int cpuRank, gpuRank;
        internal Readings(int mask) { enabled = mask; }
        internal int Missing {
            get { return enabled & ((Double.IsNaN(CpuValue) ? Cpu : 0) | (Double.IsNaN(GpuValue) ? Gpu : 0)); }
        }
        internal void Add(string group, string name, double value)
        {
            if (String.IsNullOrEmpty(group) || String.IsNullOrEmpty(name) || !(value > 0 && value <= 130)) return;
            string n = name.Trim().ToLowerInvariant();
            if (group == "cpu" && (enabled & Cpu) != 0) {
                int r = n=="cpu package" || n=="cpu (tctl/tdie)" || n=="core (tctl/tdie)" ||
                    n=="cpu (tdie)" || n=="core (tdie)" || n=="cpu die (average)" ? 3 :
                    n=="core max" || n=="cpu cores" || n=="cpu core" || n=="cpu die" ? 2 :
                    n.StartsWith("cpu core #",StringComparison.Ordinal) ||
                    n.StartsWith("core #",StringComparison.Ordinal) && !n.Contains("distance") ? 1 : 0;
                if (n.Contains("distance") || n.Contains("tjmax") || n.Contains("limit")) return;
                if (r > 0 && (r > cpuRank || r == cpuRank && value > CpuValue)) { CpuValue=value; cpuRank=r; }
            } else if (group == "gpu" && (enabled & Gpu) != 0) {
                int r = n=="gpu core" || n=="gpu temperature" || n=="gpu" || n=="gpu edge" ? 2 : 0;
                if (r > 0 && (r > gpuRank || r == gpuRank && value > GpuValue)) { GpuValue=value; gpuRank=r; }
            }
        }
        internal void WmiSensor(string id, string name, double value)
        {
            if (String.IsNullOrEmpty(id)) return;
            string[] path=id.ToLowerInvariant().Split('/');
            int index;
            if (path.Length!=5 || path[0]!="" || path[3]!="temperature" ||
                !Int32.TryParse(path[2],out index) || index<0 || !Int32.TryParse(path[4],out index) || index<0) return;
            switch (path[1]) {
                case "amdcpu": case "intelcpu": Add("cpu",name,value); break;
                case "gpu-nvidia": case "nvidiagpu": case "gpu-amd": case "atigpu":
                case "gpu-intel": case "intelgpu": case "amdgpu": Add("gpu",name,value); break;
            }
        }
    }

    // Optional System.Management from the framework. Local namespaces only,
    // fixed WQL and no WMI subscriptions, process launches or external DLLs.
    static void Wmi(string scope, Readings result, Func<bool> cancelled)
    {
        Type type = Type.GetType("System.Management.ManagementObjectSearcher, System.Management, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a",false);
        if (type==null || Stop(cancelled)) return;
        const string query="SELECT Identifier, Name, Value FROM Sensor WHERE SensorType='Temperature'";
        using (var search=(IDisposable)Activator.CreateInstance(type,new object[]{scope,query})) {
            object opts = type.GetProperty("Options").GetValue(search,null);
            Type options = opts.GetType();
            options.GetProperty("Timeout").SetValue(opts,TimeSpan.FromMilliseconds(250),null);
            options.GetProperty("Rewindable").SetValue(opts,false,null);
            options.GetProperty("ReturnImmediately").SetValue(opts,true,null);
            if (Stop(cancelled)) return;
            using (var list=(IDisposable)type.GetMethod("Get",Type.EmptyTypes).Invoke(search,null)) {
                PropertyInfo item=null;
                foreach (IDisposable sensor in (IEnumerable)list) {
                    using (sensor) {
                        if (Stop(cancelled)) return;
                        if (item==null) item=sensor.GetType().GetProperty("Item",new Type[]{typeof(string)});
                        object val=item.GetValue(sensor,new object[]{"Value"});
                        if (!(val is float || val is double || val is int)) continue;
                        result.WmiSensor(item.GetValue(sensor,new object[]{"Identifier"}) as string,
                            item.GetValue(sensor,new object[]{"Name"}) as string,Convert.ToDouble(val,CultureInfo.InvariantCulture));
                    }
                }
            }
        }
    }

    // HWiNFO SM2 uses a packed 44-byte prefix, then variable-stride records.
    // Read only original sensor labels. A writer may be mid-update or closed.
    static void Shared(Readings result, Func<bool> cancelled)
    {
        using (var file = MemoryMappedFile.OpenExisting(@"Global\HWiNFO_SENS_SM2", MemoryMappedFileRights.Read))
        using (var view = file.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read))
            ReadShared(view,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),result,cancelled);
    }
    static string Label(MemoryMappedViewAccessor view, long at, byte[] scratch)
    {
        view.ReadArray(at,scratch,0,scratch.Length);
        int n=Array.IndexOf(scratch,(byte)0);
        return Encoding.ASCII.GetString(scratch,0,n<0?scratch.Length:n);
    }
    internal static void ReadShared(MemoryMappedViewAccessor view, long now, Readings result, Func<bool> cancelled)
    {
        if (view.Capacity < 44 || view.Capacity > 16*1024*1024 || view.ReadUInt32(0)!=0x53695748) return;
        uint version=view.ReadUInt32(4);
        long stamp=view.ReadInt64(12);
        if ((version!=1 && version!=2) || stamp<now-20 || stamp>now+2) return;
        int a=view.ReadInt32(20), size=view.ReadInt32(24), n=view.ReadInt32(28);
        int b=view.ReadInt32(32), width=view.ReadInt32(36), m=view.ReadInt32(40);
        if (a<44 || size<264 || n<1 || n>1024 || (long)a+(long)n*size>b ||
            width<316 || m<1 || m>16384 || (long)b+(long)m*width>view.Capacity) return;
        var labels=new string[n];
        var buffer=new byte[128];
        for (int i=0;i<m;i++) {
            if ((i & 31)==0 && Stop(cancelled)) return;
            int pos=b+i*width;
            if (view.ReadInt32(pos)!=1) continue;
            int id=view.ReadInt32(pos+4);
            if (id<0 || id>=n) continue;
            if (labels[id]==null) {
                string label=Label(view,a+id*size+8,buffer);
                labels[id]=label.StartsWith("CPU [#",StringComparison.OrdinalIgnoreCase) ? "cpu" :
                    label.StartsWith("GPU [#",StringComparison.OrdinalIgnoreCase) ? "gpu" : "";
            }
            if (labels[id].Length==0) continue;
            int unit=pos+268;
            if (view.ReadByte(unit)==0xC2) unit++;
            if (view.ReadByte(unit)==0xB0) unit++;
            if (view.ReadByte(unit)!='C' || view.ReadByte(unit+1)!=0) continue;
            result.Add(labels[id],Label(view,pos+12,buffer),view.ReadDouble(pos+284));
        }
        if (view.ReadUInt32(0)!=0x53695748 || view.ReadInt64(12)!=stamp)
            result.CpuValue=result.GpuValue=double.NaN;
    }

    // NVIDIA NVML, always the absolute system copy. The loader may resolve
    // its dependencies only in System32, never the app or working directory.
    sealed class Nvml : IDisposable
    {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern IntPtr LoadLibraryExW(string file,IntPtr reserved,uint flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true)]
        static extern IntPtr GetProcAddress(IntPtr module,string name);
        [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr module);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Status();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Count(out uint count);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Device(uint index,out IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Thermal(IntPtr handle,uint sensor,out uint value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ThermalV(IntPtr handle,ref Temperature value);
        [StructLayout(LayoutKind.Sequential)] struct Temperature { internal uint Version, Sensor; internal int Value; }
        IntPtr library;
        Status shutdown;
        Count count;
        Device getDevice;
        Thermal legacy;
        ThermalV current;
        bool initialized;
        T Find<T>(string name) where T:class
        {
            IntPtr p=GetProcAddress(library,name);
            return p==IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer(p,typeof(T)) as T;
        }
        internal Nvml()
        {
            library=LoadLibraryExW(Path.Combine(Environment.SystemDirectory,"nvml.dll"),IntPtr.Zero,0x800);
            if (library==IntPtr.Zero) return;
            try {
                Status init=Find<Status>("nvmlInit_v2");
                shutdown=Find<Status>("nvmlShutdown");
                count=Find<Count>("nvmlDeviceGetCount_v2");
                getDevice=Find<Device>("nvmlDeviceGetHandleByIndex_v2");
                current=Find<ThermalV>("nvmlDeviceGetTemperatureV");
                legacy=Find<Thermal>("nvmlDeviceGetTemperature");
                initialized=init!=null && shutdown!=null && count!=null && getDevice!=null &&
                    (current!=null || legacy!=null) && init()==0;
            } catch { Dispose(); throw; }
        }
        internal double Sample(Func<bool> cancelled)
        {
            double hottest=double.NaN;
            uint n;
            if (!initialized || count(out n)!=0 || n>64) return hottest;
            for (uint i=0;i<n;i++) {
                if (Stop(cancelled)) return double.NaN;
                IntPtr h;
                if (getDevice(i,out h)!=0 || h==IntPtr.Zero) continue;
                if (Stop(cancelled)) return double.NaN;
                var t=new Temperature{Version=0x0100000C,Sensor=0};
                uint v;
                double value;
                if (current!=null && current(h,ref t)==0) value=t.Value;
                else if (legacy!=null && legacy(h,0,out v)==0) value=v;
                else continue;
                if (value>0 && value<=130 && (Double.IsNaN(hottest) || value>hottest)) hottest=value;
            }
            return hottest;
        }
        public void Dispose()
        {
            if (library==IntPtr.Zero) return;
            try { if (initialized) shutdown(); }
            finally { initialized=false; FreeLibrary(library); library=IntPtr.Zero; }
        }
    }
}
