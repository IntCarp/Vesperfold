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
using Keys=System.Windows.DragDropKeyStates;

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
        public Effects Send(object payload,bool release,int dx=8,int dy=8,Keys keys=Keys.None,Effects allowed=All)
        {
            var fn=(Transfer)Method(release?6:3,typeof(Transfer));
            int effect=(int)allowed;
            IntPtr data=Marshal.GetComInterfaceForObject(payload,typeof(ComData));
            try
            {
                Marshal.ThrowExceptionForHR(fn(target,data,(int)keys|(release?0:1),Point(X+dx,Y+dy),ref effect));
                return (Effects)effect;
            }
            finally { Marshal.Release(data); }
        }
        public Effects Hover(int dx,int dy,Keys keys=Keys.None,Effects allowed=All)
        {
            int effect=(int)allowed;
            var fn=(Over)Method(4,typeof(Over));
            Marshal.ThrowExceptionForHR(fn(target,1|(int)keys,Point(X+dx,Y+dy),ref effect));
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

    static void TestModifiers()
    {
        const Keys ctrl=Keys.ControlKey,link=Keys.ControlKey|Keys.ShiftKey;
        var drag=NewDrag();
        var data=drag.Payload();
        var bad=NewDrag().Payload();
        int reads=0,drops=0;
        Keys current=Keys.None,committed=Keys.None;
        Action<Keys> update=keys=>current=keys;
        Action<int,int> landed=(x,y)=>{drops++;committed=current;};
        Func<IDataObject,Effects,Effects> choose=(payload,allowed)=>{
            reads++;
            if (!drag.Matches(payload)) return Effects.None;
            return current==link ? Effects.Link : current==ctrl ? Effects.Copy : Effects.Move;
        };
        using (var preview=DesktopDrop.Preview(Area,choose,landed,update))
        {
            Check(preview.Probe(data,All,X,Y,false,ctrl|Keys.LeftMouseButton)==Effects.Copy && current==ctrl,
                  "probe delivers Ctrl without mouse-button bits");
            Check(preview.Probe(data,Effects.Copy|Effects.Link,X,Y,false)==0 && drops==0,
                  "modifier callback cannot add Move to an export");
            Check(preview.Probe(data,All,X,Y,true,link)==Effects.Link && drops==1 && committed==link,
                  "probe drop sees the final Ctrl+Shift state");
        }
        drops=reads=0;
        using (var test=DesktopDrop.Preview(Area,choose,landed,update))
        {
            test.WithHiddenReceiver(delegate(object surface)
            {
                using (var sink=new Receiver(surface))
                {
                    Check(sink.Send(data,false,keys:ctrl)==Effects.Copy && current==ctrl && reads==1,
                          "native DragEnter requests a copy while Ctrl is held");
                    for (int i=0;i<64;i++)
                        if (sink.Hover(i,30,ctrl)!=Effects.Copy) throw new InvalidOperationException("lost copy cursor");
                    Check(reads==1 && drops==0,"unchanged modifiers do not reread the drag payload");
                    Check(sink.Hover(30,12,link)==Effects.Link && current==link && reads==2,
                          "pressing Shift during Ctrl+drag updates the shortcut cursor");
                    Check(sink.Hover(32,12)==Effects.Move && current==Keys.None && reads==3,
                          "releasing modifiers restores the move cursor");
                    sink.Cancel();
                    Check(sink.Hover(30,12,ctrl)==0 && sink.Send(data,true,keys:link)==0 && drops==0 && reads==3,
                          "leaving clears the cached payload before any modifier changes");
                    Check(sink.Send(bad,false)==0 && sink.Send(data,true,keys:ctrl)==0 && drops==0,
                          "modifier change cannot substitute a valid payload after a rejected token");
                    Check(sink.Send(data,false,keys:ctrl)==Effects.Copy && sink.Send(bad,true,keys:link)==0 && drops==0,
                          "final payload is revalidated after a modifier change");
                    Check(sink.Send(data,false,keys:ctrl,allowed:Effects.Copy)==Effects.Copy &&
                          sink.Hover(8,8)==0 && sink.Send(data,true)==0 && drops==0,
                          "a later broad effect mask cannot turn a copy-only source into Move");
                    Check(sink.Send(data,false,keys:link,allowed:Effects.Copy)==0 &&
                          sink.Hover(8,8,ctrl)==Effects.Copy && drops==0,
                          "an unsupported shortcut recovers when Shift is released");
                    sink.Cancel();
                    Check(sink.Send(data,false)==Effects.Move && sink.Send(data,true,keys:link)==Effects.Link &&
                          committed==link && drops==1,"Drop uses Ctrl+Shift even without a final DragOver");
                }
            });
        }
        // Exercise the private drag token and the production modifier
        // callback together. Never execute the deferred disk operation.
        var path=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Vesperfold.Mock","sample.txt");
        var file=new IconDrag(new[]{path},null);
        var local=file.Payload();
        using (var preview=DesktopDrop.Preview(Area,file.DesktopMatch,file.AcceptDesktop,file.SetModifiers))
        {
            Check(preview.Probe(local,All,X,Y,false,ctrl)==Effects.Copy &&
                  preview.Probe(local,All,X,Y,true,link)==Effects.Link &&
                  file.Finish(Effects.Copy,null)==null && !local.GetDataPresent(DataFormats.FileDrop,true),
                  "private shortcut intent rejects a mismatched copy result and never exports CF_HDROP");
        }
        using (var test=DesktopDrop.Preview(Area,drag.DesktopMatch,drag.AcceptDesktop,drag.SetModifiers))
        {
            test.WithHiddenReceiver(delegate(object surface)
            {
                using (var sink=new Receiver(surface))
                {
                    Check(sink.Send(data,false,keys:ctrl)==0 && sink.Hover(10,10,link)==0,
                          "system icons reject copy and shortcut requests");
                    Check(sink.Send(data,true)==Effects.Move && drag.Finish(Effects.Move,null)!=null,
                          "a modifier release at Drop restores a valid private system-icon move");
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
            TestModifiers();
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
