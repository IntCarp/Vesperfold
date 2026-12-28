using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Xml.Serialization;
using Microsoft.Win32;
using Forms=System.Windows.Forms;
using Bounds=System.Drawing.Rectangle;

public sealed class MonitorOptions {
    internal const int AllMetrics=511;
    internal const int MinWidth=230,DefaultWidth=261,MaxWidth=4096,MaxHeight=4096;
    [XmlAttribute] public bool Enabled,Compact=true,Borderless=true,ClearPanel,UseAccent;
    [XmlAttribute] public bool ClickThrough,Locked,Fold,Positioned;
    [XmlAttribute] public int X,Y,Width=DefaultWidth,Mask=63,Period=2,Alpha=164;
    [XmlAttribute,System.ComponentModel.DefaultValue(0)] public int CustomHeight=0;
    [XmlAttribute] public string Drives="";
    [XmlAttribute,System.ComponentModel.DefaultValue(48)] public int DiskSelection=48;
    public MonitorOptions Copy(){return (MonitorOptions)MemberwiseClone();}
    public void Normalize(){
        Mask&=AllMetrics;if(Mask==0)Mask=3;
        DiskSelection&=48;
        if((Mask&48)!=0)DiskSelection=Mask&48;
        else if(DiskSelection==0)DiskSelection=48;
        Drives=MeterDisks.Normalize(Drives);
        if(Period!=1&&Period!=2&&Period!=5)Period=2;
        Width=Math.Max(MinWidth,Math.Min(MaxWidth,Width));
        CustomHeight=CustomHeight<=0?0:Math.Max(MinHeight,Math.Min(MaxHeight,CustomHeight));
        Alpha=Math.Max(13,Math.Min(230,Alpha));
        if(X< -200000||Y< -200000||X>200000||Y>200000)Positioned=false;
    }
    internal int MinHeight {get{return Compact?55:87;}}
    [XmlIgnore] public double NaturalHeight {get{return (Compact?31:45)+MonitorView.BodyHeight(Mask,Compact,Drives);}}
    [XmlIgnore] public double ExpandedHeight {get{return CustomHeight>0?CustomHeight:NaturalHeight;}}
    [XmlIgnore] public double Height {get{return Fold?33:ExpandedHeight;}}
    internal void ResetSize(){Width=DefaultWidth;CustomHeight=0;}
    internal void FitRows(MonitorView view,double available){
        // Never compress labels below their designed height. A larger card
        // divides its extra room evenly between selected rows only.
        view.Height=Math.Max(MonitorView.BodyHeight(Mask,Compact,Drives),available);
        foreach(System.Windows.Controls.RowDefinition row in view.RowDefinitions)
            if(row.Height.Value>0&&!row.Height.IsStar)row.Height=new GridLength(1,GridUnitType.Star);
    }
    internal void Pin(Bounds position){
        Positioned=true;X=position.Left;Y=position.Top;
    }
    internal void PreservePause(MonitorOptions previous){
        if(!previous.Enabled)Enabled=false;
        if(previous.Fold)Fold=true;
    }
}

// One serialized sampler. The generation gate prevents stale readings and UI work
// from an earlier visibility state from being delivered after stop/reconfigure.
internal sealed class MeterPump : IDisposable {
    readonly object gate=new object();
    readonly Action<Action> send;
    readonly Action<MachineSample> update;
    Thread thread;
    int mask,period,version;
    string drives="";
    bool disposed,queued;
    MachineSample last;
    public MeterPump(Action<Action> dispatcher,Action<MachineSample> deliver){send=dispatcher;update=deliver;}
    public void Configure(int selected,int seconds){Configure(selected,seconds,"");}
    public void Configure(int selected,int seconds,string letters){
        letters=(selected&48)!=0?MeterDisks.Normalize(letters):"";
        lock(gate){
            if(disposed||mask==selected&&(selected==0||period==seconds&&drives==letters))return;
            mask=selected;period=seconds;drives=letters;version++;last=null;
            if(thread==null&&selected!=0){
                thread=new Thread(Run){IsBackground=true,Name="Vesperfold.SystemStats",Priority=ThreadPriority.BelowNormal};
                thread.Start();
            }
            Monitor.PulseAll(gate);
        }
    }
    void Run(){
        for(;;){
            int id,active,interval;string selectedDrives;
            lock(gate){
                if(disposed||mask==0){thread=null;Monitor.PulseAll(gate);return;}
                id=version;active=mask;interval=1000*period;selectedDrives=drives;
            }
            try{
                using(var counters=new Telemetry()){
                    Func<bool> cancelled=()=>Volatile.Read(ref version)!=id;
                    while(true){
                        var sw=Stopwatch.StartNew();
                        lock(gate){if(id!=version||disposed)break;}
                        MachineSample point;
                        try{point=counters.Read(active,cancelled,selectedDrives);}catch(Exception){point=new MachineSample();}
                        bool notify=false;
                        lock(gate){
                            if(id!=version||disposed)break;
                            last=point;
                            if(!queued){queued=notify=true;}
                        }
                        if(notify)send(Dispatch);
                        lock(gate){
                            if(id!=version||disposed)break;
                            Monitor.Wait(gate,Math.Max(100,interval-(int)sw.ElapsedMilliseconds));
                            if(id!=version||disposed)break;
                        }
                    }
                }
            }catch(Exception){
                lock(gate){if(id==version&&!disposed)Monitor.Wait(gate,Math.Max(2000,interval));}
            }
        }
    }
    void Dispatch(){
        MachineSample item;
        lock(gate){
            queued=false;item=last;last=null;
            if(disposed||mask==0||item==null)return;
        }
        update(item);
    }
    public bool WaitIdle(int timeout){
        Thread t;lock(gate)t=thread;
        return t==null||t.Join(timeout);
    }
    public void Dispose(){
        lock(gate){if(disposed)return;disposed=true;version++;last=null;mask=0;Monitor.PulseAll(gate);}
        WaitIdle(750);
    }
}

internal static class MeterPlacement {
    public static Bounds Choose(Bounds area,int width,int height,int side,int gap,IList<Bounds> occupied) {
        width=Math.Max(1,Math.Min(area.Width,width));height=Math.Max(1,Math.Min(area.Height,height));
        int idealX=area.Right-width-side,idealY=area.Top;
        var xs=new HashSet<int>{idealX,area.Right-width,area.Left,area.Left+gap};
        var ys=new HashSet<int>{idealY,area.Bottom-height,area.Bottom-height-gap};
        var ideal=new Bounds(idealX,idealY,width,height);
        if(area.Contains(ideal)&&!occupied.Any(ideal.IntersectsWith))return ideal;
        // Bound the candidate grid on highly fragmented multi-monitor layouts.
        // All boxes still take part in collision scoring.
        foreach(var b in occupied.Where(b=>b.IntersectsWith(area)).OrderBy(b=>Math.Abs(b.Left-idealX)+b.Top-area.Top).Take(48)){
            xs.Add(b.Left);xs.Add(b.Right-width);xs.Add(b.Right+gap);xs.Add(b.Left-gap-width);
            ys.Add(b.Top);ys.Add(b.Bottom-height);ys.Add(b.Bottom+gap);ys.Add(b.Top-gap-height);
        }
        var result=new Bounds(area.Left,area.Top,width,height);
        long best=Int64.MaxValue;
        foreach(var x in xs)foreach(var y in ys){
            if(x<area.Left||y<area.Top||x>area.Right-width||y>area.Bottom-height)continue;
            var candidate=new Bounds(x,y,width,height);
            long score=Math.Min(Math.Abs(x-idealX),Math.Abs(x-area.Left)+width/2)*4L+y-area.Top;
            if(score>=best)continue;
            foreach(var box in occupied){
                var hit=Bounds.Intersect(box,candidate);
                score+=1000L*hit.Width*hit.Height;
                if(score>=best)break;
            }
            if(score<best){best=score;result=candidate;}
        }
        return result;
    }
    public static Bounds Fit(Bounds area,int x,int y,int width,int height){
        width=Math.Min(area.Width,width);height=Math.Min(area.Height,height);
        return new Bounds(Math.Min(area.Right-width,Math.Max(area.Left,x)),Math.Min(area.Bottom-height,Math.Max(area.Top,y)),width,height);
    }
    static int Edge(int requested,int room,int min,int max){
        // Persist whole DIPs. Rounding back to physical pixels must never
        // push the right/bottom edge past the monitor and move the origin.
        int limit=Math.Min(max,(int)Math.Round(Desk.Dip(room)));
        if(Desk.PX(limit)>room)limit--;
        int wanted=Math.Max(min,(int)Math.Round(Desk.Dip(requested)));
        return Math.Max(1,Math.Min(room,Desk.PX(Math.Max(min,Math.Min(limit,wanted)))));
    }
    internal static Bounds Resize(Bounds work,Bounds start,int dx,int dy,MonitorOptions m){
        int width=Edge(start.Width+dx,work.Right-start.Left,MonitorOptions.MinWidth,MonitorOptions.MaxWidth);
        int height=Edge(start.Height+dy,work.Bottom-start.Top,m.MinHeight,MonitorOptions.MaxHeight);
        return new Bounds(start.Left,start.Top,width,height);
    }
    public static Bounds Resolve(MonitorOptions m){
        var w=Desk.PX(m.Width);var h=Desk.PX(m.Height);
        if(m.Positioned){
            var screen=Forms.Screen.FromPoint(new System.Drawing.Point(m.X+w/2,m.Y+Desk.PX(14)));
            return Fit(screen.WorkingArea,m.X,m.Y,w,h);
        }
        var work=Forms.Screen.PrimaryScreen.WorkingArea;
        var used=Desk.Data.Boxes.Select(b=>new Bounds(b.X,b.Y,b.W,b.H)).ToList();
        if(Desk.Data.Managed)used.Add(new Bounds(work.Left,work.Top,Desk.PX(Frame.LeftWidth(Desk.Dip(work.Height))+9),work.Height));
        // Choose an anchor for the whole card once, including when only the
        // header is shown, so the header stays put across fold/unfold.
        var target=Choose(work,w,Desk.PX(m.ExpandedHeight),Desk.PX(11),Desk.PX(3),used);
        return Fit(work,target.X,target.Y,w,h);
    }
}

internal static partial class Desk {
    static readonly List<MachineSample> samples=new List<MachineSample>(60);
    public static IList<MachineSample> MeterSamples {get{return samples;}}
    static MeterWindow meter;
    static MeterPump pump;
    static bool sleeping,lockedSession,observing;
    static int accentPreviews;
    internal static bool LiveSourcesAllowed {get{return !Closing&&!Hidden&&!lockedSession&&!sleeping;}}
    internal static bool LiveSourceVisible(Box b){
        if(!LiveSourcesAllowed)return false;
        if(!b.Fold)return true;
        foreach(var w in windows)if(w.Model==b)return w.BodyVisible;
        return false;
    }
    public static void AccentPreview(bool open){
        if(Testing||Closing)return;
        accentPreviews=Math.Max(0,accentPreviews+(open?1:-1));SyncAccent();
    }
    static void SyncAccent(){
        if(Testing||Closing||Data==null)return;
        var m=Data.Monitor;
        bool needed=accentPreviews>0||(!Hidden&&
            (m.Enabled&&!m.Borderless&&m.UseAccent||Data.Boxes.Any(b=>!b.NoEdge&&b.SystemBorder)));
        if(needed==observing)return;
        observing=needed;
        if(needed){SystemAccent.Start();PaintAccent();}else SystemAccent.Stop();
    }
    [DllImport("wtsapi32.dll")] static extern bool WTSQuerySessionInformationW(IntPtr server,int session,int kind,out IntPtr data,out int length);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr data);
    // x64 WTSINFOEXW.Level1 starts at offset 8. SessionFlags = 0 means locked
    // on the supported Windows 10/11 desktops, including starts during a lock.
    static int sessionRetries;
    internal static bool SessionAvailable(int size,int level,int state,int flags){
        return size>=20&&level==1&&state==0&&flags==1;
    }
    static bool InitiallyLocked(){
        IntPtr info;int size;
        if(WTSQuerySessionInformationW(IntPtr.Zero,-1,25,out info,out size)){
            try{
                if(info!=IntPtr.Zero&&size>=20&&Marshal.ReadInt32(info)==1){
                    int state=Marshal.ReadInt32(info,12),flags=Marshal.ReadInt32(info,16);
                    if(flags==0||flags==1){
                        sessionRetries=0;
                        return !SessionAvailable(size,1,state,flags);
                    }
                }
            }finally{WTSFreeMemory(info);}
        }
        // Unknown session state never starts collection. A later explicit
        // unlock remains authoritative, even if WTS is unavailable.
        if(sessionRetries<3)sessionRetries++;
        else sessionRetries=0;
        return true;
    }
    static int samplingMask,samplingPeriod;
    static string samplingDrives="";
    static void StartVisuals(){
        SystemAccent.Changed+=PaintAccent;
        SystemEvents.SessionSwitch+=SwitchSession;SystemEvents.PowerModeChanged+=Power;
        lockedSession=InitiallyLocked();SyncAccent();
    }
    static void StopVisuals(){
        if(Testing)return;
        SystemEvents.SessionSwitch-=SwitchSession;SystemEvents.PowerModeChanged-=Power;
        SystemAccent.Changed-=PaintAccent;SystemAccent.Stop();
        if(pump!=null){pump.Dispose();pump=null;}
        samples.Clear();
    }
    static void PaintAccent(){
        if(Closing)return;
        foreach(var w in windows)w.UpdateAccent();
        if(meter!=null)meter.PaintSurface();
        MeterPanel.UpdateSample();
    }
    static void SwitchSession(object sender,SessionSwitchEventArgs args){
        var reason=args.Reason;
        if(reason!=SessionSwitchReason.SessionLock&&reason!=SessionSwitchReason.SessionUnlock&&
            reason!=SessionSwitchReason.RemoteDisconnect&&reason!=SessionSwitchReason.RemoteConnect&&
            reason!=SessionSwitchReason.ConsoleDisconnect&&reason!=SessionSwitchReason.ConsoleConnect)return;
        Post(delegate{
            sessionRetries=0;
            lockedSession=reason==SessionSwitchReason.SessionLock||reason==SessionSwitchReason.RemoteDisconnect||reason==SessionSwitchReason.ConsoleDisconnect||
                (reason!=SessionSwitchReason.SessionUnlock&&InitiallyLocked());
            RefreshUsage();
        });
    }
    static void Power(object sender,PowerModeChangedEventArgs args){
        if(args.Mode!=PowerModes.Suspend&&args.Mode!=PowerModes.Resume)return;
        Post(delegate{sleeping=args.Mode==PowerModes.Suspend;if(!sleeping)lockedSession=InitiallyLocked();RefreshUsage();});
    }
    static void RefreshUsage(){
        if(!Testing){
            if(!LiveSourcesAllowed)NativeLayer.ObserveDesktop(false);
            else RepairLayers();
        }
        SyncSampling();Activity.Tick();Soon();
        SyncDoubleClick();
    }
    static void Receive(MachineSample s){
        if(!LiveSourcesAllowed||samplingMask==0||!Data.Monitor.Enabled||Data.Monitor.Fold||meter==null)return;
        if(samples.Count>0&&(s.At-samples.Last().At).TotalSeconds>samplingPeriod*3+2)samples.Clear();
        if(samples.Count>=60)samples.RemoveAt(0);
        samples.Add(s);meter.RenderValues();MeterPanel.UpdateSample();
    }
    internal static int LiveMask(MonitorOptions opt,bool active,bool visible){
        return active&&visible&&opt.Enabled&&!opt.Fold?opt.Mask&MonitorOptions.AllMetrics:0;
    }
    static void SyncSampling(){
        if(Testing||Closing)return;
        var options=Data.Monitor;
        int next=LiveMask(options,LiveSourcesAllowed,meter!=null&&meter.IsVisible&&meter.WindowState!=WindowState.Minimized);
        if(next!=0&&NativeLayer.Covered(meter.Hwnd))next=0;
        string selected=(next&48)==0?"":MeterDisks.Normalize(options.Drives);
        if(next==samplingMask&&(next==0||options.Period==samplingPeriod&&selected==samplingDrives))return;
        samplingMask=next;samplingPeriod=options.Period;samplingDrives=selected;samples.Clear();
        if(pump==null&&next!=0)pump=new MeterPump(Post,Receive);
        if(pump!=null)pump.Configure(next,samplingPeriod,selected);
        if(meter!=null)meter.RenderValues();MeterPanel.UpdateSample();
    }
    static void ApplyMeter(){
        if(Testing||Closing)return;
        var options=Data.Monitor;options.Normalize();SyncAccent();
        if(options.Enabled&&!options.Positioned&&(options.Locked||Data.Locked)){
            options.Pin(meter!=null?meter.LockAnchor:MeterPlacement.Resolve(options));Changed();
        }
        MeterPanel.SyncLock();
        if(!options.Enabled||Hidden){
            if(meter!=null){
                if(!options.Enabled){meter.Close();meter=null;}
                else meter.Hide();
            }
        }else{
            if(meter==null){
                meter=new MeterWindow(false);
                meter.StateChanged+=(source,args)=>{if(ReferenceEquals(source,meter))SyncSampling();};
                meter.IsVisibleChanged+=(source,args)=>{if(ReferenceEquals(source,meter))SyncSampling();};
            }
            meter.Apply(options);
            if(!meter.IsVisible)meter.Show();
            meter.UpdateInput();
        }
        SyncSampling();
    }
    static IEnumerable<IntPtr> LayerHandles(){
        if(FileBandHandle!=IntPtr.Zero)yield return FileBandHandle;
        if(meter!=null&&meter.IsVisible)yield return meter.Hwnd;
        foreach(var w in windows)if(w.IsVisible)yield return w.Hwnd;
    }
    public static void SetMonitor(MonitorOptions options){
        if(options==null)return;
        var next=options.Copy();next.Normalize();
        Snapshot();Data.Monitor=next;Changed();
        if(!Testing){ApplyMeter();ReflowDesktop();Order();Hub.Reload();}
    }
    public static void ModifyMonitor(Action<MonitorOptions> apply){
        var copy=Data.Monitor.Copy();apply(copy);SetMonitor(copy);
    }
    public static void EnableMonitor(){
        if(!Data.Monitor.Enabled||Data.Monitor.Fold)ModifyMonitor(m=>{m.Enabled=true;m.Fold=false;});
    }
    public static void PauseMonitor(){
        if(!Data.Monitor.Enabled||!Data.Monitor.Fold)ModifyMonitor(m=>{m.Enabled=true;m.Fold=true;});
    }
    public static Box MonitorSlot(){
        if(Data==null||Data.Monitor==null||!Data.Monitor.Enabled||Scale<=0)return null;
        var r=meter!=null?meter.Position:MeterPlacement.Resolve(Data.Monitor);
        return new Box{X=r.Left,Y=r.Top,W=r.Width,H=r.Height};
    }
}
