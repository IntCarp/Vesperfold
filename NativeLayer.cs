using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

// Called on the WPF UI thread. No desktop reparenting, shell injection or wallpaper hooks.
internal static class NativeLayer
{
    const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    const int WS_VISIBLE = 0x10000000, WS_EX_TOPMOST = 8, WS_EX_TOOLWINDOW = 0x80;
    const int WS_EX_TRANSPARENT = 0x20, GW_HWNDPREV = 3;
    const int WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x08000000;
    const uint SWP_KEEP = 0x1 | 0x2 | 0x10 | 0x200; // NOSIZE | NOMOVE | NOACTIVATE | NOOWNERZORDER
    const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4, SW_SHOWNA = 8;
    const string Marker = "QingGeDesktop.HiddenIcons.2B042D48D460490E9A111D7E3A6A3AA1";
    static readonly IntPtr None = IntPtr.Zero;
    static readonly uint Pid = GetCurrentProcessId();
    static readonly IntPtr Owner = new IntPtr((long)Pid);
    static IntPtr hidden;
    static bool registered;
    static readonly string[] Carriers = { "Progman", "WorkerW" };
    static IntPtr lastShell, lastHost;
    static long nextOrder;

    // The caller checks this before constructing an idle HWND sequence. Explicit
    // Arrange calls always inspect the new membership, irrespective of the timer.
    internal static bool OrderDue { get { return Stopwatch.GetTimestamp() >= nextOrder; } }
    static void StateChanged(object sender, EventArgs e) { nextOrder = 0; }
    static void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) { nextOrder = 0; }

    delegate bool Visitor(IntPtr window, IntPtr data);
    [DllImport("kernel32")] static extern uint GetCurrentProcessId();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32")] static extern bool EnumWindows(Visitor callback, IntPtr data);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, int command);
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint kind);
    [DllImport("user32")] static extern IntPtr GetShellWindow();
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr previous, string cls, string title);
    [DllImport("user32")] static extern int GetWindowLongW(IntPtr h, int key);
    [DllImport("user32")] static extern int SetWindowLongW(IntPtr h, int key, int value);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr h, int command);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool SetProp(IntPtr h, string key, IntPtr value);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr GetProp(IntPtr h, string key);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr RemoveProp(IntPtr h, string key);

    static uint ProcessOf(IntPtr h)
    {
        uint pid;
        return GetWindowThreadProcessId(h, out pid) == 0 ? 0 : pid;
    }

    public static void Prepare(Window w)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == None) return;
        int style = GetWindowLongW(hwnd, GWL_EXSTYLE);
        int next = (style | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE) & ~WS_EX_APPWINDOW;
        if (next != style) SetWindowLongW(hwnd, GWL_EXSTYLE, next);
        w.StateChanged -= StateChanged;
        w.StateChanged += StateChanged;
        w.IsVisibleChanged -= VisibilityChanged;
        w.IsVisibleChanged += VisibilityChanged;
        nextOrder = 0;
    }

    internal static void ClickThrough(Window w, bool on)
    {
        if (w == null) return;
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == None || ProcessOf(hwnd) != Pid) return;
        int style = GetWindowLongW(hwnd, GWL_EXSTYLE);
        int next = on ? style | WS_EX_TRANSPARENT : style & ~WS_EX_TRANSPARENT;
        if (next != style) SetWindowLongW(hwnd, GWL_EXSTYLE, next);
    }

    // The desktop view can move between Progman and a WorkerW as the wallpaper changes.
    static IntPtr Desktop(out IntPtr view)
    {
        view = None;
        IntPtr shell = GetShellWindow();
        if (shell == None) return None;
        uint explorer = ProcessOf(shell);
        if (explorer == 0) return None;
        // Verify the cached carrier every time. Explorer may recreate its
        // DefView or move it to another host when wallpaper engines switch.
        if (lastShell == shell && lastHost != None && IsWindowVisible(lastHost) && ProcessOf(lastHost) == explorer)
        {
            IntPtr child = FindWindowEx(lastHost, None, "SHELLDLL_DefView", null);
            if (child != None && ProcessOf(child) == explorer) { view = child; return lastHost; }
        }
        lastHost = lastShell = None;
        foreach (string cls in Carriers)
        {
            IntPtr top = None;
            while ((top = FindWindowEx(None, top, cls, null)) != None)
            {
                if (ProcessOf(top) != explorer) continue;
                IntPtr child = FindWindowEx(top, None, "SHELLDLL_DefView", null);
                if (child == None || ProcessOf(child) != explorer) continue;
                view = child;
                lastShell = shell;
                lastHost = top;
                return top;
            }
        }
        return None;
    }

    // Walk only the visible band directly above the desktop. This avoids an
    // EnumWindows snapshot in the common case. Bound the walk because other
    // applications can change the Z order while it is being examined.
    static bool InPlace(IntPtr desktop, HashSet<IntPtr> requested)
    {
        int left = requested.Count;
        int limit = left + 64;
        IntPtr cursor = desktop;
        while (limit-- > 0)
        {
            IntPtr previous = GetWindow(cursor, GW_HWNDPREV);
            if (previous == None || previous == cursor) return false;
            cursor = previous;
            if (!IsWindowVisible(cursor) || IsIconic(cursor)) continue;
            if (!requested.Contains(cursor) || ProcessOf(cursor) != Pid) return false;
            if (--left == 0) return true;
        }
        return false;
    }

    public static void Arrange(IEnumerable<IntPtr> frames)
    {
        nextOrder = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 3;
        var requested = new HashSet<IntPtr>(frames);
        requested.Remove(None);
        if (requested.Count == 0) return;
        IntPtr view;
        IntPtr desktop = Desktop(out view);
        if (desktop == None || !IsWindowVisible(desktop))
        {
            nextOrder = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
            return;
        }
        if (InPlace(desktop, requested)) return;

        // Show Desktop can minimize tool windows on some builds. Restore only
        // our visible frames. Keep tray-hidden frames hidden and leave focus alone.
        foreach (IntPtr h in requested)
            if (h != None && IsIconic(h) && IsWindowVisible(h) && ProcessOf(h) == Pid)
                ShowWindow(h, SW_SHOWNOACTIVATE);

        // Snapshot front to back. Skip hidden helpers, never reorder other applications.
        var order = new List<IntPtr>();
        var boxes = new List<IntPtr>();
        if (!EnumWindows(delegate(IntPtr h, IntPtr unused)
        {
            if (IsWindowVisible(h) && !IsIconic(h))
            {
                order.Add(h);
                if (requested.Contains(h) && ProcessOf(h) == Pid) boxes.Add(h);
            }
            return true;
        }, None) || boxes.Count == 0) return;

        int anchor = order.IndexOf(desktop);
        if (anchor < 0) return;
        int first = anchor;
        while (first > 0 && boxes.Contains(order[first - 1])) first--;
        if (anchor - first == boxes.Count) return;

        // Keep overlapping boxes in their existing relative order. Never insert after
        // a topmost window, which would promote our frames into the topmost band.
        IntPtr previous = first == 0 ? None : order[first - 1];
        if (previous != None && (GetWindowLongW(previous, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0)
            previous = None;
        // A newly shown frame often sits at the front while all existing
        // frames are still correctly positioned. Leave that entire block alone.
        int settled = first;
        foreach (IntPtr box in boxes)
        {
            if (settled < anchor && order[settled] == box)
            {
                previous = box;
                settled++;
                continue;
            }
            if (ProcessOf(box) != Pid) continue;
            if (SetWindowPos(box, previous, 0, 0, 0, 0, SWP_KEEP)) previous = box;
            else nextOrder = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ScreenRect { public int Left,Top,Right,Bottom; }
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr hwnd,out ScreenRect rect);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,System.Text.StringBuilder name,int length);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out int result,int size);

    static bool Worker(IntPtr window)
    {
        var name = new System.Text.StringBuilder(32);
        return GetClassName(window,name,name.Capacity)==7 && name.ToString()=="WorkerW";
    }

    // In the older shell arrangement a wallpaper WorkerW can be a top-level
    // sibling behind the DefView host. Never accept an arbitrary WorkerW in front.
    static bool BehindDesktop(IntPtr window, IntPtr host)
    {
        if (!Worker(window)) return false;
        for (int i=0; i<64 && host!=None; i++)
        {
            host=GetWindow(host,2); // GW_HWNDNEXT
            if (host==window) return true;
        }
        return false;
    }

    static bool WallpaperOwner(uint pid)
    {
        // Reached only for a child of an authenticated Explorer desktop, never
        // a standalone editor, tray window or another foreground application.
        if (pid==0 || pid>Int32.MaxValue) return false;
        var helper=FindWindowEx(None,None,"WPEEventWindow",null);
        if (ProcessOf(helper)!=pid && ProcessOf(FindWindowEx(None,None,"WPETrayWindow",null))!=pid) return false;
        try
        {
            using (var process=Process.GetProcessById((int)pid))
            {
                var name=process.ProcessName;
                return String.Equals(name,"wallpaper64",StringComparison.OrdinalIgnoreCase) ||
                       String.Equals(name,"wallpaper32",StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    // Reject unrelated windows before resolving the desktop. A visible native
    // list still requires a separate accessibility check for the actual icon.
    internal static bool DesktopPoint(IntPtr hit, int x, int y, out bool nativeList)
    {
        nativeList=false;
        if (hit==None || !IsWindowVisible(hit)) return false;
        IntPtr shell=GetShellWindow(), root=GetAncestor(hit,2); // GA_ROOT
        if (shell==None || root==None) return false;
        uint explorer=ProcessOf(shell);
        if (explorer==0 || ProcessOf(root)!=explorer || (root!=shell && !Worker(root))) return false;
        IntPtr view, host=Desktop(out view);
        if (host==None || !IsWindowVisible(host) || shell!=lastShell) return false;
        IntPtr list=FindWindowEx(view,None,"SysListView32",null);
        if (list==None || ProcessOf(list)!=explorer) return false;
        if (IsWindowVisible(list))
        {
            nativeList=hit==list;
            return nativeList;
        }
        if (hit==host || hit==view || hit==shell) return true;
        if (root!=shell && root!=host && !BehindDesktop(root,host)) return false;

        // Windows 11 can put the wallpaper in Progman > WorkerW alongside a
        // layered DefView. Require monitor-sized surfaces all the way up to the
        // verified desktop, excluding small helpers and foreign child windows.
        var area=System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(x,y)).Bounds;
        if (!area.Contains(x,y)) return false;
        uint owner=ProcessOf(hit);
        if (owner!=explorer && !WallpaperOwner(owner)) return false;
        for (int i=0; i<12 && hit!=None; i++)
        {
            if (hit==host || hit==shell) return true;
            ScreenRect r;
            if (!IsWindowVisible(hit) || !GetWindowRect(hit,out r) ||
                r.Left>area.Left || r.Top>area.Top || r.Right<area.Right || r.Bottom<area.Bottom) return false;
            uint pid=ProcessOf(hit);
            if (pid==explorer)
            {
                if (!Worker(hit)) return false;
                owner=explorer;
            }
            else if (pid!=owner) return false;
            if (hit==root) return pid==explorer;
            hit=GetAncestor(hit,1); // GA_PARENT, never follow an owner popup
        }
        return false;
    }

    // Only called for an expanded meter. Skip fully covered desktops without
    // installing any global hooks or enumerating application titles.
    internal static bool Covered(IntPtr widget){
        if(widget==None)return true;
        int cloaked;
        if(DwmGetWindowAttribute(widget,14,out cloaked,4)==0&&cloaked!=0)return true;
        IntPtr active=GetForegroundWindow();
        if(active==None||active==lastHost||active==GetShellWindow()||ProcessOf(active)==Pid||
            !IsWindowVisible(active)||IsIconic(active)||(GetWindowLongW(active,GWL_EXSTYLE)&(WS_EX_TRANSPARENT|0x80000))!=0)return false;
        ScreenRect panel,cover;
        if(!GetWindowRect(widget,out panel)||!GetWindowRect(active,out cover)||
            cover.Left>panel.Left||cover.Top>panel.Top||cover.Right<panel.Right||cover.Bottom<panel.Bottom)return false;
        var name=new System.Text.StringBuilder(48);GetClassName(active,name,name.Capacity);
        string cls=name.ToString();
        return cls!="Progman"&&cls!="WorkerW"&&cls!="Shell_TrayWnd";
    }

    static IntPtr IconList()
    {
        IntPtr view;
        if (Desktop(out view) == None) return None;
        IntPtr list = FindWindowEx(view, None, "SysListView32", null);
        return list != None && ProcessOf(list) == ProcessOf(view) ? list : None;
    }

    static bool HasVisibleStyle(IntPtr h)
    {
        return (GetWindowLongW(h, GWL_STYLE) & WS_VISIBLE) != 0;
    }

    // The marker lives on the exact Explorer list window. Explorer recreation
    // discards it, so a stale HWND or a new login cannot inherit ownership.
    public static bool CoverIcons()
    {
        IntPtr list = IconList();
        if (list == None) return false;
        if (!HasVisibleStyle(list)) return true; // already hidden, do not take ownership
        if (!IsWindowVisible(list)) return false;
        IntPtr owner = GetProp(list, Marker);
        if (owner != None && owner != Owner) return false;
        if (!registered)
        {
            AppDomain.CurrentDomain.ProcessExit += delegate { RestoreIcons(); };
            AppDomain.CurrentDomain.UnhandledException += delegate { RestoreIcons(); };
            registered = true;
        }
        if (!SetProp(list, Marker, Owner)) return false;
        hidden = list;
        ShowWindow(list, SW_HIDE);
        if (!HasVisibleStyle(list) && GetProp(list, Marker) == Owner) return true;
        RestoreIcons();
        return false;
    }

    static void Release(IntPtr list, IntPtr owner)
    {
        if (list == None || GetProp(list, Marker) != owner) return;
        if (!HasVisibleStyle(list)) ShowWindow(list, SW_SHOWNA);
        if (HasVisibleStyle(list) && GetProp(list, Marker) == owner) RemoveProp(list, Marker);
    }

    public static void RestoreIcons()
    {
        IntPtr list = hidden;
        if (list == None) return;
        Release(list, Owner);
        if (GetProp(list, Marker) != Owner) hidden = None;
    }

    // Call once on normal startup after taking the single-instance lock.
    // Handles a terminated process with no shutdown callback. Never touches an
    // unmarked list or restores icons hidden by a still running instance.
    public static void RecoverIcons()
    {
        IntPtr list = IconList();
        if (list == None) return;
        IntPtr oldOwner = GetProp(list, Marker);
        if (oldOwner == None || oldOwner == Owner) return;
        long id = oldOwner.ToInt64();
        if (id <= 0 || id > Int32.MaxValue) return;
        try
        {
            using (Process old = Process.GetProcessById((int)id))
                if (!old.HasExited) return;
        }
        catch (ArgumentException) { } // no longer exists
        catch (InvalidOperationException) { return; }
        catch (System.ComponentModel.Win32Exception) { return; }
        Release(list, oldOwner);
    }
}
