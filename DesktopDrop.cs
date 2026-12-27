using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using Forms = System.Windows.Forms;
using ComData = System.Runtime.InteropServices.ComTypes.IDataObject;
using PointL = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

// COM must be able to query the standard IDropTarget IID. POINTL is passed
// by value in screen pixels, including negative coordinates.
[ComVisible(true),Guid("00000122-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IVesperfoldDropTarget
{
    [PreserveSig] int DragEnter([MarshalAs(UnmanagedType.Interface)] ComData data,int keys,PointL point,ref int effect);
    [PreserveSig] int DragOver(int keys,PointL point,ref int effect);
    [PreserveSig] int DragLeave();
    [PreserveSig] int Drop([MarshalAs(UnmanagedType.Interface)] ComData data,int keys,PointL point,ref int effect);
}

// One STA drag, one tiny native drop target per monitor. No permanent windows,
// hooks, cursor polling or WPF full-screen visual trees.
internal sealed partial class DesktopDrop : IDisposable
{
    readonly Func<IDataObject,DragDropEffects,DragDropEffects> match;
    readonly Action<int,int> dropped;
    readonly List<Surface> surfaces=new List<Surface>();
    readonly HashSet<IntPtr> handles=new HashSet<IntPtr>();
    readonly IntPtr host;
    bool disposed,accepted;

    DesktopDrop(IntPtr host,Func<IDataObject,DragDropEffects,DragDropEffects> match,Action<int,int> dropped)
    {
        this.host=host;
        this.match=match;
        this.dropped=dropped;
    }

    static bool Allowed
    {
        get { return !Desk.Testing && Desk.LiveSourcesAllowed && Desk.Data!=null && Desk.Data.Managed; }
    }

    internal static DesktopDrop Open(Func<IDataObject,DragDropEffects,DragDropEffects> match,Action<int,int> dropped)
    {
        if (match==null || dropped==null || !Allowed || NativeLayer.DropActive) return null;
        DesktopDrop session=null;
        try
        {
            IntPtr host=NativeLayer.DropHost();
            if (host==IntPtr.Zero || Forms.Application.OleRequired()!=System.Threading.ApartmentState.STA) return null;
            session=new DesktopDrop(host,match,dropped);
            NativeLayer.DropActive=true;
            foreach (var monitor in Forms.Screen.AllScreens)
            {
                var area=monitor.WorkingArea;
                if (area.Width<=0 || area.Height<=0 || !monitor.Bounds.Contains(area)) return session.Abort();
                var surface=new Surface(session,area);
                session.surfaces.Add(surface);
                if (!surface.Register()) return session.Abort();
                session.handles.Add(surface.Handle);
            }
            foreach (var surface in session.surfaces)
                if (!NativeLayer.ShowDrop(host,surface.Handle,surface.Area)) return session.Abort();
            if (!Allowed || !NativeLayer.CheckDrops(host,session.handles)) return session.Abort();
            return session;
        }
        catch (Exception)
        {
            if (session!=null) session.Dispose();
            return null;
        }
    }

    DesktopDrop Abort() { Dispose(); return null; }

    public void Dispose()
    {
        if (disposed) return;
        disposed=true;
        if (host==IntPtr.Zero) return;
        try
        {
            foreach (var surface in surfaces) surface.Close();
            handles.Clear();
            surfaces.Clear();
        }
        finally { NativeLayer.DropActive=false; }
    }

    // A simulation never acquires an HWND, registers OLE or participates in a
    // live drag. It exercises the same boundaries and one-shot callback.
    internal static DesktopDrop Preview(Rectangle workArea,Func<IDataObject,DragDropEffects,DragDropEffects> match,Action<int,int> dropped)
    {
        var preview=new DesktopDrop(IntPtr.Zero,match,dropped);
        preview.surfaces.Add(new Surface(preview,workArea));
        return preview;
    }

    internal DragDropEffects Probe(IDataObject data,DragDropEffects allowed,int x,int y,bool drop)
    {
        if (host!=IntPtr.Zero || disposed) return DragDropEffects.None;
        return Pick(surfaces[0],data,allowed,new PointL(x,y),drop);
    }

    DragDropEffects Pick(Surface surface,IDataObject data,DragDropEffects allowed,PointL point,bool drop)
    {
        const DragDropEffects safe=DragDropEffects.Move | DragDropEffects.Link | DragDropEffects.Copy;
        var area=surface.Area;
        if (disposed || accepted || data==null || !area.Contains(point) || (allowed&safe)==0) return DragDropEffects.None;
        try
        {
            if (host!=IntPtr.Zero && !Allowed) return DragDropEffects.None;
            var effect=match(data,allowed&safe)&allowed&safe;
            // Internal moves only change the layout. Explicit exports never
            // include Move in allowed, so they cannot signal file deletion.
            if ((effect&DragDropEffects.Move)!=0) effect=DragDropEffects.Move;
            else if ((effect&DragDropEffects.Link)!=0) effect=DragDropEffects.Link;
            if (effect==DragDropEffects.None || disposed || accepted) return DragDropEffects.None;
            if (drop)
            {
                if (host!=IntPtr.Zero && (!Allowed || !NativeLayer.CheckDrops(host,handles) ||
                    !Forms.Screen.FromPoint(point).WorkingArea.Contains(point))) return DragDropEffects.None;
                accepted=true;
                dropped(point.X,point.Y);
            }
            return effect;
        }
        catch (Exception) { return DragDropEffects.None; }
    }

    [DllImport("ole32")] static extern int RegisterDragDrop(IntPtr hwnd,IVesperfoldDropTarget target);
    [DllImport("ole32")] static extern int RevokeDragDrop(IntPtr hwnd);

    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    sealed class Surface : Forms.NativeWindow,IVesperfoldDropTarget
    {
        readonly DesktopDrop owner;
        internal readonly Rectangle Area;
        bool registered;
        int hover;

        internal Surface(DesktopDrop owner,Rectangle area) { this.owner=owner; Area=area; }

        internal bool Register()
        {
            CreateHandle(new Forms.CreateParams {
                Style=unchecked((int)0x80000000), ExStyle=NativeLayer.DropStyle, // WS_POPUP, initially hidden
                X=Area.Left,Y=Area.Top,Width=Area.Width,Height=Area.Height
            });
            registered=Handle!=IntPtr.Zero && RegisterDragDrop(Handle,this)==0;
            return registered;
        }

        internal void Close()
        {
            if (Handle==IntPtr.Zero) return;
            NativeLayer.HideDrop(Handle);
            try { if (registered) RevokeDragDrop(Handle); }
            catch (Exception) { }
            registered=false;
            try { DestroyHandle(); }
            catch (Exception) { }
        }

        int Read(ComData data,PointL point,int allowed,bool drop)
        {
            if (data==null) return 0;
            try
            {
                var source=data as IDataObject ?? new DataObject((object)data);
                return (int)owner.Pick(this,source,(DragDropEffects)allowed,point,drop);
            }
            catch (Exception) { return 0; }
        }

        public int DragEnter(ComData data,int keys,PointL point,ref int effect)
        {
            hover=effect=Read(data,point,effect,false);
            return 0;
        }
        public int DragOver(int keys,PointL point,ref int effect)
        {
            effect=owner.disposed || owner.accepted || !Area.Contains(point) ||
                (owner.host!=IntPtr.Zero && !Allowed) ? 0 : hover&effect;
            return 0;
        }
        public int DragLeave() { hover=0; return 0; }
        public int Drop(ComData data,int keys,PointL point,ref int effect)
        {
            int prior=hover;
            hover=0;
            effect=prior==0 ? 0 : Read(data,point,effect,true);
            return 0;
        }
    }
}
