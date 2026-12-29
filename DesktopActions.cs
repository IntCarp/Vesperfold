using System;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

// Create and dispose on the WPF dispatcher thread. No input hooks, synthetic
// events or logs. The open menu has priority over desktop gestures.
internal sealed partial class DesktopActions : IDisposable
{
    readonly Action onBlankDoubleClick, onSearch;
    readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    readonly Gesture gesture = new Gesture();
    static readonly IntPtr Desktop = new IntPtr(-1);
    bool disposed, doubleClickRequested;
    Receiver receiver, mouse;
    Action<int,int> menuReceiver;
    int menuGeneration, routeChangedAt;
    bool discardOlderInput;
    int generation, dx, dy, dragX, dragY;
    int hotkey;
    uint modifiers, key;
    Func<int,int,IntPtr> blankTarget;
    public string HotkeyError { get; private set; }
    internal bool DoubleClickActive { get { return doubleClickRequested && mouse != null; } }
    internal string DoubleClickError { get; private set; }
    internal Func<int,int,IntPtr> BlankTarget
    {
        get { return blankTarget; }
        set { if (blankTarget != value) { ResetGesture(); blankTarget = value; } }
    }

    public DesktopActions(Action onBlankDoubleClick, Action onSearch)
    {
        if (onBlankDoubleClick == null || onSearch == null) throw new ArgumentNullException();
        this.onBlankDoubleClick = onBlankDoubleClick;
        this.onSearch = onSearch;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Point
    {
        public int X, Y;
        public Point(int x,int y) { X=x; Y=y; }
    }
    [DllImport("user32")] static extern int GetSystemMetrics(int index);
    [DllImport("user32")] static extern uint GetDoubleClickTime();
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] static extern uint GetMessagePos();
    [DllImport("user32")] static extern int GetMessageTime();
    [DllImport("user32")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("oleacc.dll")] static extern int AccessibleObjectFromPoint(
        Point point, [MarshalAs(UnmanagedType.Interface)] out Accessibility.IAccessible element,
        [MarshalAs(UnmanagedType.Struct)] out object child);

    static bool Blank(Point point)
    {
        IntPtr hit = WindowFromPoint(point);
        bool nativeList;
        if (!NativeLayer.DesktopPoint(hit,point.X,point.Y,out nativeList,true)) return false;
        if (!nativeList) return true;

        // A visible Explorer list can have real icons. Reject list items,
        // unknown providers and windows which changed during the COM call.
        Accessibility.IAccessible element = null;
        object child;
        try
        {
            if (AccessibleObjectFromPoint(point, out element, out child) != 0 ||
                element == null || !(child is int) || (int)child != 0) return false;
            object role = element.get_accRole(0);
            return role is int && (int)role == 0x21 && WindowFromPoint(point)==hit;
        }
        catch (COMException) { return false; }
        catch (InvalidCastException) { return false; }
        catch (ArgumentException) { return false; }
        finally { if (element != null && Marshal.IsComObject(element)) Marshal.ReleaseComObject(element); }
    }
    static bool BlankAt(Point point,ref bool? cached){
        if(!cached.HasValue)cached=Blank(point);
        return cached.Value;
    }

    // Coordinates and timestamps are supplied by the message, not measured
    // after a potentially busy dispatcher or an accessibility query.
    internal static int ClickDistance(int systemSize,double scale)
    {
        return Math.Max(1,Math.Max(systemSize/2,(int)Math.Ceiling(4*scale)));
    }
    internal static int DragDistance(int systemSize,double scale)
    {
        return Math.Max(1,Math.Max(systemSize,(int)Math.Ceiling(4*scale)));
    }
    internal sealed class Gesture
    {
        bool held, first, second;
        Point start;
        int then;
        IntPtr target;
        public bool Held { get { return held; } }
        public bool Pending { get { return held || first; } }
        public void Clear()
        {
            held = first = second = false;
            target=IntPtr.Zero; start=new Point(); then=0;
        }
        bool Near(Point p, int dx, int dy)
        {
            return Math.Abs((long)start.X-p.X)<=dx && Math.Abs((long)start.Y-p.Y)<=dy;
        }
        public void Move(Point p,int dx,int dy)
        {
            // Free motion between clicks is harmless. Compare the actual
            // two press points, but still cancel a held drag out and back.
            if (held && !Near(p,dx,dy)) Clear();
        }
        public void Press(Point p,int now,uint interval,int dx,int dy)
        {
            Press(p,now,interval,dx,dy,Desktop);
        }
        public void Press(Point p,int now,uint interval,int dx,int dy,IntPtr hit)
        {
            if (hit==IntPtr.Zero || held) { Clear(); return; }
            second=first && target==hit && unchecked((uint)(now-then))<=interval && Near(p,dx,dy);
            start=p; target=hit; then=now; held=true; first=false;
        }
        public bool Release(Point p,int now,uint interval,int dx,int dy)
        {
            return Release(p,now,interval,dx,dy,Desktop);
        }
        public bool Release(Point p,int now,uint interval,int dx,int dy,IntPtr hit)
        {
            bool valid=held && target==hit && unchecked((uint)(now-then))<=interval && Near(p,dx,dy);
            bool fire=valid && second;
            held=second=false;
            first=valid && !fire;
            if (!first) Clear();
            return fire;
        }
        // The receiver and replay tests use the same raw button sequence.
        // Input time controls the gesture; delivery lag is a separate guard.
        internal bool AddRaw(int buttons,Point at,int time,int received,uint interval,bool swapped,
            bool blocked,IntPtr hit,int pairX,int pairY,int dragX,int dragY)
        {
            if(buttons==0){Move(at,dragX,dragY);return false;}
            int down=swapped?4:1, up=down<<1;
            int maxAge=(int)Math.Max(750L,Math.Min(1500L,2L*interval));
            if(blocked||hit==IntPtr.Zero||unchecked(received-time)>maxAge||
               (buttons!=down&&buttons!=up&&buttons!=(down|up))||
               (held&&(buttons&down)!=0)||(!held&&buttons==up))
            {Clear();return false;}
            if((buttons&down)!=0)Press(at,time,interval,pairX,pairY,hit);
            return (buttons&up)!=0&&Release(at,time,interval,dragX,dragY,hit);
        }
    }

    const int WM_INPUT=0x00FF;
    const uint RIDEV_INPUTSINK=0x100, RIDEV_REMOVE=1, RID_INPUT=0x10000003;
    [StructLayout(LayoutKind.Sequential)]
    struct RawDevice
    {
        public ushort Page, Usage;
        public uint Flags;
        public IntPtr Target;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct RawHeader
    {
        public uint Type, Size;
        public IntPtr Device, WParam;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MousePacket
    {
        public RawHeader Header;
        // RAWMOUSE's button union starts on a DWORD boundary.
        public ushort Flags, Padding, Buttons, ButtonData;
        public uint RawButtons;
        public int LastX, LastY;
        public uint ExtraInfo;
    }
    static readonly uint DeviceSize = (uint)Marshal.SizeOf(typeof(RawDevice));
    static readonly uint HeaderSize = (uint)Marshal.SizeOf(typeof(RawHeader));
    static readonly uint PacketSize = (uint)Marshal.SizeOf(typeof(MousePacket));
    [DllImport("user32", SetLastError=true)] static extern bool RegisterRawInputDevices(
        ref RawDevice device,uint count,uint size);
    [DllImport("user32", SetLastError=true)] static extern uint GetRegisteredRawInputDevices(
        [Out] RawDevice[] devices,ref uint count,uint size);
    [DllImport("user32")] static extern uint GetRawInputData(
        IntPtr data,uint command,out MousePacket packet,ref uint size,uint headerSize);

    // One recipient per device class per process. Don't take an existing
    // registration or remove another component's replacement.
    static bool OtherMouseReceiver(IntPtr own)
    {
        // Start with a real buffer: a null probe itself can report
        // ERROR_INSUFFICIENT_BUFFER, including during unregistration.
        uint count=8;
        var devices=new RawDevice[count];
        uint found=GetRegisteredRawInputDevices(devices,ref count,DeviceSize);
        if (found==UInt32.MaxValue && Marshal.GetLastWin32Error()==122 && count>devices.Length)
        {
            devices=new RawDevice[count];
            found=GetRegisteredRawInputDevices(devices,ref count,DeviceSize);
        }
        if (found==UInt32.MaxValue) throw new Win32Exception();
        for (int i=0;i<found;i++)
            if (devices[i].Page==1 && devices[i].Usage==2 && devices[i].Target!=own) return true;
        return false;
    }

    internal void ResetGesture()
    {
        CancelBlankInput();
        unchecked { generation++; }
        gesture.Clear();
    }

    public bool EnableDoubleClick(bool enabled)
    {
        ResetGesture();
        if (disposed) { DoubleClickError="Vesperfold 正在退出。"; return false; }
        string error;
        bool success=SetMouse(enabled || blankInput || menuReceiver!=null,out error);
        doubleClickRequested=success && enabled;
        DoubleClickError=error;
        return success;
    }

    // One Raw Input recipient per mouse usage per process. Share it with
    // the current menu without changing the user's double-click preference.
    internal bool SetMenuReceiver(Action<int,int> receive)
    {
        if (disposed) return false;
        ResetGesture();
        unchecked { menuGeneration++; }
        // A WPF preview click may dismiss the menu before its WM_INPUT is
        // dequeued. Never send an earlier packet to the next consumer.
        discardOlderInput=mouse!=null && (doubleClickRequested || blankInput || receive!=null);
        routeChangedAt=Environment.TickCount;
        menuReceiver=null;
        string error;
        if (!SetMouse(doubleClickRequested || blankInput || receive!=null,out error)) return false;
        menuReceiver=receive;
        return true;
    }

    bool SetMouse(bool enabled,out string error)
    {
        error=null;
        if (enabled==(mouse!=null)) return true;
        // Keep the hotkey receiver independent. Destroying the mouse HWND on
        // disable also discards input queued for that registration.
        Receiver sink=mouse;
        mouse=null;
        try
        {
            if (enabled) sink=new Receiver(this);
            if (OtherMouseReceiver(sink.Handle))
            {
                if (!enabled) return true;
                error="本程序已有其他鼠标输入接收窗口，无法启用桌面双击。";
                return false;
            }
            var device=new RawDevice { Page=1, Usage=2, Flags=enabled?RIDEV_INPUTSINK:RIDEV_REMOVE,
                Target=enabled?sink.Handle:IntPtr.Zero };
            if (!RegisterRawInputDevices(ref device,1,DeviceSize)) throw new Win32Exception();
            if (enabled) mouse=sink;
            return true;
        }
        catch (Win32Exception e)
        {
            error=(enabled?"无法启用":"无法注销")+"桌面双击。"+e.Message;
            return false;
        }
        finally { if (sink!=null && mouse==null) sink.DestroyHandle(); }
    }

    static bool Modified()
    {
        return GetAsyncKeyState(16) < 0 || GetAsyncKeyState(17) < 0 || GetAsyncKeyState(18) < 0
            || GetAsyncKeyState(91) < 0 || GetAsyncKeyState(92) < 0;
    }

    bool BeforeRouteChange(int time)
    {
        if (!discardOlderInput) return false;
        if (unchecked(time-routeChangedAt)<=0 && unchecked((uint)(Environment.TickCount-routeChangedAt))<=Int32.MaxValue) return true;
        discardOlderInput=false;
        return false;
    }

    const int MouseDowns=0x0001|0x0004|0x0010|0x0040|0x0100;
    Action MenuPress(int flags,int time,uint xy)
    {
        if (menuReceiver==null || (flags&MouseDowns)==0 || BeforeRouteChange(time)) return null;
        int version=menuGeneration;
        int x=unchecked((short)xy), y=unchecked((short)(xy>>16));
        // Queue the dismissal after DefWindowProc has finished with WM_INPUT.
        // Replacing the menu invalidates even a callback with the same delegate.
        return delegate {
            if (!disposed && menuGeneration==version && menuReceiver!=null) menuReceiver(x,y);
        };
    }

    void Observe(IntPtr data)
    {
        MousePacket packet;
        uint bytes=PacketSize;
        if (GetRawInputData(data,RID_INPUT,out packet,ref bytes,HeaderSize)!=PacketSize ||
            packet.Header.Type!=0 || packet.Header.Size!=PacketSize) { ResetGesture(); return; }
        int buttons=packet.Buttons;
        if (menuReceiver!=null)
        {
            if ((buttons&MouseDowns)==0 || dispatcher.HasShutdownStarted) return;
            var press=MenuPress(buttons,GetMessageTime(),GetMessagePos());
            if (press!=null) dispatcher.BeginInvoke(DispatcherPriority.Input,press);
            return;
        }
        if ((!doubleClickRequested&&!blankInput) || (buttons!=0 && discardOlderInput && BeforeRouteChange(GetMessageTime()))) return;
        // The common motion-only path does not allocate, enumerate windows,
        // or dispatch more messages. A drag that returns to its start is invalid.
        if (buttons==0 && !gesture.Held && (!blankDrag.Held||blankDrag.Dragging||blankDrag.Released)) return;
        uint position=GetMessagePos();
        var point=new Point(unchecked((short)position),unchecked((short)(position>>16)));
        bool? blank=null;
        if(blankInput&&buttons==0x0400)ObserveBlankWheel(buttons,packet.ButtonData,point,ref blank);
        if(blankInput)ObserveBlankInput(buttons,point,ref blank);
        if(!doubleClickRequested)return;
        if (buttons==0) { gesture.Move(point,dragX,dragY); return; }

        bool swapped=GetSystemMetrics(23)!=0;
        int down=swapped?4:1;
        if ((buttons&~(down|(down<<1)))!=0 || ((buttons&down)==0 && !gesture.Held) || Modified() ||
            GetAsyncKeyState(swapped?1:2)<0 || GetAsyncKeyState(4)<0 || GetAsyncKeyState(5)<0 || GetAsyncKeyState(6)<0)
        { gesture.Clear(); return; }

        int now=GetMessageTime(), epoch=generation;
        uint interval=GetDoubleClickTime();
        if (!BlankAt(point,ref blank)) { gesture.Clear(); return; }
        IntPtr hit=blankTarget==null?Desktop:blankTarget(point.X,point.Y);
        if (!DoubleClickActive || epoch!=generation || hit==IntPtr.Zero) { gesture.Clear(); return; }
        if ((buttons&down)!=0)
        {
            dx=ClickDistance(GetSystemMetrics(36),Desk.Scale);
            dy=ClickDistance(GetSystemMetrics(37),Desk.Scale);
            dragX=DragDistance(GetSystemMetrics(68),Desk.Scale);
            dragY=DragDistance(GetSystemMetrics(69),Desk.Scale);
        }
        if(gesture.AddRaw(buttons,point,now,Environment.TickCount,interval,swapped,false,hit,
            dx,dy,dragX,dragY))NotifyDoubleClick(epoch);
    }

    void NotifyDoubleClick(int epoch)
    {
        if (dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(DispatcherPriority.Normal,new Action(delegate {
            if (DoubleClickActive && !disposed && generation==epoch) onBlankDoubleClick();
        }));
    }

    [DllImport("user32", SetLastError = true)] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr h, int id);
    sealed class Receiver : Forms.NativeWindow
    {
        readonly DesktopActions owner;
        public Receiver(DesktopActions owner)
        {
            this.owner = owner;
            CreateHandle(new Forms.CreateParams { Parent = new IntPtr(-3) }); // HWND_MESSAGE
        }
        protected override void WndProc(ref Forms.Message message)
        {
            if (message.Msg==WM_INPUT && owner.mouse==this)
            {
                try { owner.Observe(message.LParam); }
                catch (Exception) { owner.ResetGesture(); }
                // DefWindowProc still owns raw input cleanup. No legacy mouse
                // messages are captured, suppressed or reposted.
                base.WndProc(ref message);
                return;
            }
            if (message.Msg == 0x312 && owner.receiver==this && owner.hotkey != 0 && message.WParam.ToInt32() == owner.hotkey)
            {
                int id = owner.hotkey;
                owner.dispatcher.BeginInvoke(new Action(delegate {
                    if (!owner.disposed && owner.hotkey == id) owner.onSearch();
                }));
                return;
            }
            base.WndProc(ref message);
        }
    }

    static bool Parse(string shortcut, out uint mods, out uint vk)
    {
        mods = vk = 0;
        string[] parts = shortcut.ToUpperInvariant().Split('+');
        for (int i = 0; i < parts.Length - 1; i++)
        {
            string token = parts[i].Trim();
            uint bit = token == "ALT" ? 1u : token == "CTRL" || token == "CONTROL" ? 2u : token == "SHIFT" ? 4u : 0;
            if (bit == 0 || (mods & bit) != 0) return false;
            mods |= bit;
        }
        if (mods == 0) return false;
        string k = parts[parts.Length - 1].Trim();
        int f;
        if (k.Length == 1 && ((k[0] >= 'A' && k[0] <= 'Z') || (k[0] >= '0' && k[0] <= '9'))) vk = k[0];
        else if (k == "SPACE" || k == "空格") vk = 32;
        else if (k.StartsWith("F", StringComparison.Ordinal) &&
            Int32.TryParse(k.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out f) &&
            f >= 1 && f <= 24 && f != 12) vk = (uint)(111 + f);
        return vk != 0;
    }

    void ReleaseHotkey()
    {
        if (hotkey != 0) UnregisterHotKey(receiver.Handle, hotkey);
        hotkey = 0; modifiers = key = 0;
    }

    // Register the replacement first. A conflict leaves the old shortcut working.
    public bool HotkeyActive { get { return hotkey != 0; } }
    public bool SetHotkey(string shortcut)
    {
        HotkeyError = null;
        if (disposed) { HotkeyError = "Vesperfold 正在退出。"; return false; }
        if (String.IsNullOrWhiteSpace(shortcut)) { ReleaseHotkey(); return true; }
        uint mods, vk;
        if (!Parse(shortcut, out mods, out vk))
        {
            HotkeyError = "请用 Ctrl、Alt、Shift 中的至少一项搭配字母、数字、Space 或 F1 至 F24（不含 F12），例如 Ctrl+Alt+Q。";
            return false;
        }
        if (mods == modifiers && key == vk && hotkey != 0) return true;
        try
        {
            if (receiver == null) receiver = new Receiver(this);
            int id = hotkey == 1 ? 2 : 1;
            if (!RegisterHotKey(receiver.Handle, id, mods | 0x4000, vk)) // MOD_NOREPEAT
            {
                int error = Marshal.GetLastWin32Error();
                HotkeyError = error == 1409 ? "该快捷键已被占用，请换一个组合。" :
                    "该快捷键无法注册，请更换组合。错误码 " + error;
                return false;
            }
            ReleaseHotkey();
            hotkey = id; modifiers = mods; key = vk;
            return true;
        }
        catch (Win32Exception ex) { HotkeyError = "无法注册快捷键。"+ex.Message; return false; }
    }

    const string MenuPath = @"Software\Classes\DesktopBackground\Shell\Vesperfold.Actions";
    const string Tag = "VesperfoldMenuOwner", Identity = "Vesperfold.Actions.v1";
    static readonly string[,] Options = {
        {"01New", "新建整理框", "--new"},
        {"02Search", "搜索全部项目", "--search"},
        {"03Organize", "一键整理", "--organize"},
        {"04Wallpaper", "只看壁纸", "--wallpaper"},
        {"05Settings", "Vesperfold 设置", "--settings"}
    };
    [DllImport("shell32.dll")] static extern void SHChangeNotify(int code, uint flags, IntPtr a, IntPtr b);

    public static bool MenuEnabled
    {
        get
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(MenuPath, false))
                    return k != null && Identity.Equals(k.GetValue(Tag));
            }
            catch (UnauthorizedAccessException) { return false; }
            catch (SecurityException) { return false; }
        }
    }
    public static void SetMenu(bool enabled)
    {
        using (var k = Registry.CurrentUser.OpenSubKey(MenuPath, false))
        {
            if (k == null && !enabled) return;
            if (k != null && !Identity.Equals(k.GetValue(Tag)))
                throw new InvalidOperationException("右键菜单中存在同名项目，已保留原设置。");
        }
        if (!enabled) Registry.CurrentUser.DeleteSubKeyTree(MenuPath, false);
        else
        {
            string executable = "\"" + Forms.Application.ExecutablePath + "\"";
            using (var menu = Registry.CurrentUser.CreateSubKey(MenuPath))
            {
                menu.SetValue(Tag, Identity);
                menu.SetValue("MUIVerb", "Vesperfold");
                menu.SetValue("Icon", executable + ",0");
                menu.SetValue("SubCommands", "");
                for (int i = 0; i < Options.GetLength(0); i++)
                {
                    using (var item = menu.CreateSubKey(@"shell\" + Options[i,0]))
                    {
                        item.SetValue("", Options[i,1]);
                        item.SetValue("MUIVerb", Options[i,1]);
                        using (var command = item.CreateSubKey("command"))
                            command.SetValue("", executable + " " + Options[i,2]);
                    }
                }
            }
        }
        SHChangeNotify(0x08000000, 0x2000, IntPtr.Zero, IntPtr.Zero);
    }

    public void Dispose()
    {
        if (disposed) return;
        menuReceiver=null;
        unchecked { menuGeneration++; }
        blankInput=false;
        EnableDoubleClick(false);
        disposed = true;
        blankTarget=null;
        ReleaseHotkey();
        if (receiver != null) { receiver.DestroyHandle(); receiver = null; }
    }
}
