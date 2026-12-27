using System;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

// Create and dispose on the WPF dispatcher thread. No input hooks, synthetic
// events or logs. The only click state retained is the current desktop gesture.
internal sealed class DesktopActions : IDisposable
{
    readonly Action onBlankDoubleClick, onSearch;
    readonly DispatcherTimer timer;
    readonly Gesture gesture = new Gesture();
    bool disposed, down;
    int primary;
    Receiver receiver;
    int hotkey;
    uint modifiers, key;
    public string HotkeyError { get; private set; }

    public DesktopActions(Action onBlankDoubleClick, Action onSearch)
    {
        if (onBlankDoubleClick == null || onSearch == null) throw new ArgumentNullException();
        this.onBlankDoubleClick = onBlankDoubleClick;
        this.onSearch = onSearch;
        timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += Observe;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Point { public int X, Y; }
    [DllImport("user32")] static extern int GetSystemMetrics(int index);
    [DllImport("user32")] static extern uint GetDoubleClickTime();
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32")] static extern IntPtr GetShellWindow();
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint kind);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr previous, string cls, string name);
    [DllImport("oleacc.dll")] static extern int AccessibleObjectFromPoint(
        Point point, [MarshalAs(UnmanagedType.Interface)] out Accessibility.IAccessible element,
        [MarshalAs(UnmanagedType.Struct)] out object child);

    static bool Blank(Point point)
    {
        IntPtr zero = IntPtr.Zero, hit = WindowFromPoint(point), shell = GetShellWindow();
        if (hit == zero || shell == zero) return false;
        uint pid, shellPid;
        if (GetWindowThreadProcessId(hit, out pid) == 0 ||
            GetWindowThreadProcessId(shell, out shellPid) == 0 || pid != shellPid) return false;

        // Exclude file manager windows and taskbars even though Explorer owns them.
        IntPtr root = GetAncestor(hit, 2); // GA_ROOT
        if (root == zero) return false;
        if (root != shell)
        {
            IntPtr w = zero;
            do { w = FindWindowEx(zero, w, "WorkerW", null); } while (w != zero && w != root);
            if (w == zero) return false;
        }
        IntPtr view = FindWindowEx(root, zero, "SHELLDLL_DefView", null);
        if (view == zero) return false;
        IntPtr list = FindWindowEx(view, zero, "SysListView32", null);
        if (list == zero) return false;
        if (!IsWindowVisible(list)) return hit == root || hit == view;
        if (hit != list) return false;

        // A visible SysListView32 contains both empty background and native icons.
        // Accept only its accessible list surface, never an item or uncertain hit.
        Accessibility.IAccessible element = null;
        object child;
        try
        {
            if (AccessibleObjectFromPoint(point, out element, out child) != 0 ||
                element == null || !(child is int) || (int)child != 0) return false;
            object role = element.get_accRole(0);
            return role is int && (int)role == 0x21; // ROLE_SYSTEM_LIST, CHILDID_SELF
        }
        catch (COMException) { return false; }
        catch (InvalidCastException) { return false; }
        catch (ArgumentException) { return false; }
        finally { if (element != null && Marshal.IsComObject(element)) Marshal.ReleaseComObject(element); }
    }

    sealed class Gesture
    {
        bool held, first, second;
        Point start;
        int then;
        public bool Held { get { return held; } }
        public void Clear() { held = first = second = false; start = new Point(); }
        public void Expire()
        {
            if ((first || held) && unchecked((uint)(Environment.TickCount - then)) > GetDoubleClickTime()) Clear();
        }
        public void Press(Point p, int now, uint interval, int dx, int dy)
        {
            second = first && unchecked((uint)(now - then)) <= interval &&
                     Math.Abs(start.X - p.X) <= dx && Math.Abs(start.Y - p.Y) <= dy;
            start = p; then = now; held = true; first = false;
        }
        public bool Release(Point p, int now, uint interval, int dx, int dy)
        {
            bool valid = held && unchecked((uint)(now - then)) <= interval &&
                         Math.Abs(start.X - p.X) <= dx && Math.Abs(start.Y - p.Y) <= dy;
            bool fire = valid && second;
            held = second = false;
            first = valid && !fire;
            if (!first) Clear();
            return fire;
        }
    }

    public bool EnableDoubleClick(bool enabled)
    {
        if (disposed) return false;
        timer.Stop(); gesture.Clear();
        if (enabled)
        {
            primary = GetSystemMetrics(23) != 0 ? 2 : 1; // SM_SWAPBUTTON
            down = GetAsyncKeyState(primary) < 0;
            timer.Start();
        }
        return true;
    }

    static bool Modified()
    {
        return GetAsyncKeyState(16) < 0 || GetAsyncKeyState(17) < 0 || GetAsyncKeyState(18) < 0
            || GetAsyncKeyState(91) < 0 || GetAsyncKeyState(92) < 0;
    }
    void Observe(object sender, EventArgs args)
    {
        bool pressed = GetAsyncKeyState(primary) < 0;
        if (pressed == down) { gesture.Expire(); return; }
        down = pressed;
        if (!pressed && !gesture.Held) return;
        Point p;
        int now = Environment.TickCount;
        if (!GetCursorPos(out p) || !Blank(p) || Modified()) { gesture.Clear(); return; }
        int dx = Math.Max(1, GetSystemMetrics(36) / 2), dy = Math.Max(1, GetSystemMetrics(37) / 2);
        if (pressed) gesture.Press(p, now, GetDoubleClickTime(), dx, dy);
        else if (gesture.Release(p, now, GetDoubleClickTime(), dx, dy) && !disposed && timer.IsEnabled)
            onBlankDoubleClick();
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
            if (message.Msg == 0x312 && owner.hotkey != 0 && message.WParam.ToInt32() == owner.hotkey)
            {
                int id = owner.hotkey;
                owner.timer.Dispatcher.BeginInvoke(new Action(delegate {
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
        disposed = true;
        timer.Stop(); timer.Tick -= Observe; gesture.Clear();
        ReleaseHotkey();
        if (receiver != null) { receiver.DestroyHandle(); receiver = null; }
    }
}
