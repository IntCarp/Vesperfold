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
    readonly Action<DragDropKeyStates> modifiers;
    const DragDropKeyStates modifierMask=DragDropKeyStates.ControlKey|DragDropKeyStates.ShiftKey;
    readonly List<Surface> surfaces=new List<Surface>();
    readonly HashSet<IntPtr> handles=new HashSet<IntPtr>();
    readonly IntPtr host;
    bool disposed,accepted;

    DesktopDrop(IntPtr host,Func<IDataObject,DragDropEffects,DragDropEffects> match,Action<int,int> dropped,Action<DragDropKeyStates> modifiers)
    {
        this.host=host;
        this.match=match;
        this.dropped=dropped;
        this.modifiers=modifiers;
    }

    static bool Allowed
    {
        get { return !Desk.Testing && Desk.LiveSourcesAllowed && Desk.Data!=null && Desk.Data.Managed; }
    }

    internal static DesktopDrop Open(Func<IDataObject,DragDropEffects,DragDropEffects> match,Action<int,int> dropped,
        Action<DragDropKeyStates> modifiers=null)
    {
        if (match==null || dropped==null || !Allowed || NativeLayer.DropActive) return null;
        DesktopDrop session=null;
        try
        {
            IntPtr host=NativeLayer.DropHost();
            if (host==IntPtr.Zero || Forms.Application.OleRequired()!=System.Threading.ApartmentState.STA) return null;
            session=new DesktopDrop(host,match,dropped,modifiers);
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
    internal static DesktopDrop Preview(Rectangle workArea,Func<IDataObject,DragDropEffects,DragDropEffects> match,Action<int,int> dropped,
        Action<DragDropKeyStates> modifiers=null)
    {
        var preview=new DesktopDrop(IntPtr.Zero,match,dropped,modifiers);
        preview.surfaces.Add(new Surface(preview,workArea));
        return preview;
    }

    internal DragDropEffects Probe(IDataObject data,DragDropEffects allowed,int x,int y,bool drop,DragDropKeyStates keys=DragDropKeyStates.None)
    {
        if (host!=IntPtr.Zero || disposed) return DragDropEffects.None;
        return Pick(surfaces[0],data,allowed,new PointL(x,y),drop,keys);
    }

    DragDropEffects Pick(Surface surface,IDataObject data,DragDropEffects allowed,PointL point,bool drop,DragDropKeyStates keys)
    {
        const DragDropEffects safe=DragDropEffects.Move | DragDropEffects.Link | DragDropEffects.Copy;
        var area=surface.Area;
        if (disposed || accepted || data==null || !area.Contains(point) || (allowed&safe)==0) return DragDropEffects.None;
        try
        {
            if (host!=IntPtr.Zero && !Allowed) return DragDropEffects.None;
            if (modifiers!=null) modifiers(keys&modifierMask);
            if (disposed || accepted) return DragDropEffects.None;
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
        int hover,offered;
        IDataObject entered;
        DragDropKeyStates lastKeys;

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
            DragLeave();
            if (Handle==IntPtr.Zero) return;
            NativeLayer.HideDrop(Handle);
            try { if (registered) RevokeDragDrop(Handle); }
            catch (Exception) { }
            registered=false;
            try { DestroyHandle(); }
            catch (Exception) { }
        }

        int Read(ComData data,int keys,PointL point,int allowed,bool drop)
        {
            if (data==null) return 0;
            try
            {
                var source=data as IDataObject ?? new DataObject((object)data);
                var state=(DragDropKeyStates)keys&modifierMask;
                if (!drop && owner.modifiers!=null) { entered=source; lastKeys=state; }
                return (int)owner.Pick(this,source,(DragDropEffects)allowed,point,drop,state);
            }
            catch (Exception) { return 0; }
        }

        // DragOver supplies no IDataObject. Retain it only until Leave or
        // Drop and recheck the private token only when Ctrl/Shift changes.
        void UpdateHover(int keys,PointL point)
        {
            var state=(DragDropKeyStates)keys&modifierMask;
            if (entered==null || lastKeys==state) return;
            lastKeys=state;
            hover=(int)owner.Pick(this,entered,(DragDropEffects)offered,point,false,state);
        }
        public int DragEnter(ComData data,int keys,PointL point,ref int effect)
        {
            DragLeave();
            if (owner.disposed || owner.accepted || !Area.Contains(point) || (owner.host!=IntPtr.Zero && !Allowed))
            {
                effect=0;
                return 0;
            }
            offered=effect;
            hover=effect=Read(data,keys,point,effect,false);
            return 0;
        }
        public int DragOver(int keys,PointL point,ref int effect)
        {
            if (owner.disposed || owner.accepted || !Area.Contains(point) ||
                (owner.host!=IntPtr.Zero && !Allowed)) effect=0;
            else { UpdateHover(keys,point); effect=hover&effect; }
            return 0;
        }
        public int DragLeave() { entered=null; hover=offered=0; return 0; }
        public int Drop(ComData data,int keys,PointL point,ref int effect)
        {
            // The user can release a modifier between the last Over and
            // Drop. Recheck a previously forbidden operation against the
            // original token first, then always validate the final payload.
            if (hover==0) UpdateHover(keys,point);
            int prior=hover;
            int allowed=effect&offered;
            DragLeave();
            effect=prior==0 ? 0 : Read(data,keys,point,allowed,true);
            return 0;
        }
    }
}
