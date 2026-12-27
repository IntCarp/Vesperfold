using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Forms=System.Windows.Forms;
using ComData=System.Runtime.InteropServices.ComTypes.IDataObject;
using Rectangle=System.Drawing.Rectangle;
using Effects=System.Windows.DragDropEffects;

// The test entry point never calls the application's Main, Open, DoDragDrop
// or Show. Only our own hidden HWNDs and in-memory IDropTargets are exercised.
internal static class DesktopDropCheck
{
    static int count;
    const Effects All=Effects.Copy|Effects.Link|Effects.Move;
    const int X=-30000,Y=-30000;
    static readonly Rectangle Area=new Rectangle(X,Y,160,96);

    internal static void Check(bool ok,string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        Console.WriteLine("PASS "+label);
        count++;
    }

    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern int GetWindowLongW(IntPtr h,int index);
    internal static bool Hidden(IntPtr h)
    {
        int ex=GetWindowLongW(h,-20);
        return h!=IntPtr.Zero && IsWindow(h) && !IsWindowVisible(h) && GetForegroundWindow()!=h &&
               (GetWindowLongW(h,-16)&0x10000000)==0 && (ex&0x08000080)==0x08000080 && (ex&8)==0;
    }
    internal static void Closed(IntPtr h) { Check(!IsWindow(h),"test HWND released"); }

    // Use the actual IDropTarget ABI on x64 with a packed, signed POINTL.
    // There is no pointer movement, system drag loop or synthetic input.
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int Transfer(IntPtr self,IntPtr data,int keys,long point,ref int effect);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int Over(IntPtr self,int keys,long point,ref int effect);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int Leave(IntPtr self);

    sealed class Receiver : IDisposable
    {
        IntPtr target;
        public Receiver(object instance)
        {
            Guid iid=typeof(IVesperfoldDropTarget).GUID;
            IntPtr unknown=Marshal.GetIUnknownForObject(instance);
            try { Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown,ref iid,out target)); }
            finally { Marshal.Release(unknown); }
        }
        Delegate Method(int slot,Type signature)
        {
            IntPtr table=Marshal.ReadIntPtr(target);
            return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table,slot*IntPtr.Size),signature);
        }
        static long Point(int x,int y) { return ((long)y<<32)|(uint)x; }
        public Effects Send(object payload,bool release,int dx=8,int dy=8)
        {
            var fn=(Transfer)Method(release?6:3,typeof(Transfer));
            int effect=(int)All;
            IntPtr data=Marshal.GetComInterfaceForObject(payload,typeof(ComData));
            try
            {
                Marshal.ThrowExceptionForHR(fn(target,data,release?0:1,Point(X+dx,Y+dy),ref effect));
                return (Effects)effect;
            }
            finally { Marshal.Release(data); }
        }
        public Effects Hover(int dx,int dy)
        {
            int effect=(int)All;
            var fn=(Over)Method(4,typeof(Over));
            Marshal.ThrowExceptionForHR(fn(target,1,Point(X+dx,Y+dy),ref effect));
            return (Effects)effect;
        }
        public void Cancel() { Marshal.ThrowExceptionForHR(((Leave)Method(5,typeof(Leave)))(target)); }
        public void Dispose()
        {
            if (target!=IntPtr.Zero) Marshal.Release(target);
            target=IntPtr.Zero;
        }
    }

    static IconDrag NewDrag() { return new IconDrag(new[]{Desk.Computer},null); }

    static void TestNative()
    {
        var drag=NewDrag();
        var data=drag.Payload();
        var bad=NewDrag().Payload();
        Guid token;
        Check(data.GetFormats(false).Length==1 && !data.GetDataPresent(DataFormats.FileDrop,true) &&
              Guid.TryParseExact(data.GetData(IconDrag.Format,false) as string,"N",out token),
              "one private GUID token, no FileDrop");
        int calls=0,lastX=0,lastY=0;
        Action<int,int> landed=(x,y)=>{calls++;lastX=x;lastY=y;};
        var preview=DesktopDrop.Preview(Area,drag.DesktopMatch,landed);
        using (preview)
        {
            Check(preview.Probe(data,All,X,Y,false)==Effects.Move && calls==0,"hover only, negative monitor origin");
            Check(preview.Probe(bad,All,X,Y,true)==0 && calls==0,"unrelated drag token rejected");
            Check(preview.Probe(data,All,Area.Right,Y,true)==0 && calls==0,"right edge excluded");
            Check(preview.Probe(data,All,X,Area.Bottom,true)==0 && calls==0,"taskbar edge excluded");
            Check(preview.Probe(data,Effects.None,X,Y,true)==0 && calls==0,"no allowed effect");
            Check(preview.Probe(data,Effects.Link|Effects.Copy,X,Y,false)==Effects.Link,"export cannot indicate Move");
            Check(preview.Probe(data,Effects.Copy,X,Y,true)==Effects.Copy && calls==1,"single allowed effect respected");
            Check(preview.Probe(data,All,X,Y,true)==0 && calls==1,"duplicate drop rejected");
        }
        preview.Dispose();
        Check(preview.Probe(data,All,X,Y,true)==0 && calls==1,"repeat disposal and stale callback");
        calls=0;
        using (var test=DesktopDrop.Preview(Area,drag.DesktopMatch,landed))
        {
            test.WithHiddenReceiver(delegate(object surface)
            {
                using (var sink=new Receiver(surface))
                {
                    Check(sink.Send(data,false)==Effects.Move && calls==0,"native DragEnter accepts the private format");
                    sink.Cancel();
                    Check(sink.Send(data,true)==0 && calls==0,"DragLeave cancels the sequence");
                    Check(sink.Send(data,false)==Effects.Move && sink.Send(bad,true)==0 && calls==0,"revalidate token at Drop");
                    Check(sink.Send(data,false)==Effects.Move && sink.Hover(160,32)==0 && calls==0,"outside working area");
                    Check(sink.Hover(42,63)==Effects.Move && calls==0,"DragOver records no drop");
                    Check(sink.Send(data,true,37,69)==Effects.Move && calls==1 && lastX==X+37 && lastY==Y+69,
                          "only Drop records signed screen pixels");
                    Check(sink.Send(data,true)==0 && calls==1,"native callback is one-shot");
                }
            });
        }
    }

    static void TestWpf()
    {
        // Exercise the framework's actual OLE-to-WPF adapter against an
        // invisible per-pixel HwndSource, including a wrapped COM IDataObject.
        var options=new HwndSourceParameters("Vesperfold isolated check",72,64) {
            WindowStyle=unchecked((int)0x80000000),ExtendedWindowStyle=0x08000080,
            PositionX=X,PositionY=Y,UsesPerPixelOpacity=true };
        IntPtr h;
        using (var src=new HwndSource(options))
        {
            h=src.Handle;
            Check(Hidden(h),"hidden WPF input root, no activation");
            var pane=new Border{Background=Brushes.Transparent,AllowDrop=true};
            src.RootVisual=pane;
            pane.Measure(new Size(56,50));
            pane.Arrange(new Rect(0,0,56,50));
            pane.UpdateLayout();
            var type=typeof(DragDrop).Assembly.GetType("System.Windows.OleDropTarget",true);
            var adapter=Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public,
                null,new object[]{h},null);
            IconDrag drag=null;
            int enters=0,drops=0;
            DragEventHandler read=delegate(object sender,DragEventArgs e)
            {
                e.Effects=drag.DesktopMatch(e.Data,e.AllowedEffects);
                e.Handled=true;
                if (e.Effects!=Effects.Move || e.Data.GetDataPresent(DataFormats.FileDrop,true)) return;
                if (e.RoutedEvent==DragDrop.DragEnterEvent) enters++;
                if (e.RoutedEvent==DragDrop.DropEvent) drops++;
            };
            pane.DragEnter+=read;
            pane.Drop+=read;
            using (var sink=new Receiver(adapter))
            {
                for (int i=0;i<32;i++)
                {
                    drag=NewDrag();
                    var data=drag.Payload();
                    object payload=(i&1)==0 ? (object)data : new Forms.DataObject((object)data);
                    if (sink.Send(payload,false)!=Effects.Move || sink.Send(payload,true)!=Effects.Move)
                        throw new InvalidOperationException("WPF rejected private token "+i);
                }
            }
            Check(enters==32 && drops==32,"WPF AllowDrop accepted 16 direct and 16 wrapped private tokens");
            Check(Hidden(h),"WPF receiver remained invisible");
        }
        Closed(h);
    }

    [STAThread] public static int Main()
    {
        try
        {
            Desk.Testing=true;
            Desk.Data=new Layout{Managed=true};
            Desk.Data.Loose.Add(Desk.Computer);
            Check(IntPtr.Size==8 && Forms.Application.OleRequired()==System.Threading.ApartmentState.STA,"x64 OLE STA");
            TestNative();
            TestWpf();
            Check(!NativeLayer.DropActive && Desk.Testing,"no live desktop session opened");
            Console.WriteLine("COMPLETE "+count);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine("FAIL "+error); return 1; }
    }
}

internal sealed partial class DesktopDrop
{
    // Test-only access to registration. No ShowDrop call, even if setup fails.
    internal void WithHiddenReceiver(Action<object> check)
    {
        if (!Desk.Testing || Allowed || host!=IntPtr.Zero || disposed || surfaces.Count!=1)
            throw new InvalidOperationException("Preview required");
        var surface=surfaces[0];
        IntPtr h;
        try
        {
            DesktopDropCheck.Check(surface.Register(),"hidden target registered via ole32");
            h=surface.Handle;
            DesktopDropCheck.Check(DesktopDropCheck.Hidden(h),"native receiver is an invisible non-activating tool");
            check(surface);
            DesktopDropCheck.Check(DesktopDropCheck.Hidden(h),"native receiver remained invisible");
        }
        finally { surface.Close(); }
        DesktopDropCheck.Closed(h);
    }
}
