using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;

// A short-lived Shell menu host for the existing WPF tile window. The Shell
// supplies the commands and draws the classic native menu and its submenus.
internal static partial class NativeFileMenu
{
    const uint First=1, Last=0x6fff, Organize=0x7000;
    const string Extra="Vesperfold 整理选项…";
    const uint CanRename=0x10, ItemMenu=0x80, Extended=0x100, AsyncVerbState=0x400;
    const int InitPopup=0x117,DrawItem=0x2b,MeasureItem=0x2c,MenuChar=0x120;
    [ThreadStatic] static bool active;

    [StructLayout(LayoutKind.Sequential)]
    struct Point { public int X,Y; }

    [StructLayout(LayoutKind.Sequential)]
    struct InvokeInfo
    {
        public uint Size,Mask;
        public IntPtr Owner,Verb,Parameters,Directory;
        public int Show;
        public uint HotKey;
        public IntPtr Icon,Title,VerbW,ParametersW,DirectoryW,TitleW;
        public Point Location;
    }

    [ComImport,Guid("000214E6-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellFolder
    {
        void ParseDisplayName(); void EnumObjects(); void BindToObject(); void BindToStorage();
        void CompareIDs(); void CreateViewObject(); void GetAttributesOf();
        [PreserveSig] int GetUIObjectOf(IntPtr window,uint count,
            [In,MarshalAs(UnmanagedType.LPArray,SizeParamIndex=1)] IntPtr[] children,
            ref Guid iid,IntPtr reserved,[MarshalAs(UnmanagedType.Interface)] out IContextMenu menu);
    }

    [ComImport,Guid("000214E4-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr menu,uint index,uint first,uint last,uint flags);
        [PreserveSig] int InvokeCommand(ref InvokeInfo info);
        [PreserveSig] int GetCommandString(UIntPtr offset,uint flags,IntPtr reserved,IntPtr buffer,uint capacity);
    }
    // These flat declarations include all inherited slots in the native vtable.
    [ComImport,Guid("000214F4-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu2
    {
        void QueryContextMenu(); void InvokeCommand(); void GetCommandString();
        [PreserveSig] int HandleMenuMsg(uint message,IntPtr w,IntPtr l);
    }
    [ComImport,Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu3
    {
        void QueryContextMenu(); void InvokeCommand(); void GetCommandString(); void HandleMenuMsg();
        [PreserveSig] int HandleMenuMsg2(uint message,IntPtr w,IntPtr l,out IntPtr result);
    }

    [DllImport("shell32",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern int SHParseDisplayName(string name,IntPtr context,out IntPtr item,uint flags,IntPtr attributes);
    [DllImport("shell32")] static extern int SHGetSpecialFolderLocation(IntPtr owner,int id,out IntPtr item);
    [DllImport("shell32")] static extern int SHBindToParent(IntPtr full,ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IShellFolder folder,out IntPtr child);
    [DllImport("shell32")] static extern IntPtr ILFindLastID(IntPtr item);
    [DllImport("shell32")] static extern IntPtr ILClone(IntPtr item);
    [DllImport("shell32")] static extern bool ILRemoveLastID(IntPtr item);
    [DllImport("shell32")] static extern bool ILIsEqual(IntPtr left,IntPtr right);
    [DllImport("shell32")] static extern void ILFree(IntPtr item);
    [DllImport("user32")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32")] static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32")] static extern int GetMenuItemCount(IntPtr menu);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool AppendMenu(IntPtr menu,uint flags,UIntPtr command,string caption);
    [DllImport("user32")] static extern uint TrackPopupMenuEx(IntPtr menu,uint flags,int x,int y,IntPtr owner,IntPtr parameters);
    [DllImport("user32")] static extern bool EndMenu();
    [DllImport("user32")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32")] static extern short GetKeyState(int key);
    [DllImport("user32")] static extern bool PostMessageW(IntPtr window,uint message,IntPtr w,IntPtr l);

    static bool SameParent(IntPtr left,IntPtr right)
    {
        IntPtr a=ILClone(left),b=IntPtr.Zero;
        try
        {
            b=ILClone(right);
            return a!=IntPtr.Zero && b!=IntPtr.Zero && ILRemoveLastID(a) && ILRemoveLastID(b) && ILIsEqual(a,b);
        }
        finally
        {
            if (a!=IntPtr.Zero) ILFree(a);
            if (b!=IntPtr.Zero) ILFree(b);
        }
    }

    sealed partial class Session : IDisposable
    {
        readonly List<IntPtr> items=new List<IntPtr>();
        IShellFolder folder;
        IContextMenu commands;
        IContextMenu2 menu2;
        IContextMenu3 menu3;
        internal IntPtr Menu;
        internal uint Count;
        internal bool Rename,Tracking,Presented;

        internal bool Build(IntPtr owner,string[] files,bool rename,bool extended)
        {
            if (files==null || files.Length==0) return false;
            var children=new IntPtr[files.Length];
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i=0;i<files.Length;i++)
            {
                string path=files[i];
                IntPtr item;
                int hr;
                if (Desk.Special(path))
                    hr=SHGetSpecialFolderLocation(owner,Desk.Eq(path,Desk.Bin)?10:17,out item);
                else
                {
                    if (!Desk.Local(path)) return false;
                    path=Path.GetFullPath(path);
                    if (!File.Exists(path) && !Directory.Exists(path)) return false;
                    // Parse the shortcut itself. Resolving its target changes
                    // what Windows opens, renames or deletes.
                    hr=SHParseDisplayName(path,IntPtr.Zero,out item,0,IntPtr.Zero);
                }
                if (item!=IntPtr.Zero) items.Add(item);
                if (hr<0 || item==IntPtr.Zero || !seen.Add(path)) return false;
                if (i==0)
                {
                    var iid=typeof(IShellFolder).GUID;
                    if (SHBindToParent(item,ref iid,out folder,out children[0])<0 || folder==null) return false;
                }
                else
                {
                    // GetUIObjectOf accepts single-component child PIDLs of
                    // exactly one parent. Never silently drop part of a selection.
                    if (!SameParent(items[0],item)) return false;
                    children[i]=ILFindLastID(item);
                }
                if (children[i]==IntPtr.Zero || Marshal.ReadInt16(children[i])==0) return false;
            }
            var id=typeof(IContextMenu).GUID;
            if (folder.GetUIObjectOf(owner,(uint)children.Length,children,ref id,IntPtr.Zero,out commands)<0 ||
                commands==null) return false;
            menu3=commands as IContextMenu3;
            menu2=commands as IContextMenu2;
            Menu=CreatePopupMenu();
            if (Menu==IntPtr.Zero) return false;
            Rename=rename && files.Length==1 && !Desk.Special(files[0]);
            uint flags=ItemMenu|AsyncVerbState|(Rename?CanRename:0)|(extended?Extended:0);
            int result=commands.QueryContextMenu(Menu,0,First,Last,flags);
            if (result<0) return false;
            // LOWORD is the largest reserved offset plus one, not a count
            // of top-level rows. Submenus can populate lazily on WM_INITMENUPOPUP.
            Count=(uint)result&0xffff;
            return Count>0 && Count<=Last-First+1 && GetMenuItemCount(Menu)>0 &&
                AppendMenu(Menu,0x800,UIntPtr.Zero,null) && AppendMenu(Menu,0,(UIntPtr)Organize,Extra);
        }

        internal bool ShellId(uint id) { return id>=First && id<=Last && id-First<Count; }

        internal bool IsRename(uint id)
        {
            if (!ShellId(id)) return false;
            const int size=256;
            IntPtr buffer=Marshal.AllocCoTaskMem(size*2);
            try
            {
                foreach (uint mode in new uint[]{4,0}) // GCS_VERBW, then GCS_VERBA
                {
                    Marshal.WriteInt16(buffer,0);
                    if (commands.GetCommandString((UIntPtr)(id-First),mode,IntPtr.Zero,buffer,size)!=0) continue;
                    Marshal.WriteInt16(buffer,(size-1)*2,0);
                    Marshal.WriteByte(buffer,size-1,0);
                    string verb=mode==4?Marshal.PtrToStringUni(buffer):Marshal.PtrToStringAnsi(buffer);
                    if (String.Equals(verb,"rename",StringComparison.OrdinalIgnoreCase)) return true;
                    if (!String.IsNullOrEmpty(verb)) return false;
                }
                return false;
            }
            finally { Marshal.FreeCoTaskMem(buffer); }
        }

        internal IntPtr Message(IntPtr window,int message,IntPtr w,IntPtr l,ref bool handled)
        {
            if (!Tracking) return IntPtr.Zero;
            if (message==0x211 || (message==InitPopup && w==Menu)) Presented=true; // WM_ENTERMENULOOP
            if (message==2 || (message==0x18 && w==IntPtr.Zero) || (message==5 && w==(IntPtr)1))
            {
                EndMenu(); // owner destroyed, hidden, or minimized
                return IntPtr.Zero;
            }
            if (message!=InitPopup && message!=MenuChar &&
                !((message==DrawItem || message==MeasureItem) && w==IntPtr.Zero)) return IntPtr.Zero;
            try
            {
                IntPtr result;
                if (menu3!=null && menu3.HandleMenuMsg2((uint)message,w,l,out result)==0)
                {
                    handled=true;
                    return result;
                }
                if (menu3==null && message!=MenuChar && menu2!=null && menu2.HandleMenuMsg((uint)message,w,l)==0)
                {
                    handled=true;
                    return message==InitPopup?IntPtr.Zero:(IntPtr)1;
                }
            }
            catch (Exception) { } // never unwind into the window procedure
            return IntPtr.Zero;
        }

        internal uint Track(HwndSource source,Point point)
        {
            IntPtr window=source.Handle;
            HwndSourceHook hook=Message;
            source.AddHook(hook);
            try
            {
                if (source.IsDisposed) return 0;
                Tracking=true;
                // TPM_RETURNCMD | TPM_RIGHTBUTTON. Keep owner notifications
                // enabled for dynamic submenus and owner-drawn Shell extensions.
                return TrackPopupMenuEx(Menu,0x102,point.X,point.Y,window,IntPtr.Zero);
            }
            finally
            {
                Tracking=false;
                if (!source.IsDisposed)
                {
                    source.RemoveHook(hook);
                    PostMessageW(window,0,IntPtr.Zero,IntPtr.Zero); // WM_NULL after tracking
                }
            }
        }

        internal InvokeInfo Command(IntPtr owner,uint id,Point point)
        {
            if (!ShellId(id)) throw new ArgumentOutOfRangeException("id");
            var offset=new IntPtr((int)(id-First));
            return new InvokeInfo {
                Size=(uint)Marshal.SizeOf(typeof(InvokeInfo)),Mask=0x20004000, // PTINVOKE | UNICODE
                Owner=owner,Verb=offset,VerbW=offset,Show=1,Location=point
            };
        }

        internal int Invoke(IntPtr owner,uint id,Point point)
        {
            var info=Command(owner,id,point);
            return commands.InvokeCommand(ref info);
        }

        public void Dispose()
        {
            if (Menu!=IntPtr.Zero) { DestroyMenu(Menu); Menu=IntPtr.Zero; }
            // The three interface casts share one RCW. The child PIDLs
            // point inside the absolute PIDLs and must not be freed again.
            menu3=null; menu2=null; Count=0;
            try
            {
                if (commands!=null) { Marshal.ReleaseComObject(commands); commands=null; }
            }
            finally
            {
                try { if (folder!=null) { Marshal.ReleaseComObject(folder); folder=null; } }
                finally
                {
                    foreach (var item in items) Marshal.FreeCoTaskMem(item);
                    items.Clear();
                }
            }
        }
    }

    internal static bool Show(Window owner,string[] files,Action rename,Action organize)
    {
        if (Desk.Testing || owner==null || !owner.CheckAccess() || !owner.IsVisible ||
            Thread.CurrentThread.GetApartmentState()!=ApartmentState.STA) return false;
        if (active) return true;
        Point point;
        var source=PresentationSource.FromVisual(owner) as HwndSource;
        if (source==null || source.IsDisposed || !GetCursorPos(out point)) return false;
        bool shown=false;
        Action next=null;
        active=true;
        try
        {
            using (var session=new Session())
            {
                if (!session.Build(source.Handle,files,rename!=null,GetKeyState(16)<0) ||
                    source.IsDisposed || !owner.IsVisible) return false;
                uint selected=session.Track(source,point);
                // A zero result is also used for failures before the menu
                // loop starts. A real cancellation must not open a second menu.
                shown=selected!=0 || session.Presented;
                if (selected==0 || source.IsDisposed || !owner.IsVisible) return shown;
                if (selected==Organize) next=organize;
                else if (session.ShellId(selected))
                {
                    if (session.IsRename(selected)) { if (session.Rename) next=rename; }
                    else session.Invoke(source.Handle,selected,point);
                }
            }
        }
        catch (Exception) { return shown; }
        finally { active=false; }
        if (next!=null) next();
        return true;
    }
}
