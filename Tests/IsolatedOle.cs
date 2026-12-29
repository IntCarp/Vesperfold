using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using ComData=System.Runtime.InteropServices.ComTypes.IDataObject;
using Com=System.Runtime.InteropServices.ComTypes;
using Effects=System.Windows.DragDropEffects;
using Pixel=System.Drawing.Point;
using Area=System.Drawing.Rectangle;
using Forms=System.Windows.Forms;

// Development-only harness. No user input devices, clipboard, hooks or shell
// windows. The only GUI thread starts on a fresh, non-input desktop and ends
// before we close its handle. There is no fallback to the normal desktop.
internal static class IsolatedOle {
    [DllImport("user32",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern IntPtr CreateDesktopW(string name,IntPtr device,IntPtr mode,uint flags,uint rights,IntPtr attributes);
    [DllImport("user32",SetLastError=true)] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32",SetLastError=true)] static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32",SetLastError=true)] static extern IntPtr GetThreadDesktop(uint id);
    [DllImport("user32",SetLastError=true)] static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint rights);
    [DllImport("user32",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern bool GetUserObjectInformationW(IntPtr obj,int index,StringBuilder result,int length,out int used);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32")] static extern uint GetCurrentProcessId();
    [DllImport("user32")] internal static extern IntPtr WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32")] internal static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32",SetLastError=true)] internal static extern bool PostMessageW(IntPtr hwnd,int msg,IntPtr w,IntPtr l);
    [DllImport("ole32")] internal static extern int DoDragDrop(
        [MarshalAs(UnmanagedType.Interface)] ComData data,[MarshalAs(UnmanagedType.Interface)] IOleSource source,
        int allowed,out int effect);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Startup{
        public int cb;public string reserved,desktop,title;
        public int x,y,w,h,cols,rows,fill,flags;public short show,reserved2;
        public IntPtr pointer,input,output,error;
    }
    [StructLayout(LayoutKind.Sequential)] struct Child{
        public IntPtr process,thread;public uint pid,tid;
    }
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateProcessW(string app,StringBuilder command,IntPtr processAttributes,IntPtr threadAttributes,
        bool inherit,uint flags,IntPtr environment,string cwd,ref Startup info,out Child child);
    [DllImport("kernel32")] static extern uint WaitForSingleObject(IntPtr handle,uint milliseconds);
    [DllImport("kernel32")] static extern bool GetExitCodeProcess(IntPtr process,out int code);
    [DllImport("kernel32")] static extern bool TerminateProcess(IntPtr process,int code);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr handle);
    const string Prefix="VesperfoldOle_";
    static string name;
    static string Log {get{return Path.Combine(Path.GetTempPath(),name+".txt");}}
    static IntPtr desktop;
    static int result=2;
    static string NameOf(IntPtr handle){
        var buffer=new StringBuilder(256);int len;
        if(handle==IntPtr.Zero||!GetUserObjectInformationW(handle,2,buffer,buffer.Capacity*2,out len))
            throw new Win32Exception();
        return buffer.ToString();
    }
    internal static bool Safe(){
        if(desktop==IntPtr.Zero||NameOf(GetThreadDesktop(GetCurrentThreadId()))!=name)return false;
        var input=OpenInputDesktop(0,false,1);
        if(input==IntPtr.Zero)return false;
        try{return NameOf(input)!=name;}
        finally{CloseDesktop(input);}
    }
    internal static bool Own(IntPtr hwnd){
        uint pid;
        return hwnd!=IntPtr.Zero&&GetWindowThreadProcessId(hwnd,out pid)==GetCurrentThreadId()&&pid==GetCurrentProcessId()&&Safe();
    }
    public static void Check(bool ok,string text){FrameDropCheck.Check(ok,text);}
    [MTAThread] public static int Main(string[] args){
        if(args.Length!=0){
            Guid id;
            if(args.Length!=2||args[0]!="--child"||!args[1].StartsWith(Prefix)||
                !Guid.TryParseExact(args[1].Substring(Prefix.Length),"N",out id))return 2;
            name=args[1];
            desktop=GetThreadDesktop(GetCurrentThreadId());
            if(!Safe())return 2;
            using(var log=new StreamWriter(new FileStream(Log,FileMode.CreateNew,FileAccess.Write,FileShare.Read))){
                log.AutoFlush=true;Console.SetOut(log);
                var worker=new Thread(Run){IsBackground=true};
                worker.SetApartmentState(ApartmentState.STA);
                worker.Start();
                if(!worker.Join(18000)){Console.WriteLine("BLOCKED isolated OLE timeout");Environment.Exit(3);}
                return result;
            }
        }
        name=Prefix+Guid.NewGuid().ToString("N");
        // READOBJECTS | CREATEWINDOW | CREATEMENU | ENUMERATE | WRITEOBJECTS.
        // Deliberately do not request DESKTOP_SWITCHDESKTOP.
        desktop=CreateDesktopW(name,IntPtr.Zero,IntPtr.Zero,0,0xc7,IntPtr.Zero);
        if(desktop==IntPtr.Zero){Console.WriteLine("BLOCKED CreateDesktop "+Marshal.GetLastWin32Error());return 2;}
        try{
            // A managed STA can own an OLE helper HWND before the entry point.
            // Start the complete child process on the private desktop instead.
            var exe=Assembly.GetExecutingAssembly().Location;
            var command=new StringBuilder("\""+exe+"\" --child "+name);
            var start=new Startup{cb=Marshal.SizeOf(typeof(Startup)),desktop=name};
            Child child;
            if(!CreateProcessW(exe,command,IntPtr.Zero,IntPtr.Zero,false,0x08000000,IntPtr.Zero,null,ref start,out child))
                throw new Win32Exception();
            try{
                if(WaitForSingleObject(child.process,30000)!=0){
                    TerminateProcess(child.process,3);
                    WaitForSingleObject(child.process,5000);
                    throw new TimeoutException("isolated child");
                }
                if(!GetExitCodeProcess(child.process,out result))throw new Win32Exception();
            }finally{CloseHandle(child.thread);CloseHandle(child.process);}
            if(File.Exists(Log)){
                Console.Write(File.ReadAllText(Log));
                File.Delete(Log);
            }
        }finally{
            if(!CloseDesktop(desktop))throw new Win32Exception();
            desktop=IntPtr.Zero;
            Console.WriteLine("PASS isolated desktop released");
        }
        return result;
    }
    static void Run(){
        try{
            if(!Safe()&&!SetThreadDesktop(desktop))throw new Win32Exception();
            Check(Safe(),"worker on new non-input desktop");
            RunWpf();result=0;
        }catch(Exception e){Console.WriteLine("FAIL "+e);}
    }
    static void RunWpf(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Desk.Testing=true;
        Desk.Home=Path.Combine(Path.GetTempPath(),name);
        Desk.Dirs=new[]{Path.Combine(Desk.Home,"Desktop"),Path.Combine(Desk.Home,"Public")};
        using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))Desk.Scale=g.DpiX/96.0;
        try{Desk.OleRun();Desk.EndDropCheck();Desk.SceneRun();}
        finally{Desk.EndDropCheck();app.Shutdown();}
        Check(Safe()&&!Directory.Exists(Desk.Home)&&Desk.Actions==null,"no user settings directory or live desktop input hooks");
    }
}

[ComVisible(true),Guid("00000121-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IOleSource {
    [PreserveSig]int QueryContinueDrag(int escape,int state);
    [PreserveSig]int GiveFeedback(int effect);
}

[ComVisible(true),ClassInterface(ClassInterfaceType.None)]
public sealed class OleSource:IOleSource {
    readonly IntPtr source;
    readonly Func<bool> ready;
    readonly bool cancel;
    readonly Pixel end;
    public int Queries,Feedback;
    public OleSource(IntPtr source,Func<bool> ready,bool cancel,Pixel end=default(Pixel)){
        this.source=source;this.ready=ready;this.cancel=cancel;this.end=end;
    }
    public bool Queue(int x,int y){
        // Only our dedicated source HWND receives a private queued move.
        // This does not inject a hardware event or move the pointer.
        return IsolatedOle.Own(source)&&IsolatedOle.PostMessageW(source,0x200,(IntPtr)1,(IntPtr)((y<<16)|(x&65535)));
    }
    public int QueryContinueDrag(int escape,int state){
        try{
            Queries++;
            if(escape!=0||Queries>8||!IsolatedOle.Own(source))return 0x40101;
            if(ready())return cancel?0x40101:0x40100;
            return Queue(end.X,end.Y)?0:0x40101;
        }catch{return 0x40101;}
    }
    public int GiveFeedback(int effect){Feedback++;return 0;}
}

internal static partial class Desk {
    [DllImport("shell32",CharSet=CharSet.Unicode)]
    static extern uint DragQueryFileW(IntPtr handle,uint index,StringBuilder name,uint length);
    [DllImport("ole32")] static extern void ReleaseStgMedium(ref Com.STGMEDIUM medium);
    static Com.FORMATETC OleFormat(int id){
        return new Com.FORMATETC{cfFormat=unchecked((short)id),dwAspect=Com.DVASPECT.DVASPECT_CONTENT,
            lindex=-1,tymed=Com.TYMED.TYMED_HGLOBAL};
    }
    static void CheckOlePayload(ComData data,bool export,string item){
        var token=OleFormat(DataFormats.GetDataFormat(IconDrag.Format).Id);
        var fileDrop=OleFormat(15); // CF_HDROP
        CheckDrop(data.QueryGetData(ref token)==0,"private token advertised through OLE FORMATETC");
        if(!export){
            CheckDrop(data.QueryGetData(ref fileDrop)!=0,"internal drag does not advertise CF_HDROP");
            return;
        }
        CheckDrop(data.QueryGetData(ref fileDrop)==0,"explicit export advertises native CF_HDROP");
        Com.STGMEDIUM medium;
        data.GetData(ref fileDrop,out medium);
        try{
            var text=new StringBuilder(512);
            CheckDrop(medium.tymed==Com.TYMED.TYMED_HGLOBAL&&medium.unionmember!=IntPtr.Zero&&
                DragQueryFileW(medium.unionmember,UInt32.MaxValue,null,0)==1&&
                DragQueryFileW(medium.unionmember,0,text,(uint)text.Capacity)>0&&text.ToString()==item,
                "native HDROP contains exactly the synthetic Unicode path");
        }finally{ReleaseStgMedium(ref medium);}
    }
    internal static void OleRun(){
        CheckDrop(Testing&&IsolatedOle.Safe(),"isolated test only");
        ui=Dispatcher.CurrentDispatcher;
        Data=new Layout{Managed=true,ClearPanel=true,Borderless=true};
        SetRendering(true);
        string item=SamplePath("隔离项目.txt");
        var a=new Box{Name="A",W=PX(340),H=PX(286)};
        var b=new Box{Name="B",W=PX(340),H=PX(286)};
        a.Items.Add(item);b.Items.Add(SamplePath("anchor.txt"));
        Data.Loose.Add(SamplePath("left.txt"));
        Data.Boxes.Add(a);Data.Boxes.Add(b);
        Reconcile(); // Seed the same two virtual shell references that Undo restores.
        var initial=Encode(Data);
        OleLeg("A -> B",a,b,item,false,false);
        OleLeg("B -> left",b,null,item,false,false);
        OleLeg("left -> clear A",null,a,item,false,false);
        OleLeg("cancel A -> B",a,b,item,false,true);
        OleLeg("Alt A -> B",a,b,item,true,false);
        CheckDrop(undo.Count==4,"four successful transfers, no undo entry for cancellation");
        for(int i=0;i<4;i++)Undo();
        CheckDrop(initial.SequenceEqual(Encode(Data))&&!HasUndo,"all undo snapshots restore the starting layout");
        Console.WriteLine("COMPLETE 5 system DoDragDrop calls");
    }
    static void OleLeg(string label,Box sourceModel,Box targetModel,string item,bool export,bool cancel){
        Console.WriteLine("TEST "+label);
        CheckDrop(IsolatedOle.Safe()&&windows.Count==0,"test desktop is private and previous frames are closed");
        var before=Encode(Data);int steps=undo.Count;
        var sourceItems=sourceModel==null?Data.Loose:sourceModel.Items;
        var targetItems=targetModel==null?Data.Loose:targetModel.Items;
        CheckDrop(sourceItems.Contains(item)&&!targetItems.Contains(item),"only the source holds the synthetic reference");
        var from=new Frame(sourceModel);var to=new Frame(targetModel);
        windows.Add(from);windows.Add(to);from.Build();to.Build();
        DisplayFixture();
        var origin=new WindowInteropHelper(from).Handle;
        var target=new WindowInteropHelper(to).Handle;
        CheckDrop(IsolatedOle.Own(origin)&&IsolatedOle.Own(target)&&origin!=target&&
            IsolatedOle.IsWindowVisible(origin)&&IsolatedOle.IsWindowVisible(target),
            "two nonactivated application windows belong to the isolated thread");
        using(var drag=new TestDrag(from,item)){
            if(export){
                Dragging.Exporting=true;
                var batch=new System.Collections.Specialized.StringCollection();
                batch.Add(item);drag.DataObject.SetFileDropList(batch);
            }
            var native=(ComData)drag.DataObject;
            CheckOlePayload(native,export,item);
            var p=targetModel==null?to.DropItem(targetItems[0],false):to.DropBlank;
            to.Left=-p.X;to.Top=-p.Y;
            from.Left=500;from.Top=0;
            int enters=0,overs=0,drops=0,starts=0,leaves=0,exits=0;
            bool format=false,expectedPoint=false;
            from.AddHandler(DragDrop.DragEnterEvent,new DragEventHandler(delegate{starts++;}),true);
            from.AddHandler(DragDrop.DragLeaveEvent,new DragEventHandler(delegate{leaves++;}),true);
            to.AddHandler(DragDrop.DragEnterEvent,new DragEventHandler(delegate(object sender,DragEventArgs e){
                enters++;
                format=e.Data.GetDataPresent(DataFormats.FileDrop,false)==export&&
                    Object.Equals(e.Data.GetData(IconDrag.Format,false),drag.DataObject.GetData(IconDrag.Format,false));
                expectedPoint=(e.GetPosition(to)-p).Length<2;
            }),true);
            to.AddHandler(DragDrop.DragOverEvent,new DragEventHandler(delegate{overs++;}),true);
            to.AddHandler(DragDrop.DragLeaveEvent,new DragEventHandler(delegate{exits++;}),true);
            to.AddHandler(DragDrop.DropEvent,new DragEventHandler(delegate{drops++;}),true);
            FrameDropCheck.Pump();
            var xy=from.PointToScreen(from.DropItem(item,false));
            var start=new Pixel((int)xy.X,(int)xy.Y);var end=new Pixel(0,0);
            // Wait for WPF's layered alpha plane to be presented to USER32.
            for(int i=0;i<50;i++){
                if(IsolatedOle.WindowFromPoint(start)==origin&&IsolatedOle.WindowFromPoint(end)==target)break;
                Thread.Sleep(16);FrameDropCheck.Pump();
            }
            CheckDrop(IsolatedOle.Own(target)&&IsolatedOle.WindowFromPoint(start)==origin&&
                IsolatedOle.WindowFromPoint(end)==target&&(targetModel==null||targetModel.NoFill&&targetModel.NoEdge&&to.BlankPixel()==1),
                "isolated USER32 hit test reaches both actual application windows");
            var expected=export?Effects.Link:Effects.Move;
            var modes=export?Effects.Link|Effects.Copy:DropModes;
            var source=new OleSource(origin,()=>overs>0,cancel);int effect;
            CheckDrop(source.Queue((int)xy.X,(int)xy.Y),"prime local source queue");
            int hr=IsolatedOle.DoDragDrop(native,source,(int)modes,out effect);
            Console.WriteLine("OLE hr={0:X8} effect={1} queries={2} feedback={3} source={7}/{8} enter/over/drop={4}/{5}/{6}",
                hr,effect,source.Queries,source.Feedback,enters,overs,drops,starts,leaves);
            CheckDrop(starts==1&&leaves==1&&enters==1&&overs>0&&format&&expectedPoint,
                "system OLE crosses HWNDs, preserves the token, format and target point");
            CheckDrop(cancel?hr==0x40101&&effect==0&&drops==0&&exits==1:
                hr==0x40100&&effect==(int)expected&&drops==1,"OLE result agrees with the WPF target");
            var action=drag.Finish(cancel?Effects.None:(Effects)effect);
            CheckDrop((action==null)==cancel&&before.SequenceEqual(Encode(Data))&&steps==undo.Count&&
                windows.All(f=>f.SurfaceIdle),"cleanup precedes all changes");
            if(action!=null){
                action();action();
                CheckDrop(!sourceItems.Contains(item)&&targetItems.Count(s=>s==item)==1&&undo.Count==steps+1&&
                    All().Count(s=>s==item)==1,"deferred transfer commits once without duplicates");
            }
        }
        foreach(var frame in windows.ToArray())frame.Close();
        windows.Clear();FrameDropCheck.Pump();
    }
}

// A private, process-local shell-shaped window tree, never registered as the
// shell with Windows. Only the test assembly's GetShellWindow returns it.
internal sealed class SceneHost:IDisposable {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct WindowClass {
        public uint style;public IntPtr procedure;public int clsExtra,windowExtra;
        public IntPtr instance,icon,cursor,brush;public string menu,name;
    }
    [StructLayout(LayoutKind.Sequential)] struct Controls {public int size,classes;}
    [DllImport("comctl32")] static extern bool InitCommonControlsEx(ref Controls options);
    [DllImport("user32",SetLastError=true,CharSet=CharSet.Unicode)] static extern ushort RegisterClassW(ref WindowClass cls);
    [DllImport("user32",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool UnregisterClassW(string name,IntPtr instance);
    [DllImport("user32",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern IntPtr CreateWindowExW(uint ex,string cls,string title,uint style,int x,int y,int w,int h,
        IntPtr parent,IntPtr menu,IntPtr instance,IntPtr param);
    [DllImport("user32")] static extern IntPtr DefWindowProcW(IntPtr hwnd,uint msg,IntPtr w,IntPtr l);
    [DllImport("user32")] static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32")] static extern IntPtr SetActiveWindow(IntPtr hwnd);
    [DllImport("user32")] static extern IntPtr GetActiveWindow();
    [DllImport("user32")] static extern IntPtr GetFocus();
    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr hwnd,int cmd);
    [DllImport("user32")] static extern int GetWindowLongW(IntPtr hwnd,int slot);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);
    delegate IntPtr Procedure(IntPtr hwnd,uint msg,IntPtr w,IntPtr l);
    static readonly Procedure proc=DefWindowProcW;
    static IntPtr host,view;
    static readonly IntPtr instance=GetModuleHandleW(null);
    static readonly string[] classes={"Progman","SHELLDLL_DefView","VesperfoldFixtureApp"};
    int registered;
    internal static IntPtr Shell {get{return IsolatedOle.Own(host)?host:IntPtr.Zero;}}
    internal static IntPtr View {get{return IsolatedOle.Own(view)?view:IntPtr.Zero;}}
    static IntPtr Make(string cls,uint ex,uint style,IntPtr parent,Area area){
        var h=CreateWindowExW(ex,cls,"",style,parent==IntPtr.Zero?area.X:0,parent==IntPtr.Zero?area.Y:0,
            area.Width,area.Height,parent,IntPtr.Zero,instance,IntPtr.Zero);
        if(!IsolatedOle.Own(h))throw new Win32Exception();
        return h;
    }
    internal SceneHost(Area area){
        if(!Desk.Testing||!IsolatedOle.Safe()||host!=IntPtr.Zero)throw new InvalidOperationException("private test desktop required");
        try{
            var c=new Controls{size=8,classes=1};
            if(!InitCommonControlsEx(ref c))throw new Win32Exception();
            foreach(var name in classes){
                var cls=new WindowClass{procedure=Marshal.GetFunctionPointerForDelegate(proc),name=name,instance=instance};
                if(RegisterClassW(ref cls)==0)throw new Win32Exception();
                registered++;
            }
            host=Make(classes[0],0x08000080,0x80000000,IntPtr.Zero,area);
            view=Make(classes[1],0,0x50000000,host,area);
            Make("SysListView32",0,0x40000000,view,area);
            if(!SetWindowPos(host,(IntPtr)1,0,0,0,0,0x253))throw new Win32Exception();
            IsolatedOle.Check(NativeLayer.DropHost()==host,"shell-shaped fixture has a visible view and a hidden mock icon list");
        }catch{Dispose();throw;}
    }
    internal static bool Above(IntPtr high,IntPtr low){
        if(!IsolatedOle.Own(high)||!IsolatedOle.Own(low)||(GetWindowLongW(high,-20)&8)!=0)return false;
        for(int i=0;i<64;i++){
            low=GetWindow(low,3);
            if(low==IntPtr.Zero)return false;
            if(low==high)return true;
        }
        return false;
    }
    internal static void RaiseIcon(IntPtr own){
        if(!IsolatedOle.Own(own)||!SetWindowPos(own,IntPtr.Zero,0,0,0,0,0x213))throw new InvalidOperationException("test order");
    }
    internal static void Below(IntPtr own,IntPtr neighbour){
        if(!IsolatedOle.Own(own)||!IsolatedOle.Own(neighbour)||own==neighbour||
            !SetWindowPos(own,neighbour,0,0,0,0,0x213))throw new InvalidOperationException("isolated neighbour order");
    }
    internal static void LowerDesktop(){
        if(Shell==IntPtr.Zero||!SetWindowPos(host,(IntPtr)1,0,0,0,0,0x213))
            throw new InvalidOperationException("isolated shell reset");
    }
    internal static bool Adjacent(IntPtr high,IntPtr low){
        return IsolatedOle.Own(high)&&IsolatedOle.Own(low)&&GetWindow(low,3)==high;
    }
    internal static bool NotTopmost(IntPtr own){
        return IsolatedOle.Own(own)&&(GetWindowLongW(own,-20)&8)==0;
    }
    internal sealed class HiddenNeighbour:IDisposable {
        internal readonly IntPtr Handle;
        internal HiddenNeighbour(){
            if(Shell==IntPtr.Zero)throw new InvalidOperationException("private desktop required");
            Handle=Make(classes[2],0,0x80000000,IntPtr.Zero,new Area(0,0,2,2));
        }
        public void Dispose(){DestroyWindow(Handle);}
    }
    internal static void MoveLocal(IntPtr own,Pixel position,bool requestTop){
        if(!IsolatedOle.Own(own)||!SetWindowPos(own,IntPtr.Zero,position.X,position.Y,0,0,requestTop?0x211u:0x215u))
            throw new InvalidOperationException("local window move");
    }
    // SetActiveWindow only addresses the calling GUI thread. No operation on
    // the foreground window of the user's input desktop is needed.
    internal static bool ActivateLocal(IntPtr own){
        if(!IsolatedOle.Own(own))throw new InvalidOperationException("test activation");
        SetActiveWindow(own);
        return GetActiveWindow()==own;
    }
    internal static bool ActiveLocal(IntPtr own){return IsolatedOle.Own(own)&&GetActiveWindow()==own;}
    internal static bool NoActivate(IntPtr own){return IsolatedOle.Own(own)&&(GetWindowLongW(own,-20)&0x08000000)!=0;}
    internal static bool NativeFocus(IntPtr own){return IsolatedOle.Own(own)&&GetFocus()==own;}
    internal sealed class OrdinaryWindow:IDisposable {
        internal readonly IntPtr Handle;
        internal OrdinaryWindow(Pixel center){
            if(Shell==IntPtr.Zero)throw new InvalidOperationException("private desktop required");
            Handle=Make(classes[2],0,0x00cf0000,IntPtr.Zero,new Area(center.X-122,center.Y-98,244,196));
            if(!SetWindowPos(Handle,IntPtr.Zero,0,0,0,0,0x253))throw new Win32Exception();
        }
        public void Dispose(){DestroyWindow(Handle);}
    }
    public void Dispose(){
        if(host!=IntPtr.Zero){DestroyWindow(host);host=view=IntPtr.Zero;}
        while(registered>0)UnregisterClassW(classes[--registered],instance);
    }
}

internal sealed partial class DesktopDrop {
    internal IntPtr SurfaceAt(Pixel point){
        if(!IsolatedOle.Safe()||!NativeLayer.CheckDrops(host,handles))return IntPtr.Zero;
        return surfaces.Single(s=>{var area=s.Area;return area.Contains(point);}).Handle;
    }
}

internal sealed partial class DesktopActions {
    internal static bool EmptyForGesture(Pixel at){
        if(!Desk.Testing||!IsolatedOle.Safe()||SceneHost.Shell==IntPtr.Zero)throw new InvalidOperationException();
        return Blank(new Point(at.X,at.Y));
    }
}

internal static partial class Desk {
    static Pixel ScreenPixel(Frame frame,Point p){
        var at=frame.PointToScreen(p);
        return new Pixel((int)Math.Round(at.X),(int)Math.Round(at.Y));
    }
    static bool WaitHit(Func<bool> check){
        for(int i=0;i<50;i++){
            FrameDropCheck.Pump();
            if(check())return true;
            Thread.Sleep(16);
        }
        return false;
    }
    static void ShowScene(Area area){
        DisplayFixture();
        foreach(var f in windows){
            if(!IsolatedOle.Own(f.Hwnd))throw new InvalidOperationException("unexpected HWND owner");
            f.Left=Dip(f.Placed?f.Positioned.X:f.Model==null?area.Left+PX(8):f.Model.X);
            f.Top=Dip(f.Placed?f.Positioned.Y:f.Model==null?area.Top+PX(6):f.Model.Y);
        }
        FrameDropCheck.Pump();Order();
    }
    static void DesktopPairs(Area area){
        var frame=windows.Single(w=>w.Model!=null);
        Pixel corner=ScreenPixel(frame,new Point(frame.Width-1,frame.Height-1));
        CheckDrop(WaitHit(()=>IsolatedOle.WindowFromPoint(corner)==frame.Hwnd)&&!DesktopActions.EmptyForGesture(corner),
            "a transparent borderless resize corner remains a native hit and cannot hide the desktop");
        foreach(bool global in new[]{false,true}){
            frame.Model.Locked=!global;Data.Locked=global;
            Refresh();ShowScene(area);
            CheckDrop(WaitHit(()=>IsolatedOle.WindowFromPoint(corner)==SceneHost.View),
                "locked clear corner passes through to the desktop without a resize target");
            frame.CheckLockedStart();
            frame.Model.Locked=Data.Locked=false;
            Refresh();ShowScene(area);
            CheckDrop(WaitHit(()=>IsolatedOle.WindowFromPoint(corner)==frame.Hwnd),
                "unlock immediately restores the physical resize corner");
        }
        var blank=new Pixel(area.Left+area.Width/2,area.Top+area.Height/2);
        CheckDrop(IsolatedOle.WindowFromPoint(blank)==SceneHost.View&&DesktopActions.EmptyForGesture(blank),
            "the real empty desktop path recognizes the isolated DefView");
        bool previous=Data.Dbl;
        int scope=Data.DblScope;
        SetDoubleClick(true,0);
        MeterPanel.Open();
        var panel=Application.Current.Windows.Cast<Window>().Single(w=>w.Title.Contains("系统监控"));
        try{
            CheckDrop(panel.IsVisible&&IsolatedOle.Own(new WindowInteropHelper(panel).Handle)&&
                !ComponentDispatcher.IsThreadModal&&AllowsGesture(false),"open monitor settings keep desktop gestures available");
            var pair=new DesktopActions.Gesture();
            int distance=DesktopActions.ClickDistance(4,Scale);
            for(int cycle=0;cycle<4;cycle++){
                int fires=0;
                for(int i=0;i<4;i++){
                    int stamp=cycle*300+i*45;
                    int x=blank.X+(i>=2?3:0);
                    var hit=DesktopActions.EmptyForGesture(new Pixel(x,blank.Y))?DesktopTarget(x,blank.Y):IntPtr.Zero;
                    bool fire=pair.AddRaw(i%2==0?1:2,new DesktopActions.Point(x,blank.Y),
                        stamp,stamp+60,500,false,false,hit,distance,distance,distance,distance);
                    if(i==1)pair.Move(new DesktopActions.Point(x+24,blank.Y),distance,distance);
                    if(fire){fires++;BlankDoubleClick();}
                }
                CheckDrop(fires==1&&Hidden==(cycle%2==0)&&clean==Hidden&&panel.IsVisible,
                    "one desktop toggle per pair with open settings, cycle "+(cycle+1));
                if(!Hidden){
                    foreach(var window in windows)window.Build();
                    ShowScene(area);
                    CheckDrop(WaitHit(()=>IsolatedOle.WindowFromPoint(corner)==frame.Hwnd),
                        "restoring the workspace exposes the resize corner");
                }
            }
        }finally{panel.Close();SetDoubleClick(previous,scope);}
    }
    static void CheckOrdinaryWindow(Frame icon,Frame frame,Pixel at){
        int rechecks=0;
        using(var app=new SceneHost.OrdinaryWindow(at)){
            var hwnd=app.Handle;
            Func<bool> protectedOrder=()=>SceneHost.Above(hwnd,frame.Hwnd)&&SceneHost.Above(frame.Hwnd,icon.Hwnd)&&
                IsolatedOle.WindowFromPoint(at)==hwnd;
            bool appActive=SceneHost.ActivateLocal(hwnd);
            CheckDrop(WaitHit(protectedOrder),"an ordinary local window covers the placed icon");
            CheckDrop(appActive,"the isolated thread activates its own ordinary window");
            NativeLayer.Recheck=delegate{rechecks++;Order();};
            try{
                SceneHost.RaiseIcon(icon.Hwnd);
                CheckDrop(protectedOrder(),"HWND_TOP cannot lift a placed icon even before the dispatcher runs");
                FrameDropCheck.Pump();
                CheckDrop(rechecks>0&&protectedOrder(),"the scheduled order check keeps the application above the icon");
                int before=rechecks;
                bool active=SceneHost.ActivateLocal(icon.Hwnd);
                CheckDrop(protectedOrder(),"thread-local activation cannot lift the icon above an ordinary window");
                FrameDropCheck.Pump();
                CheckDrop(active&&rechecks>before&&protectedOrder(),"real WM_ACTIVATE triggers desktop order verification");
                SceneHost.ActivateLocal(hwnd);
                SceneHost.RaiseIcon(frame.Hwnd);
                CheckDrop(protectedOrder(),"HWND_TOP is also suppressed on the transparent frame");
                FrameDropCheck.Pump();
                var home=ScreenPixel(icon,new Point());
                var moved=new Pixel(home.X+11,home.Y+7);
                SceneHost.MoveLocal(icon.Hwnd,moved,true);
                CheckDrop(ScreenPixel(icon,new Point())==moved&&protectedOrder(),
                    "a combined move and raise keeps the move but not the z-order change");
                SceneHost.MoveLocal(icon.Hwnd,home,false);
                var elsewhere=ScreenPixel(frame,frame.DropBlank);
                SceneHost.MoveLocal(hwnd,new Pixel(elsewhere.X-122,elsewhere.Y-98),false);
                CheckDrop(WaitHit(()=>IsolatedOle.WindowFromPoint(at)==icon.Hwnd&&
                    IsolatedOle.WindowFromPoint(elsewhere)==hwnd&&SceneHost.Above(hwnd,icon.Hwnd)),
                    "moving the ordinary window exposes the icon without changing its level");
                SceneHost.MoveLocal(hwnd,new Pixel(at.X-122,at.Y-98),false);
                CheckDrop(WaitHit(protectedOrder),"moving the ordinary window back covers the icon again");
            }finally{NativeLayer.Recheck=null;}
        }
        FrameDropCheck.Pump();
    }
    static void CheckDesktopRecovery(Frame icon,Frame frame,Pixel at){
        Console.WriteLine("TEST a raised desktop with a hidden non-topmost predecessor");
        IntPtr host=SceneHost.Shell,view=SceneHost.View;
        var header=ScreenPixel(frame,new Point(frame.Width*.45,17));
        var gap=ScreenPixel(frame,frame.DropBlank);
        var before=Encode(Data);
        Func<bool> restored=()=>SceneHost.Above(frame.Hwnd,icon.Hwnd)&&
            windows.All(f=>SceneHost.Above(f.Hwnd,host)&&SceneHost.NoActivate(f.Hwnd))&&
            SceneHost.NotTopmost(host)&&IsolatedOle.WindowFromPoint(header)==frame.Hwnd&&
            IsolatedOle.WindowFromPoint(gap)==view;
        using(var helper=new SceneHost.HiddenNeighbour()){
            var hidden=helper.Handle;
            NativeLayer.Recheck=Order;
            try{
                // Only the test Progman is moved. Leave every Vesperfold HWND
                // visible, as happens when the shell jumps above the icons.
                CheckDrop(SceneHost.ActivateLocal(host),"activate only the isolated Progman");
                SceneHost.RaiseIcon(hidden);
                SceneHost.Below(host,hidden);
                CheckDrop(SceneHost.Adjacent(hidden,host)&&!IsolatedOle.IsWindowVisible(hidden)&&
                    SceneHost.NotTopmost(hidden)&&windows.All(f=>IsolatedOle.IsWindowVisible(f.Hwnd)&&SceneHost.Above(host,f.Hwnd))&&
                    IsolatedOle.WindowFromPoint(header)==view&&IsolatedOle.WindowFromPoint(at)==view,
                    "DefView covers all still-visible frames and icons beneath the hidden neighbour");
                CheckDrop(NativeLayer.InsertionAfter(host,IntPtr.Zero)==hidden,
                    "prefer the hidden ordinary neighbour over HWND_TOP");
                Order();
                CheckDrop(WaitHit(()=>restored()&&SceneHost.Above(hidden,frame.Hwnd)&&
                    SceneHost.ActiveLocal(host)&&IsolatedOle.WindowFromPoint(at)==icon.Hwnd),
                    "restore the frame and icon under the hidden neighbour without activating either");
                using(var app=new SceneHost.OrdinaryWindow(at)){
                    IntPtr normal=app.Handle;
                    CheckDrop(SceneHost.ActivateLocal(normal),"activate the ordinary local test window");
                    Func<bool> stable=()=>restored()&&SceneHost.ActiveLocal(normal)&&
                        SceneHost.Above(normal,frame.Hwnd)&&IsolatedOle.WindowFromPoint(at)==normal;
                    SceneHost.Below(hidden,normal);
                    SceneHost.Below(host,hidden);
                    CheckDrop(SceneHost.Adjacent(hidden,host)&&NativeLayer.InsertionAfter(host,normal)==hidden&&
                        IsolatedOle.WindowFromPoint(header)==view,"hidden neighbour wins even with a visible application");
                    Order();
                    CheckDrop(WaitHit(()=>stable()&&SceneHost.Above(hidden,frame.Hwnd)),
                        "repair stays below both the hidden neighbour and the overlapping application");
                    SceneHost.Below(host,normal);
                    CheckDrop(SceneHost.Adjacent(normal,host)&&NativeLayer.InsertionAfter(host,normal)==normal,
                        "a visible ordinary predecessor remains the insertion anchor");
                    Order();
                    CheckDrop(WaitHit(stable),"normal fallback keeps the application over the icon");
                    SceneHost.Below(host,frame.Hwnd);
                    CheckDrop(SceneHost.Above(frame.Hwnd,host)&&SceneHost.Above(host,icon.Hwnd),
                        "partial shell promotion covers just the lower icon band");
                    Order();
                    CheckDrop(WaitHit(stable),"repair the icon band without lifting the transparent frame");
                    SceneHost.LowerDesktop();
                    FrameDropCheck.Pump();Order();FrameDropCheck.Pump();Order();
                    CheckDrop(stable()&&!IsolatedOle.IsWindowVisible(hidden)&&SceneHost.NotTopmost(hidden),
                        "desktop returns to the bottom with no activation, topmost promotion or revealed helper");
                }
            }finally{NativeLayer.Recheck=null;}
        }
        CheckDrop(WaitHit(()=>restored()&&IsolatedOle.WindowFromPoint(at)==icon.Hwnd)&&before.SequenceEqual(Encode(Data)),
            "closing the ordinary application exposes the icon and preserves the saved layout");
    }
    internal static void SceneRun(){
        CheckDrop(Testing&&IsolatedOle.Safe()&&windows.Count==0,"desktop coordinate test is isolated");
        var area=Forms.Screen.PrimaryScreen.WorkingArea;
        using(new SceneHost(area)){
            Data=new Layout{Managed=true,ClearPanel=true,Borderless=true};
            string item=SamplePath("位置测试.txt");
            Data.Loose.Add(item);
            var box=new Box{Name="透明目标",X=area.Right-PX(250),Y=area.Top+PX(22),W=PX(225),H=PX(198)};
            Data.Boxes.Add(box);
            Reconcile();Refresh();ShowScene(area);
            DesktopPairs(area);
            var initial=Encode(Data);
            var slots=new System.Collections.Generic.List<Area>();
            int cw=Frame.CellWidth,ch=Frame.CellHeight;
            for(int x=area.Left+PX(8)+cw;x+cw<=area.Right;x+=cw)
                for(int y=area.Top+PX(6);y+ch<=area.Bottom;y+=ch){
                    var slot=new Area(x,y,cw,ch);
                    if(!slot.IntersectsWith(DesktopObstacle(box)))slots.Add(slot);
                }
            CheckDrop(slots.Count>=2,"two distinct free desktop grid positions");
            var first=slots[0];var last=slots[slots.Count-1];
            DesktopLeg("left -> physical coordinate",area,item,first,false);
            DesktopLeg("placed icon -> new coordinate",area,item,last,false);
            DesktopLeg("placed icon -> transparent frame",area,item,Area.Empty,true);
            CheckDrop(undo.Count==3&&box.Items.Single()==item&&Data.Spots.Count==0&&!Data.Loose.Contains(item),
                "moving back into the frame releases the occupied cell");
            Undo();
            CheckDrop(Data.Spots.Single().X==last.Left+cw/2,"undo restores the second placement");
            Undo();
            CheckDrop(Data.Spots.Single().X==first.Left+cw/2,"undo restores the first placement");
            Undo();
            CheckDrop(initial.SequenceEqual(Encode(Data))&&!HasUndo,"undo restores the entire left-column layout");
            EndDropCheck();
            Console.WriteLine("COMPLETE 3 physical-coordinate system DoDragDrop calls with mock shell");
            FileKeyScene(area);
            HistoryScene(area);
            SearchScene(area);
        }
    }
    static bool historyScene;
    static IntPtr switchDuringRefresh;
    // Recreate just the frame visibility part of ShowFrames, without shell
    // changes or input hooks, on the private non-input desktop.
    static void ShowHistoryFrames(){
        if(!historyScene)return;
        if(!Testing||!IsolatedOle.Safe()||SceneHost.Shell==IntPtr.Zero||Actions!=null||Hidden)
            throw new InvalidOperationException("private history fixture required");
        foreach(var frame in windows){
            if(!frame.IsVisible){
                if(frame.ShowActivated||frame.Left>=-10000||frame.Top>=-10000)throw new InvalidOperationException("unsafe history geometry");
                frame.Show();
            }
            frame.PrepareDropKeys(null);
        }
        Order();
        if(switchDuringRefresh!=IntPtr.Zero){
            CheckDrop(SceneHost.ActivateLocal(switchDuringRefresh),"switch away during the refresh");
            switchDuringRefresh=IntPtr.Zero;
        }
    }
    static void HistoryScene(Area area){
        Console.WriteLine("TEST keyboard history after the focused desktop column disappears");
        if(!Testing||!IsolatedOle.Safe()||SceneHost.Shell==IntPtr.Zero||Directory.Exists(Home)||
            !Home.StartsWith(Path.GetTempPath(),StringComparison.OrdinalIgnoreCase)||Dirs[0]!=Path.Combine(Home,"Desktop"))
            throw new InvalidOperationException("private history directory required");
        var item=SamplePath("history.txt");
        var renamed=SamplePath("changed.txt");
        Directory.CreateDirectory(Dirs[0]);
        bool created=false;
        try{
            using(File.Open(item,FileMode.CreateNew,FileAccess.Write,FileShare.None)){created=true;}
            EndFileHistory();
            historyScene=true;
            NativeLayer.Recheck=Order;
            using(var app=new SceneHost.OrdinaryWindow(new Pixel(area.Left+area.Width/2,area.Top+area.Height/2))){
                Data=new Layout{Managed=true,DesktopSize=0};
                var box=new Box{Name="撤销",X=area.Right-PX(270),Y=area.Top+PX(20),W=PX(250),H=PX(190)};
                box.Items.Add(item);Data.Boxes.Add(box);
                Refresh();FrameDropCheck.Pump();
                var frame=SourceFrame;
                frame.PrepareDropKeys(item);
                using(var drag=new TestDrag(frame,item)){
                    Dragging.AcceptDesktop(area.Left+PX(8)+Frame.CellWidth*2,area.Top+PX(6)+Frame.CellHeight);
                    drag.Finish(Effects.Move)();
                }
                var column=windows.Single(f=>f.Placed);
                CheckDrop(box.Items.Count==0&&column.OwnsFileKey(item),"dropping the only file creates one focused floating column");
                CheckDrop(column.RouteFileKey(Key.Z,true)&&!column.IsVisible&&frame.OwnsFileKey(item),
                    "Ctrl+Z closes the floating column and restores both selection and focus to its original frame");
                frame.CheckNameKeys(item);
                CheckDrop(frame.RouteFileKey(Key.Y,true),"Ctrl+Y runs without another mouse click");
                var restored=windows.Single(f=>f.Placed);
                CheckDrop(restored!=column&&restored.OwnsFileKey(item),"redo selects the item on the newly created column");
                restored.CheckNameKeys(item);
                switchDuringRefresh=app.Handle;
                CheckDrop(restored.RouteFileKey(Key.Z,true)&&!restored.IsVisible&&SceneHost.ActiveLocal(app.Handle)&&
                    !frame.RouteFileKey(Key.Y,true)&&box.Items.Single()==item,"undo never steals focus back from another application");
                EndDropCheck();EndFileHistory();

                // Two distinct narrow columns whose anchors fit into a single
                // wide column on separate rows after Ctrl+wheel.
                Data=new Layout{Managed=true,DesktopSize=0};
                var other=SamplePath("other.txt");
                Data.Loose.AddRange(new[]{other,item});
                int x=area.Left+PX(8)+Frame.CellWidth*2,y=area.Top+PX(6);
                Data.Spots.Add(new DesktopSpot{File=other,X=x-1,Y=y+1});
                Data.Spots.Add(new DesktopSpot{File=item,X=x+1,Y=y+Frame.CellHeight*2+1});
                Refresh();FrameDropCheck.Pump();
                column=windows.Single(f=>f.Placed&&f.ShowsFile(item));
                column.PrepareDropKeys(item);
                CheckDrop(column.RouteFileKey(Key.None,true,240)&&!column.IsVisible&&Data.DesktopSize==2,
                    "Ctrl+wheel merges columns and closes the original focused HWND");
                restored=windows.Single(f=>f.Placed);
                CheckDrop(restored.OwnsFileKey(item),"focus follows the same file to the surviving column");
                restored.CheckNameKeys(item);
                CheckDrop(restored.RouteFileKey(Key.Z,true)&&Data.DesktopSize==0&&
                    windows.Single(f=>f.Placed&&f.ShowsFile(item)).OwnsFileKey(item),
                    "undo of zoom restores the selected file to a newly created column");
                CheckDrop(restored.RouteFileKey(Key.None,true,240)&&restored.OwnsFileKey(item)&&Data.DesktopSize==2,
                    "wheel over a sibling column preserves the active desktop selection");
                CheckDrop(SceneHost.ActivateLocal(app.Handle)&&restored.RouteFileKey(Key.None,true,-240)&&
                    SceneHost.ActiveLocal(app.Handle)&&Data.DesktopSize==0,"background Ctrl+wheel does not acquire keyboard focus");
                EndDropCheck();EndFileHistory();

                // The same physical file also belongs to an ordinary frame.
                // Reload returns later than AfterFile, as it does outside tests.
                Data=new Layout{Managed=true};
                var mapped=new Box{Name="映射",Kind="map",Source=Dirs[0],W=PX(260),H=PX(200)};
                Data.Boxes.AddRange(new[]{box,mapped});
                Refresh();FrameDropCheck.Pump();
                var view=TargetFrame;
                view.PrepareDropKeys(item);
                view.CommitHistoryName(Path.GetFileName(renamed));
                CheckDrop(view.OwnsFileKey(renamed)&&File.Exists(renamed)&&SourceFrame.ShowsFile(renamed),
                    "inline rename updates both the mapping and the ordinary frame");
                CheckDrop(view.RouteFileKey(Key.Z,true)&&view.OwnsFileKey(item)&&File.Exists(item)&&SourceFrame.ShowsFile(item),
                    "Ctrl+Z preserves mapping focus during delayed reload despite duplicate ordinary icon");
                CheckDrop(view.RouteFileKey(Key.Y,true)&&view.OwnsFileKey(renamed)&&File.Exists(renamed),
                    "Ctrl+Y can immediately repeat the mapped rename");
            }
        }finally{
            NativeLayer.Recheck=null;historyScene=false;switchDuringRefresh=IntPtr.Zero;
            EndDropCheck();EndFileHistory();
            if(created){if(File.Exists(item))File.Delete(item);if(File.Exists(renamed))File.Delete(renamed);}
            Directory.Delete(Dirs[0]);Directory.Delete(Home);
        }
        Console.WriteLine("COMPLETE isolated history and desktop reflow");
    }
    static void FileKeyScene(Area area){
        Console.WriteLine("TEST routed icon clicks and keyboard selection on both surfaces");
        Data=new Layout{Managed=true,ClearPanel=true,Borderless=true};
        Data.Loose.AddRange(new[]{SamplePath("one.txt"),SamplePath("two.txt")});
        var box=new Box{Name="文件按键",X=area.Right-PX(354),Y=area.Top+PX(58),W=PX(330),H=PX(278),Locked=true};
        box.Items.AddRange(new[]{SamplePath("three.txt"),SamplePath("four.txt")});
        Data.Boxes.Add(box);Refresh();ShowScene(area);
        var before=Encode(Data);
        using(var app=new SceneHost.OrdinaryWindow(new Pixel(area.Left+area.Width/2,area.Top+area.Height/2))){
            NativeLayer.Recheck=Order;
            try{
                LeftIcons.TestFileKeys(app.Handle,Key.Down);
                windows.Single(f=>f.Model==box).TestFileKeys(app.Handle,Key.Right);
            }finally{NativeLayer.Recheck=null;}
        }
        CheckDrop(Testing&&before.SequenceEqual(Encode(Data))&&!HasUndo,"routed selection leaves both lists and undo history unchanged");
        EndDropCheck();
        Console.WriteLine("COMPLETE isolated file keyboard focus and selection");
    }
    static void SearchScene(Area area){
        Console.WriteLine("TEST WPF frame search with an overlapping ordinary window");
        Data=new Layout{Managed=false,SearchButton=true,ClearPanel=true,Borderless=true};
        var box=new Box{Name="独立搜索",X=area.Left+PX(130),Y=area.Top+PX(58),W=PX(340),H=PX(278)};
        box.Items.AddRange(new[]{SamplePath("整理记录.txt"),SamplePath("画册.txt")});
        Data.Boxes.Add(box);Refresh();ShowScene(area);
        var frame=windows.Single();
        var before=Encode(Data);
        var cover=ScreenPixel(frame,new Point(frame.Width*.28,frame.Height*.69));
        using(var app=new SceneHost.OrdinaryWindow(cover)){
            CheckDrop(SceneHost.ActivateLocal(app.Handle)&&WaitHit(()=>SceneHost.Above(app.Handle,frame.Hwnd)&&
                IsolatedOle.WindowFromPoint(cover)==app.Handle),"ordinary window overlaps the body and remains active");
            NativeLayer.Recheck=Order;
            try{
                frame.TestSearch(app.Handle,cover);
                var header=ScreenPixel(frame,new Point(frame.Width*.4,16));
                NativeFileMenu.TestDismissal(frame.Hwnd,app.Handle,cover,header,area);
            }
            finally{NativeLayer.Recheck=null;}
        }
        CheckDrop(Testing&&before.SequenceEqual(Encode(Data))&&!HasUndo,"search preserves the layout without adding undo history");
        EndDropCheck();
        Console.WriteLine("COMPLETE isolated keyboard focus, Chinese composition and Esc");
    }
    static void DesktopLeg(string label,Area area,string item,Area cell,bool intoFrame){
        Console.WriteLine("TEST "+label);
        var source=Data.Spots.Count==0?LeftIcons:windows.Single(w=>w.Placed);
        var frame=windows.Single(w=>w.Model!=null);
        var start=ScreenPixel(source,source.DropItem(item,false));
        var clear=ScreenPixel(frame,frame.DropBlank);
        // Offset both coordinates from the cell center to exercise grid snapping.
        var end=intoFrame?clear:new Pixel(cell.Left+cell.Width/2+9,cell.Top+cell.Height/2-7);
        var host=SceneHost.Shell;
        if(source.Placed){
            SceneHost.RaiseIcon(source.Hwnd);
            CheckDrop(SceneHost.Above(source.Hwnd,frame.Hwnd),"isolated icon deliberately misplaced above the frame");
            NativeLayer.LowerIcons(new[]{source.Hwnd});
            CheckDrop(SceneHost.Above(frame.Hwnd,source.Hwnd)&&SceneHost.Above(source.Hwnd,host),
                "LowerIcons puts the real icon HWND below the frame and above the synthetic shell");
            if(!intoFrame){
                CheckOrdinaryWindow(source,frame,start);
                CheckDesktopRecovery(source,frame,start);
            }
        }
        CheckDrop(WaitHit(()=>IsolatedOle.WindowFromPoint(start)==source.Hwnd&&NativeLayer.BareDesktop(end.X,end.Y)),
            "starting icon is targetable and destination passes through at rest");
        int entered=0,landed=0,targetDrops=0,sourceLeaves=0;
        Pixel point=new Pixel();
        DragEventHandler leave=delegate{sourceLeaves++;},drop=delegate{targetDrops++;};
        source.AddHandler(DragDrop.DragLeaveEvent,leave,true);frame.AddHandler(DragDrop.DropEvent,drop,true);
        var before=Encode(Data);
        int steps=undo.Count;
        NativeLayer.Recheck=Order;
        try{
            if(intoFrame){
                source.PrepareDropKeys(item);
                frame.PrepareDropKeys(null);
            }
            using(var drag=new TestDrag(source,item)){
                var move=Dragging;
                int result;
                using(var surface=DesktopDrop.Open((data,effect)=>{entered++;return move.DesktopMatch(data,effect);},
                    (x,y)=>{landed++;point=new Pixel(x,y);move.AcceptDesktop(x,y);})){
                    CheckDrop(surface!=null&&NativeLayer.DropActive,"product registers native OLE surfaces on the private desktop");
                    var h=surface.SurfaceAt(end);
                    CheckDrop(SceneHost.Above(source.Hwnd,h)&&SceneHost.Above(frame.Hwnd,h)&&SceneHost.Above(h,host),
                        "real z-order is frame and icon above OLE receiver above mock shell");
                    CheckDrop(WaitHit(()=>IsolatedOle.WindowFromPoint(start)==source.Hwnd&&
                        IsolatedOle.WindowFromPoint(end)==(intoFrame?frame.Hwnd:h)),
                        "USER32 routes blank desktop and clear frame to their respective HWNDs");
                    var sender=new OleSource(source.Hwnd,()=>sourceLeaves>0&&(entered>0||intoFrame&&frame.HasFeedback),false,end);
                    CheckDrop(sender.Queue(start.X,start.Y),"prime isolated source message");
                    int hr=IsolatedOle.DoDragDrop((ComData)drag.DataObject,sender,(int)DropModes,out result);
                    Console.WriteLine("OLE hr={0:X8} effect={1} sourceLeave={2} desktopCalls={3} nativeDrop={4} frameDrop={5}",
                        hr,result,sourceLeaves,entered,landed,targetDrops);
                    CheckDrop(hr==0x40100&&result==(int)Effects.Move&&sourceLeaves==1&&
                        (intoFrame?landed==0&&targetDrops==1:landed==1&&point==end&&targetDrops==0),
                        "OLE delivers once to the intended receiver with exact physical coordinates");
                }
                var command=drag.Finish((Effects)result);
                CheckDrop(command!=null&&!NativeLayer.DropActive&&before.SequenceEqual(Encode(Data))&&
                    WaitHit(()=>NativeLayer.BareDesktop(end.X,end.Y)),
                    "native receiver disappears before commit and idle input passes through again");
                command();command();
                CheckDrop(undo.Count==steps+1&&All().Count(s=>s==item)==1,"one reference and one new snapshot");
                if(intoFrame){
                    CheckDrop(!windows.Contains(source),"the last floating source column closes on drop");
                    frame.CheckDropKeys(item);
                }else{
                    var spot=Data.Spots.Single();
                    CheckDrop(spot.File==item&&spot.X==cell.Left+cell.Width/2&&spot.Y==cell.Top+cell.Height/2,
                        "actual OLE destination snaps to the expected available grid cell");
                }
            }
        }finally{
            if(intoFrame){source.EndDropKeys();frame.EndDropKeys();}
            NativeLayer.Recheck=null;
            source.RemoveHandler(DragDrop.DragLeaveEvent,leave);frame.RemoveHandler(DragDrop.DropEvent,drop);
        }
        ShowScene(area);
    }
}

internal sealed partial class Frame {
    internal void CheckLockedStart(){
        if(!IsolatedOle.Own(Hwnd)||!Locked)throw new InvalidOperationException();
        var e=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){
            RoutedEvent=MouseLeftButtonDownEvent};
        grip.RaiseEvent(e);
        IsolatedOle.Check(!tracking&&!resizing&&!IsMouseCaptured&&!Desk.Busy&&!ForceCursor&&!Desk.HasUndo,
            "even a queued left press cannot start resizing a locked window");
    }
    bool fileEvent;
    bool IsolatedFileAllowed {
        get{return fileEvent&&Desk.Testing&&Desk.Actions==null&&IsolatedOle.Own(Hwnd)&&SceneHost.Shell!=IntPtr.Zero;}
    }
    internal void PrepareDropKeys(string item){
        fileEvent=true;
        if(!IsolatedFileAllowed)throw new InvalidOperationException("private drop fixture required");
        if(item==null)return; // Only the source starts with keyboard focus.
        Select(item,ModifierKeys.None);
        FocusFiles();FrameDropCheck.Pump();
        IsolatedOle.Check(FileKeyFocus()&&SceneHost.NativeFocus(Hwnd),"selected icon owns keyboard focus");
    }
    internal void EndDropKeys(){fileEvent=false;}
    internal bool OwnsFileKey(string item){
        FrameDropCheck.Pump();
        return IsolatedFileAllowed&&FileKeyFocus()&&SceneHost.NativeFocus(Hwnd)&&
            Selection().SequenceEqual(new[]{item})&&CommandCursor==item;
    }
    internal void CommitHistoryName(string name){
        IsolatedOle.Check(RouteFileKey(Key.F2)&&EditingName&&renameField.IsKeyboardFocused,"F2 starts a mapped rename");
        renameField.Text=name;
        var enter=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(renameField),Environment.TickCount,Key.Enter){
            RoutedEvent=Keyboard.PreviewKeyDownEvent};
        renameField.RaiseEvent(enter);FrameDropCheck.Pump();
        IsolatedOle.Check(enter.Handled&&!EditingName,"Enter commits the mapped rename");
    }
    internal void CheckNameKeys(string item){
        IsolatedOle.Check(RouteFileKey(Key.F2)&&EditingName&&renameField.IsKeyboardFocused,
            "F2 edits the selected icon without another click");
        var escape=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(renameField),Environment.TickCount,Key.Escape){
            RoutedEvent=Keyboard.PreviewKeyDownEvent};
        renameField.RaiseEvent(escape);FrameDropCheck.Pump();
        IsolatedOle.Check(escape.Handled&&!EditingName&&OwnsFileKey(item)&&File.Exists(item),
            "Escape leaves the item selected and unchanged");
    }
    internal void CheckDropKeys(string item){
        IsolatedOle.Check(OwnsFileKey(item),"selection and keyboard focus follow the drop");
        if(Directory.Exists(Desk.Home)||!Desk.Home.StartsWith(Path.GetTempPath(),StringComparison.OrdinalIgnoreCase)||
            Desk.Dirs[0]!=Path.Combine(Desk.Home,"Desktop")||Path.GetDirectoryName(item)!=Desk.Dirs[0])
            throw new InvalidOperationException("temporary drop fixture expected");
        Directory.CreateDirectory(Desk.Dirs[0]);
        bool created=false;
        try{
            using(File.Open(item,FileMode.CreateNew,FileAccess.Write,FileShare.None)){created=true;}
            CheckNameKeys(item);
            IsolatedOle.Check(SceneHost.ActivateLocal(SceneHost.Shell),"return focus to the private shell");
            FrameDropCheck.Pump();
        }finally{
            if(created)File.Delete(item);
            Directory.Delete(Desk.Dirs[0]);Directory.Delete(Desk.Home);
        }
    }
    // These APIs affect only this thread's input queue. Never simulate device
    // input, change the shared clipboard or issue commands against real paths.
    [DllImport("user32")] static extern bool GetKeyboardState([Out] byte[] keys);
    [DllImport("user32")] static extern bool SetKeyboardState(byte[] keys);
    internal bool RouteFileKey(Key key,bool ctrl=false,int wheel=0){
        if(!IsolatedFileAllowed)throw new InvalidOperationException("private file fixture required");
        RoutedEventArgs e=wheel==0?(RoutedEventArgs)new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(root),Environment.TickCount,key){
            RoutedEvent=Keyboard.PreviewKeyDownEvent}:
            new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,wheel){RoutedEvent=Mouse.PreviewMouseWheelEvent};
        var original=new byte[256];
        if(!GetKeyboardState(original))throw new Win32Exception();
        var state=new byte[256];
        if(ctrl)state[0x11]=state[0xa2]=0x80;
        if(!SetKeyboardState(state))throw new Win32Exception();
        try{
            if(Keyboard.Modifiers!=(ctrl?ModifierKeys.Control:ModifierKeys.None))throw new InvalidOperationException("unexpected modifiers");
            root.RaiseEvent(e);
        }finally{if(!SetKeyboardState(original))throw new Win32Exception();}
        FrameDropCheck.Pump();
        return e.Handled;
    }
    internal void TestFileKeys(IntPtr app,Key direction){
        var items=CommandOrder();
        if(!Desk.Testing||!IsolatedOle.Own(Hwnd)||!IsolatedOle.Own(app)||SceneHost.Shell==IntPtr.Zero||
           items.Length!=2||items.Any(p=>Path.GetDirectoryName(p)!=Desk.Dirs[0]))
            throw new InvalidOperationException("file fixture expected");
        string scope=Loose?"desktop":"locked frame";
        var tile=tiles.Children.OfType<Border>().Single(t=>Desk.Eq((string)t.Tag,items[0]));
        IsolatedOle.Check(SceneHost.ActivateLocal(app)&&!IsActive&&SceneHost.NoActivate(Hwnd),scope+" starts inactive");
        try{
            fileEvent=true;
            var down=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=MouseLeftButtonDownEvent};
            var up=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=MouseLeftButtonUpEvent};
            tile.RaiseEvent(down);tile.RaiseEvent(up);
            FrameDropCheck.Pump();
            IsolatedOle.Check(down.Handled&&up.Handled&&Selection().Single()==items[0]&&SceneHost.Above(app,Hwnd)&&
                SceneHost.NativeFocus(Hwnd)&&FileKeyFocus(),scope+" icon focuses its native window and WPF root without lifting it");
            // Exercise the real F2 route with a private, inert file. The
            // keyboard queue belongs only to this non-input desktop.
            if(Directory.Exists(Desk.Home)||!Desk.Home.StartsWith(Path.GetTempPath(),StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("temporary fixture expected");
            Directory.CreateDirectory(Desk.Dirs[0]);
            try {
                using(File.Open(items[0],FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
                IsolatedOle.Check(RouteFileKey(Key.F2)&&EditingName&&SceneHost.NativeFocus(Hwnd)&&
                    renameField.IsKeyboardFocused&&SceneHost.Above(app,Hwnd)&&!FileKeyFocus()&&!Desk.Hidden,scope+" private F2 focuses field and stays behind app");
                var input=renameField;
                var comp=new TextComposition(InputManager.Current,input,"改名");
                var text=new TextCompositionEventArgs(Keyboard.PrimaryDevice,comp){RoutedEvent=TextCompositionManager.TextInputEvent};
                input.RaiseEvent(text);FrameDropCheck.Pump();
                IsolatedOle.Check(input.Text.StartsWith("改名")&&File.Exists(items[0]),scope+" private F2 composition changes only pending caption");
                var escape=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(input),Environment.TickCount,Key.Escape){
                    RoutedEvent=Keyboard.PreviewKeyDownEvent};
                input.RaiseEvent(escape);FrameDropCheck.Pump();
                IsolatedOle.Check(!EditingName&&escape.Handled&&FileKeyFocus()&&!Desk.Hidden&&SceneHost.Above(app,Hwnd)&&File.Exists(items[0]),scope+" Esc returns focus to icon view");
            }finally{
                if(File.Exists(items[0]))File.Delete(items[0]);
                Directory.Delete(Desk.Dirs[0]);
                Directory.Delete(Desk.Home);
            }
            IsolatedOle.Check(RouteFileKey(direction)&&Selection().Single()==items[1],scope+" arrow selects the next icon");
            IsolatedOle.Check(RouteFileKey(Key.A,true)&&Selection().SequenceEqual(items),scope+" Ctrl+A selects both icons");
            IsolatedOle.Check(RouteFileKey(Key.Escape)&&Selection().Length==0,scope+" Esc clears selected files");
            CheckFileBand(app,tile,items[0],scope);
            IsolatedOle.Check(SceneHost.ActivateLocal(app)&&!RouteFileKey(Key.A,true)&&Selection().Length==0,
                scope+" ignores Ctrl+A after focus returns to the application");
        }finally{fileEvent=false;if(tile.IsMouseCaptured)tile.ReleaseMouseCapture();}
    }
    void CheckFileBand(IntPtr app,Border tile,string path,string scope){
        if(!IsolatedFileAllowed||!IsolatedOle.Safe()||!IsolatedOle.Own(app))
            throw new InvalidOperationException("private band fixture required");
        var center=tile.PointToScreen(new Point(tile.ActualWidth*.5,Desk.Dip(20)));
        var at=new Pixel((int)center.X,(int)center.Y);
        var bounds=new Area(at.X-32,at.Y-12,65,52);
        try{
            IsolatedOle.Check(Desk.UpdateFileBand(this,bounds,ModifierKeys.None,false),scope+" starts a private band");
            FrameDropCheck.Pump();
            var band=Desk.FileBandHandle;
            IsolatedOle.Check(Desk.FileBandActive&&IsolatedOle.Own(band)&&IsolatedOle.IsWindowVisible(band)&&
                SceneHost.Above(app,band)&&SceneHost.NoActivate(band),
                scope+" visible selection rectangle stays below other applications");
            IsolatedOle.Check(IsolatedOle.WindowFromPoint(at)==Hwnd&&Selection().Single()==path&&!RouteFileKey(Key.A,true),
                scope+" click-through selection ignores Ctrl+A while held");
            IsolatedOle.Check(Desk.UpdateFileBand(this,bounds,ModifierKeys.None,true)&&!Desk.FileBandActive&&
                Desk.FileBandHandle==IntPtr.Zero&&!IsolatedOle.IsWindowVisible(band)&&Selection().Single()==path&&FileKeyFocus(),
                scope+" release removes the real temporary HWND and restores file focus");
            IsolatedOle.Check(RouteFileKey(Key.Escape)&&Selection().Length==0,scope+" Esc clears after a real band");
            IsolatedOle.Check(Desk.UpdateFileBand(this,bounds,ModifierKeys.None,false),scope+" restarts a drag");
            FrameDropCheck.Pump();band=Desk.FileBandHandle;
            IsolatedOle.Check(IsolatedOle.Own(band)&&IsolatedOle.IsWindowVisible(band),scope+" second drag draws another band");
            IsolatedOle.Check(SceneHost.ActivateLocal(app),scope+" activates the ordinary application before cancel");
            Desk.CancelFileBand();FrameDropCheck.Pump();
            IsolatedOle.Check(!Desk.FileBandActive&&Desk.FileBandHandle==IntPtr.Zero&&!IsolatedOle.IsWindowVisible(band)&&
                SceneHost.ActiveLocal(app)&&Selection().Length==0,scope+" cancellation removes the rectangle without stealing focus");
        }finally{Desk.CancelFileBand();}
    }
    bool searchEvent;
    bool IsolatedQueryAllowed {
        get{
            if(!searchEvent||!Desk.Testing||!SceneHost.NoActivate(Hwnd)||SceneHost.Shell==IntPtr.Zero)return false;
            RestoreFixturePosition();
            return true;
        }
    }
    void RestoreFixturePosition(){
        // Build deliberately sends all test windows offscreen. Put this one
        // back in its fixture before activation and after any filtered render.
        if(!IsolatedOle.Own(Hwnd))throw new InvalidOperationException("private test HWND required");
        Left=Desk.Dip(Model.X);Top=Desk.Dip(Model.Y);
    }
    void LocalSearchEvent(Action send){
        // Testing stays on. Only the isolated copy's FocusFrameQuery guard can
        // opt into keyboard activation for this fixture and this event.
        if(!IsolatedOle.Own(Hwnd)||SceneHost.Shell==IntPtr.Zero||Desk.Actions!=null||!Desk.Testing||
           Desk.Data.Managed||!Model.Regular||Model.Items.Any(p=>Path.GetDirectoryName(p)!=Desk.Dirs[0]))
            throw new InvalidOperationException("isolated search fixture required");
        try{searchEvent=true;send();}
        finally{searchEvent=false;RestoreFixturePosition();}
    }
    internal void TestSearch(IntPtr app,Pixel cover){
        Func<bool> covered=()=>SceneHost.Above(app,Hwnd)&&IsolatedOle.WindowFromPoint(cover)==app&&SceneHost.NoActivate(Hwnd);
        var p=search.TranslatePoint(new Point(search.ActualWidth/2,search.ActualHeight/2),this);
        var device=PointToScreen(p);
        IsolatedOle.Check(covered()&&search.IsVisible&&SceneHost.ActiveLocal(app)&&!IsActive&&
            IsolatedOle.WindowFromPoint(new Pixel((int)device.X,(int)device.Y))==Hwnd,
            "magnifier is exposed in a real WS_EX_NOACTIVATE window");
        int activated=0,deactivated=0;
        Activated+=delegate{activated++;};
        Deactivated+=delegate{deactivated++;};
        LocalSearchEvent(()=>search.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,search)));
        bool immediate=SceneHost.ActiveLocal(Hwnd);
        IsolatedOle.Check(covered(),"a search click does not raise the frame during activation");
        FrameDropCheck.Pump();
        var input=frameQuery;
        bool focused=input!=null&&input.IsKeyboardFocused&&Keyboard.FocusedElement==input;
        Console.WriteLine("SEARCH active={0} localActive={1} focused={2} protected={3} immediate={4} activated={5}/{6} nativeFocus={7}",
            IsActive,SceneHost.ActiveLocal(Hwnd),focused,covered(),immediate,activated,deactivated,SceneHost.NativeFocus(Hwnd));
        if(!IsActive||!SceneHost.ActiveLocal(Hwnd)||!SceneHost.NativeFocus(Hwnd)){
            // Failure diagnostics only. A late activation does not count as a pass.
            for(int i=0;i<12;i++){Thread.Sleep(20);FrameDropCheck.Pump();}
            Console.WriteLine("DELAY frameActive={0} otherActive={1} nativeFocus={2} otherFocus={3} activated={4}/{5}",
                SceneHost.ActiveLocal(Hwnd),SceneHost.ActiveLocal(app),SceneHost.NativeFocus(Hwnd),SceneHost.NativeFocus(app),activated,deactivated);
            throw new InvalidOperationException("frame did not receive native focus on search activation");
        }
        IsolatedOle.Check(focused&&covered()&&InputMethod.GetIsInputMethodEnabled(input),
            "activation focuses the native frame and search input while retaining z-order");
        var text=new TextComposition(InputManager.Current,input,"整理");
        var composition=new TextCompositionEventArgs(Keyboard.PrimaryDevice,text){RoutedEvent=TextCompositionManager.TextInputEvent};
        LocalSearchEvent(()=>input.RaiseEvent(composition));
        FrameDropCheck.Pump();
        IsolatedOle.Check(covered()&&SceneHost.ActiveLocal(Hwnd)&&SceneHost.NativeFocus(Hwnd)&&
            Keyboard.FocusedElement==input&&input.Text=="整理"&&visible.Count==1&&
            visible[0]==Model.Items[0],"routed Chinese composition filters the current frame without changing focus or z-order");
        var escape=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(input),Environment.TickCount,Key.Escape){
            RoutedEvent=Keyboard.PreviewKeyDownEvent};
        LocalSearchEvent(()=>input.RaiseEvent(escape));
        FrameDropCheck.Pump();
        IsolatedOle.Check(escape.Handled&&!FrameSearching&&title.IsVisible&&visible.Count==2&&
            Keyboard.FocusedElement!=input&&covered(),"Esc restores the original view and releases the search input");
    }
}

// Track a real Win32 popup on the worker's private desktop. No Shell command,
// register-for-input call, device input or pointer movement is involved.
internal static partial class NativeFileMenu {
    delegate void MenuTick(IntPtr h,uint msg,UIntPtr id,uint time);
    [DllImport("user32",EntryPoint="SetTimer")] static extern UIntPtr FixtureTimer(IntPtr h,UIntPtr id,uint ms,MenuTick tick);
    [DllImport("user32",EntryPoint="KillTimer")] static extern bool StopFixtureTimer(IntPtr h,UIntPtr id);
    [StructLayout(LayoutKind.Sequential)] struct MenuRect { public int L,T,R,B; }
    [DllImport("user32",EntryPoint="GetMenuItemRect")] static extern bool ItemBounds(IntPtr owner,IntPtr menu,uint item,out MenuRect rect);
    static bool MenuPoint(IntPtr menu,out Pixel point){
        MenuRect r;
        point=Pixel.Empty;
        if(!ItemBounds(IntPtr.Zero,menu,0,out r)||r.L>=r.R||r.T>=r.B)return false;
        point=new Pixel((r.L+r.R)/2,(r.T+r.B)/2);
        return IsolatedOle.Own(IsolatedOle.WindowFromPoint(point));
    }
    static void MenuKey(IntPtr h,int key,bool mnemonic=false){
        if(!IsolatedOle.Own(h)||!IsolatedOle.PostMessageW(h,mnemonic?0x102:0x100,(IntPtr)key,(IntPtr)1))
            throw new InvalidOperationException("isolated menu input");
    }
    internal static void TestDismissal(IntPtr owner,IntPtr other,Pixel cover,Pixel frame,Area work){
        if(!Desk.Testing||!IsolatedOle.Safe()||!IsolatedOle.Own(owner)||!IsolatedOle.Own(other)||
            SceneHost.Shell==IntPtr.Zero||Desk.Actions!=null)throw new InvalidOperationException("private menu fixture");
        var source=HwndSource.FromHwnd(owner);
        var blank=new Pixel(work.Left+15,work.Bottom-15);
        foreach(var path in new[]{"app","frame","escape","command","blank","desktop","shell"}){
            using(var session=new Session()){
                IntPtr sub=IntPtr.Zero;
                if(path=="shell"){
                    // The executable belongs to this ephemeral test process.
                    // Bind the actual Shell menu, then cancel it without invoking any verb.
                    var fixture=Assembly.GetExecutingAssembly().Location;
                    IsolatedOle.Check(session.Build(owner,new[]{fixture},true,false),"Shell creates a native file popup on the isolated desktop");
                }else{
                    session.Menu=CreatePopupMenu();
                    sub=CreatePopupMenu();
                    if(session.Menu==IntPtr.Zero||sub==IntPtr.Zero||
                    !AppendMenu(sub,0,(UIntPtr)101,"Second level")||
                    !AppendMenu(session.Menu,0x10,new UIntPtr((ulong)sub.ToInt64()),"&Submenu")||
                    !AppendMenu(session.Menu,0,(UIntPtr)102,"&Local test only"))
                        throw new Win32Exception();
                }
                int tick=0,step=0;
                bool kept=false,subKept=false,attempted=false;
                IntPtr temporary=IntPtr.Zero,popup=IntPtr.Zero;
                Exception error=null;
                MenuTick pulse=delegate{
                    try{
                        if(++tick>70)throw new TimeoutException("popup "+path+" step="+step);
                        if(!session.Presented||!session.Tracking)return;
                        IntPtr current=session.PopupOwner;
                        if(current==IntPtr.Zero)current=owner;
                        if(!IsolatedOle.Own(current))throw new InvalidOperationException("unexpected popup owner");
                        temporary=current;
                        Pixel p;
                        if(step==0){
                            if(!MenuPoint(session.Menu,out p))return;
                            if(!session.OverMenu(p.X,p.Y))throw new InvalidOperationException("native menu not recognized");
                            popup=IsolatedOle.WindowFromPoint(p);
                            session.PressAt(p.X,p.Y);
                            step=1;return;
                        }
                        if(step==1){
                            kept=true;
                            if(path=="escape"||path=="command"){
                                attempted=true;
                                if(path=="command")MenuKey(popup,'l',true);
                                else MenuKey(popup,0x1b);
                                step=4;return;
                            }
                            if(path=="desktop"){
                                MenuKey(popup,'s',true);
                                step=2;return;
                            }
                            step=3;
                        }
                        if(step==2){
                            if(!MenuPoint(sub,out p))return;
                            if(IsolatedOle.WindowFromPoint(p)==popup||!session.OverMenu(p.X,p.Y))
                                throw new InvalidOperationException("real submenu is outside");
                            session.PressAt(p.X,p.Y);step=3;return;
                        }
                        if(step==3){
                            subKept=path=="desktop";
                            bool onDesktop=path=="desktop"||path=="blank"||path=="shell";
                            var target=onDesktop?blank:path=="app"?cover:frame;
                            var hit=IsolatedOle.WindowFromPoint(target);
                            var expected=onDesktop?SceneHost.View:path=="app"?other:owner;
                            if(hit!=expected||session.OverMenu(target.X,target.Y))
                                throw new InvalidOperationException("wrong outside target "+path+" "+hit+" / "+expected);
                            attempted=true;step=4;
                            if(path=="blank"||path=="shell"){
                                // Exercise the same scheduling as DesktopActions' queued Raw Input press.
                                source.Dispatcher.BeginInvoke(DispatcherPriority.Input,
                                    new Action(()=>session.PressAt(target.X,target.Y)));
                            }else session.PressAt(target.X,target.Y);
                        }
                    }catch(Exception e){error=e;EndMenu();}
                };
                UIntPtr timer=FixtureTimer(IntPtr.Zero,UIntPtr.Zero,27,pulse);
                if(timer==UIntPtr.Zero)throw new Win32Exception();
                uint command;
                try{command=session.Track(source,new Point{X=work.Left+work.Width/2,Y=work.Top+work.Height/3});}
                finally{StopFixtureTimer(IntPtr.Zero,timer);GC.KeepAlive(pulse);}
                if(error!=null)throw error;
                IsolatedOle.Check(kept&&attempted&&session.Presented&&!session.Tracking&&
                    command==(path=="command"?102u:0u),"Tracked Win32 popup handles "+path+" and exits exactly once");
                if(path=="desktop")IsolatedOle.Check(subKept,"a native submenu remains open until a desktop press");
                IsolatedOle.Check(SceneHost.Above(other,owner)&&SceneHost.NoActivate(owner)&&SceneHost.NotTopmost(owner)&&
                    temporary!=owner&&!IsolatedOle.Own(temporary)&&session.PopupOwner==IntPtr.Zero,
                    "no lifted icon or leaked menu host after "+path);
            }
        }
        Console.WriteLine("COMPLETE isolated native popups, submenu, outside dismissal and keyboard");
    }
}
