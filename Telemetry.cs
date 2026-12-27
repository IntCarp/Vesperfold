using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

// All sizes are bytes. All rates are bytes per second. NaN means that no
// defensible observation is available for that interval, including warm-up.
internal sealed class VolumeSample
{
    public double ReadRate=double.NaN, WriteRate=double.NaN, DiskFree=double.NaN, DiskTotal=double.NaN;
}

internal static class MeterDisks
{
    // Only local drive letters, never arbitrary PDH paths, UNC shares or filenames.
    public static string Normalize(string input)
    {
        if(String.IsNullOrWhiteSpace(input)||input.Length>256)return "";
        var letters=new SortedSet<char>();
        foreach(string token in input.ToUpperInvariant().Split(new[]{' ',',',';','，','；','\t','\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
            string trimmed=token.EndsWith(":\\",StringComparison.Ordinal)||token.EndsWith(":/",StringComparison.Ordinal)?token.Substring(0,token.Length-2):
                           token.EndsWith(":",StringComparison.Ordinal)?token.Substring(0,token.Length-1):token;
            if(trimmed.Length!=token.Length&&trimmed.Length!=1)continue;
            bool valid=true;
            foreach(char c in trimmed)if(c<'A'||c>'Z'){valid=false;break;}
            if(valid)foreach(char c in trimmed)letters.Add(c);
        }
        var a=new char[letters.Count];letters.CopyTo(a);return new string(a);
    }
    public static bool Local(char letter)
    {
        if(letter<'A'||letter>'Z')return false;
        try{
            DriveType type=new DriveInfo(letter+":\\").DriveType;
            return type==DriveType.Fixed||type==DriveType.Removable||type==DriveType.Ram;
        }catch(Exception){return false;}
    }
    public static string Available()
    {
        string list="";
        try{foreach(var d in DriveInfo.GetDrives())if(d.Name.Length>=2&&Local(d.Name[0]))list+=d.Name[0];}catch(Exception){}
        return Normalize(list);
    }
}

internal sealed class MachineSample
{
    public double Cpu=double.NaN, Memory=double.NaN, Gpu=double.NaN;
    public double MemoryUsed=double.NaN, MemoryTotal=double.NaN;
    public double ReadRate=double.NaN, WriteRate=double.NaN;
    public double Down=double.NaN, Up=double.NaN;
    public double DiskFree=double.NaN, DiskTotal=double.NaN;
    public string Drive="";
    public readonly Dictionary<string,VolumeSample> Volumes=new Dictionary<string,VolumeSample>(StringComparer.OrdinalIgnoreCase);
    public double CpuTemperature=double.NaN, GpuTemperature=double.NaN;
    public double EcTemperature=double.NaN;
    public DateTime At=DateTime.Now;
}

// Owned by one background worker. No persistent sensor subscription.
internal sealed class Telemetry : IDisposable
{
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref PhysicalMemory data);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern bool GetDiskFreeSpaceExW(string root,out ulong usable,out ulong size,out ulong free);
    [DllImport("kernel32.dll")] static extern bool QueryUnbiasedInterruptTime(out ulong ticks);
    [DllImport("iphlpapi.dll")] static extern uint GetIfTable2(out IntPtr table);
    [DllImport("iphlpapi.dll")] static extern void FreeMibTable(IntPtr table);

    [StructLayout(LayoutKind.Sequential)]
    struct PhysicalMemory
    {
        public uint Size, Load;
        public ulong Total, Available, PageTotal, PageFree, VirtualTotal, VirtualFree, Extra;
    }
    struct Link
    {
        public ulong In, Out;
        public Link(ulong down,ulong up){In=down;Out=up;}
    }
    enum Source { Disk, Gpu, EcZone }
    readonly CounterSet disk = new CounterSet(Source.Disk);
    readonly Dictionary<char,CounterSet> volumes=new Dictionary<char,CounterSet>();
    CounterSet ec;
    void CloseEc()
    {
        if(ec!=null){ec.Dispose();ec=null;}
    }
    internal static double EcCelsius(double decikelvin)
    {
        // The high-precision ACPI value is an integer in tenths of a kelvin.
        double value=(decikelvin-2731.5)/10.0;
        return decikelvin==Math.Truncate(decikelvin)&&value>0&&value<=130?value:double.NaN;
    }
    MeterHeat heat;
    int activeHeat;
    void CloseHeat()
    {
        if(heat!=null){heat.Dispose();heat=null;}
        activeHeat=0;
    }
    void RetainReaders(string selected)
    {
        if(volumes.Count==0)return;
        foreach(char key in new List<char>(volumes.Keys))if(selected.IndexOf(key)<0){
            volumes[key].Dispose();volumes.Remove(key);
        }
    }
    readonly CounterSet gpu = new CounterSet(Source.Gpu);
    Dictionary<ulong,Link> previous;
    bool disposed, timeValid, awakeValid, cpuValid;
    long lastTime;
    ulong awake, idle, kernel, user;

    public MachineSample Read(){return Read(63);}
    public MachineSample Read(int mask){return Read(mask,null);}

    // A cancelled read may have advanced only some of the rate baselines.
    // If this instance is reused, start them together on the next interval.
    bool Interrupted(Func<bool> cancelled)
    {
        if(cancelled==null || !cancelled())return false;
        timeValid=awakeValid=false;
        return true;
    }

    // 1 CPU, 2 RAM, 4 GPU, 8 network, 16 I/O, 32 free space, 64/128 CPU/GPU temperature, 256 EC zone.
    // Disabled rate sources discard their baselines. Re-enabling one never
    // averages in the inactive interval, and does not reset other sources.
    public MachineSample Read(int mask,Func<bool> cancelled=null){return Read(mask,cancelled,"");}
    public MachineSample Read(int mask,Func<bool> cancelled,string drives)
    {
        var result=new MachineSample();
        if(disposed)return result;
        if((mask&1)==0)cpuValid=false;
        if((mask&8)==0)previous=null;
        if((mask&4)==0)gpu.Dispose();
        drives=(mask&48)==0?"":MeterDisks.Normalize(drives);
        if((mask&16)==0||drives.Length!=0)disk.Dispose();
        RetainReaders((mask&16)!=0?drives:"");
        if(activeHeat!=(mask&192))CloseHeat();
        if((mask&256)==0)CloseEc();
        if((mask&2)!=0){
            if(Interrupted(cancelled))return result;
            try { Memory(result); } catch(Exception) { }
        }
        if(drives.Length!=0){
            foreach(char letter in drives){
                if(Interrupted(cancelled))return result;
                string key=letter+":";
                var point=new VolumeSample();
                result.Volumes.Add(key,point);
                if(!MeterDisks.Local(letter)){
                    CounterSet missing;
                    if(volumes.TryGetValue(letter,out missing)){missing.Dispose();volumes.Remove(letter);}
                    continue;
                }
                if((mask&16)!=0&&!volumes.ContainsKey(letter))volumes.Add(letter,new CounterSet(Source.Disk,key));
                if((mask&32)!=0)try{
                    ulong usable,total,free;
                    if(GetDiskFreeSpaceExW(key+"\\",out usable,out total,out free)&&total>0&&usable<=total){
                        point.DiskTotal=total;point.DiskFree=usable;
                    }
                }catch(Exception){}
            }
        }else if((mask&32)!=0){
            if(Interrupted(cancelled))return result;
            try { Capacity(result); } catch(Exception) { }
        }
        if((mask&192)!=0){
            if(Interrupted(cancelled))return result;
            try{
                if(heat==null)heat=new MeterHeat();
                activeHeat=mask&192;
                heat.Read(activeHeat,cancelled,out result.CpuTemperature,out result.GpuTemperature);
            }catch(Exception){CloseHeat();}
        }
        if((mask&256)!=0){
            if(Interrupted(cancelled))return result;
            if(ec==null)ec=new CounterSet(Source.EcZone);
            ec.Collect(result,false,Stopwatch.GetTimestamp(),cancelled);
        }
        if((mask&(1|4|8|16))==0)
        {
            timeValid=awakeValid=false;
            return result;
        }
        if(Interrupted(cancelled))return result;
        long mark=Stopwatch.GetTimestamp();
        double dt=(mark-lastTime)/(double)Stopwatch.Frequency;
        bool reset=!timeValid || dt<=0 || dt>11;
        // Unbiased interrupt time excludes sleep, unlike the performance clock.
        try
        {
            ulong now;
            if(QueryUnbiasedInterruptTime(out now))
            {
                if(awakeValid && (now<awake || Math.Abs((now-awake)/10000000.0-dt)>0.75))reset=true;
                awake=now;awakeValid=true;
            }
            else awakeValid=false;
        }
        catch(Exception){ awakeValid=false; }
        lastTime=mark;timeValid=true;
        if((mask&1)!=0){
            if(Interrupted(cancelled))return result;
            try { Cpu(result,reset); } catch(Exception) { cpuValid=false; }
        }
        if((mask&8)!=0){
            if(Interrupted(cancelled))return result;
            try { Network(result,dt,reset); } catch(Exception) { previous=null; }
        }
        if((mask&16)!=0){
            if(Interrupted(cancelled))return result;
            if(drives.Length==0)disk.Collect(result,reset,mark,cancelled);
            else foreach(var entry in volumes){
                if(Interrupted(cancelled))return result;
                entry.Value.Collect(result,reset,mark,cancelled,result.Volumes[entry.Key+":"]);
            }
        }
        if((mask&4)!=0){
            if(Interrupted(cancelled))return result;
            gpu.Collect(result,reset,mark,cancelled);
        }
        return result;
    }

    void Cpu(MachineSample value,bool reset)
    {
        ulong i,k,u;
        if(!GetSystemTimes(out i,out k,out u)){cpuValid=false;return;}
        if(!reset && cpuValid && i>=idle && k>=kernel && u>=user)
        {
            // Kernel includes idle. GetSystemTimes reports all logical cores.
            double total=(double)(k-kernel)+(u-user);
            double waiting=i-idle;
            if(total>0 && waiting<=total)value.Cpu=(total-waiting)*100.0/total;
        }
        idle=i;kernel=k;user=u;cpuValid=true;
    }

    static void Memory(MachineSample value)
    {
        var m=new PhysicalMemory{Size=(uint)Marshal.SizeOf(typeof(PhysicalMemory))};
        if(!GlobalMemoryStatusEx(ref m) || m.Total==0 || m.Available>m.Total)return;
        value.MemoryTotal=m.Total;
        value.MemoryUsed=m.Total-m.Available;
        value.Memory=100.0*value.MemoryUsed/value.MemoryTotal;
    }

    static void Capacity(MachineSample value)
    {
        string root=Path.GetPathRoot(Environment.SystemDirectory);
        if(String.IsNullOrEmpty(root))return;
        value.Drive=root.TrimEnd('\\');
        ulong usable,total,free;
        if(!GetDiskFreeSpaceExW(root,out usable,out total,out free) || total==0 || usable>total)return;
        value.DiskTotal=total;
        value.DiskFree=usable;
    }

    // Native x64 MIB_IF_TABLE2 has a 4-byte count, then an aligned array of
    // 1352-byte MIB_IF_ROW2 structures. Only read these numeric fields. Do not
    // marshal the name, adapter description or address buffers.
    const int RowSize=1352, Luid=0, IfType=1128, Tunnel=1132, Flags=1152,
        OperStatus=1156, AdminStatus=1160, ConnectState=1164, InOctets=1208, OutOctets=1280;

    static bool PhysicalLink(IntPtr row)
    {
        int flags=Marshal.ReadByte(row,Flags);
        // Require hardware. Reject packet filters, disconnected, paused,
        // low-power and endpoint rows (including virtual switch mirrors).
        if((flags & 0xF3)!=1 || Marshal.ReadInt32(row,Tunnel)!=0 ||
            Marshal.ReadInt32(row,OperStatus)!=1 || Marshal.ReadInt32(row,AdminStatus)!=1 ||
            Marshal.ReadInt32(row,ConnectState)==2)return false;
        switch(Marshal.ReadInt32(row,IfType))
        {
            case 6: case 62: case 69: case 71: case 117: case 243: case 244: return true;
            default:return false;
        }
    }

    static Dictionary<ulong,Link> Links()
    {
        if(IntPtr.Size!=8)return null;
        IntPtr table;
        if(GetIfTable2(out table)!=0 || table==IntPtr.Zero)return null;
        try
        {
            int n=Marshal.ReadInt32(table);
            if(n<=0 || n>65536)return null;
            var rows=new Dictionary<ulong,Link>();
            for(int i=0;i<n;i++)
            {
                IntPtr row=IntPtr.Add(table,8+i*RowSize);
                if(!PhysicalLink(row))continue;
                ulong id=unchecked((ulong)Marshal.ReadInt64(row,Luid));
                if(id==0 || rows.ContainsKey(id))continue;
                rows.Add(id,new Link(unchecked((ulong)Marshal.ReadInt64(row,InOctets)),
                                     unchecked((ulong)Marshal.ReadInt64(row,OutOctets))));
            }
            return rows.Count==0?null:rows;
        }
        finally { FreeMibTable(table); }
    }

    void Network(MachineSample value,double seconds,bool reset)
    {
        var links=Links();
        var old=previous;previous=links;
        if(reset || old==null || links==null || old.Count!=links.Count || seconds<=0)return;
        double down=0,up=0;
        foreach(var entry in links)
        {
            Link last;
            if(!old.TryGetValue(entry.Key,out last) || entry.Value.In<last.In || entry.Value.Out<last.Out)return;
            down+=entry.Value.In-last.In;
            up+=entry.Value.Out-last.Out;
        }
        value.Down=down/seconds;
        value.Up=up/seconds;
    }

    // Each source owns its PDH query. An absent source cannot disable another.
    sealed class CounterSet : IDisposable
    {
        const uint DoubleFormat=0x00000200 | 0x00008000; // DOUBLE | NOCAP100
        const uint MoreData=0x800007D2;
        [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhOpenQueryW(string source,IntPtr user,out IntPtr query);
        [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr query,string name,IntPtr user,out IntPtr counter);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(IntPtr counter,uint format,IntPtr type,out Formatted value);
        [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterArrayW(IntPtr counter,uint format,ref uint size,out uint count,IntPtr buffer);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);

        [StructLayout(LayoutKind.Explicit,Size=16)]
        struct Formatted
        {
            [FieldOffset(0)] public uint Status;
            [FieldOffset(8)] public double Value;
        }
        readonly Source source;
        readonly string volume;
        IntPtr query,first,second;
        bool ready;
        long retry;
        int misses;
        public CounterSet(Source kind,string drive=null){source=kind;volume=drive;}

        IntPtr Add(string name)
        {
            IntPtr h;
            return PdhAddEnglishCounterW(query,name,IntPtr.Zero,out h)==0?h:IntPtr.Zero;
        }
        bool Open()
        {
            if(PdhOpenQueryW(null,IntPtr.Zero,out query)!=0)return false;
            if(source==Source.Gpu)first=Add(@"\GPU Engine(*)\Utilization Percentage");
            // Bind the named ACPI EC zone only. Other board zones and the
            // CPU package are separate measurements, never fallback sources.
            else if(source==Source.EcZone)first=Add(@"\Thermal Zone Information(\_SB.ECTZ)\High Precision Temperature");
            else
            {
                string device=volume==null?@"\PhysicalDisk(_Total)":@"\LogicalDisk("+volume+")";
                first=Add(device+@"\Disk Read Bytes/sec");
                second=Add(device+@"\Disk Write Bytes/sec");
            }
            return first!=IntPtr.Zero || second!=IntPtr.Zero;
        }
        static bool Valid(uint status,double n)
        {
            return status<=1 && n>=0 && !Double.IsNaN(n) && !Double.IsInfinity(n);
        }
        static double CounterValue(IntPtr counter,uint format=DoubleFormat)
        {
            Formatted f;
            if(counter==IntPtr.Zero || PdhGetFormattedCounterValue(counter,format,IntPtr.Zero,out f)!=0 ||
                !Valid(f.Status,f.Value))return double.NaN;
            return f.Value;
        }

        // A counter instance is pid_N_luid_H_L_phys_P_eng_E_engtype_LABEL.
        // Count each client once on an engine, then select the busiest engine
        // across adapters. Concurrent copy, 3D and video work is not additive.
        static double Busiest(IntPtr buffer,uint count)
        {
            var clients=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
            var engines=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<count;i++)
            {
                var row=IntPtr.Add(buffer,i*24);
                double percent=BitConverter.Int64BitsToDouble(Marshal.ReadInt64(row,16));
                if(!Valid((uint)Marshal.ReadInt32(row,8),percent))continue;
                // After one valid engine was found, zero rows cannot raise
                // the peak or change client de-duplication.
                if(percent==0&&engines.Count!=0)continue;
                string name=Marshal.PtrToStringUni(Marshal.ReadIntPtr(row));
                if(String.IsNullOrEmpty(name) || !name.StartsWith("pid_",StringComparison.OrdinalIgnoreCase))continue;
                int a=name.IndexOf("_luid_",StringComparison.OrdinalIgnoreCase);
                int b=name.IndexOf("_engtype_",StringComparison.OrdinalIgnoreCase);
                if(a<=4 || b<=a+6)continue;
                string engine=name.Substring(a,b-a);
                if(engine.IndexOf("_phys_",StringComparison.OrdinalIgnoreCase)<0 ||
                    engine.IndexOf("_eng_",StringComparison.OrdinalIgnoreCase)<0)continue;
                string client=name.Substring(0,b);
                double seen,total;
                if(clients.TryGetValue(client,out seen) && percent<=seen)continue;
                clients[client]=percent;
                engines.TryGetValue(engine,out total);
                engines[engine]=total+percent-seen;
            }
            double peak=double.NaN;
            foreach(double total in engines.Values)
                if(double.IsNaN(peak)||total>peak)peak=total;
            return Math.Min(100.0,peak);
        }
        double Gpu()
        {
            if(IntPtr.Size!=8)return double.NaN;
            uint bytes=0,count;
            if(PdhGetFormattedCounterArrayW(first,DoubleFormat,ref bytes,out count,IntPtr.Zero)!=MoreData)return double.NaN;
            for(int i=0;i<3 && bytes>=24 && bytes<=16*1024*1024;i++)
            {
                uint capacity=bytes;
                IntPtr block=Marshal.AllocHGlobal((int)capacity);
                try
                {
                    uint status=PdhGetFormattedCounterArrayW(first,DoubleFormat,ref bytes,out count,block);
                    if(status==MoreData)continue;
                    if(status!=0 || count>capacity/24)return double.NaN;
                    return Busiest(block,count);
                }
                finally { Marshal.FreeHGlobal(block); }
            }
            return double.NaN;
        }

        public void Collect(MachineSample value,bool reset,long now,Func<bool> cancelled,VolumeSample local=null)
        {
            if(now<retry)return;
            try
            {
                if(query==IntPtr.Zero){
                    if(!Open()){Backoff(now);return;}
                    if(cancelled!=null && cancelled())return;
                }
                if(PdhCollectQueryData(query)!=0){Backoff(now);return;}
                if(source==Source.EcZone){
                    // This is an instantaneous gauge. It has no rate warm-up.
                    if(cancelled!=null && cancelled())return;
                    value.EcTemperature=EcCelsius(CounterValue(first,DoubleFormat|0x1000)); // NOSCALE
                    if(double.IsNaN(value.EcTemperature))Backoff(now);
                    return;
                }
                if(!ready || reset){ready=true;return;}
                if(cancelled!=null && cancelled())return;
                bool missing;
                if(source==Source.Gpu)
                {
                    value.Gpu=Gpu();missing=double.IsNaN(value.Gpu);
                }
                else
                {
                    double read=CounterValue(first),write=CounterValue(second);
                    if(local==null){value.ReadRate=read;value.WriteRate=write;}
                    else{local.ReadRate=read;local.WriteRate=write;}
                    missing=double.IsNaN(read)&&double.IsNaN(write);
                }
                if(!missing)misses=0;
                else if(++misses>=3)Backoff(now);
            }
            catch(Exception) { Backoff(now); }
        }
        void Backoff(long now)
        {
            Dispose();
            retry=now+Stopwatch.Frequency*30;
        }
        public void Dispose()
        {
            if(query!=IntPtr.Zero)try { PdhCloseQuery(query); } catch(Exception) { }
            query=first=second=IntPtr.Zero;ready=false;misses=0;retry=0;
        }
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        gpu.Dispose();disk.Dispose();RetainReaders("");CloseHeat();CloseEc();previous=null;
    }
}
