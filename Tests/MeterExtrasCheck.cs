// Isolated .NET Framework 4.8 x64 test. From the source root, use the same
// references and source list as Tests/verify-monitor.ps1, substituting
// /main:MeterExtrasCheck and Tests/MeterExtrasCheck.cs for its test harness.
// Synthetic samples only. No tray instance, shown windows, desktop input or device reads.
// /define:TRAY_ONLY restricts this to the NotifyIcon event-routing regression.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Serialization;
using Forms = System.Windows.Forms;

internal static partial class Desk
{
    // Record and abort the actual dispatcher calls before a message loop could
    // open a Hub. The tests exercise button filtering and dispatch, not Explorer.
    internal static int ProbeTrayDispatch(Forms.MouseButtons button, bool closing,
                                         bool hidden, bool wallpaper)
    {
        var before = ui;
        var dispatcher = Dispatcher.CurrentDispatcher;
        var posted = new List<DispatcherOperation>();
        var hooks = dispatcher.Hooks;
        DispatcherHookEventHandler capture = (s, e) => posted.Add(e.Operation);
        bool oldClosing = Closing, oldHidden = Hidden, oldClean = clean;
        try
        {
            ui = dispatcher;
            Closing = closing;
            Hidden = hidden;
            clean = wallpaper;
            hooks.OperationPosted += capture;
            TrayDoubleClick(null, new Forms.MouseEventArgs(button, 2, 10, 10, 0));
            if (Hidden != hidden || clean != wallpaper || Closing != closing)
                throw new InvalidOperationException("tray event changed visibility or shutdown state");
            return posted.Count;
        }
        finally
        {
            hooks.OperationPosted -= capture;
            foreach (var op in posted) op.Abort();
            ui = before;
            Closing = oldClosing;
            Hidden = oldHidden;
            clean = oldClean;
        }
    }
}

internal static class MeterExtrasCheck
{
    const int IO = 16, Space = 32, CpuHeat = 64, GpuHeat = 128;
    const double MiB = 1048576d, GiB = 1073741824d;
    static int passed;
    static void Check(bool valid, string name)
    {
        if (!valid) throw new InvalidOperationException(name);
        passed++;
    }

    static void Tray()
    {
        foreach (int mode in new[] { 0, 1, 2 })
        {
            bool hidden = mode != 0, wallpaper = mode == 2;
            foreach (var button in new[] { Forms.MouseButtons.Left, Forms.MouseButtons.Right,
                                            Forms.MouseButtons.Middle, Forms.MouseButtons.XButton1 })
            {
                int count = Desk.ProbeTrayDispatch(button, false, hidden, wallpaper);
                Check(count == (button == Forms.MouseButtons.Left ? 1 : 0),
                      "tray dispatch count " + button + " desktop mode " + mode);
            }
            Check(Desk.ProbeTrayDispatch(Forms.MouseButtons.Left, true, hidden, wallpaper) == 0,
                  "shutdown ignores tray input");
        }
        Check(!Hub.Visible && !Desk.Hidden && !Desk.WallpaperActive, "tray did not open or toggle anything");
    }

    static void RestoreHub()
    {
        // Prime only the already-open branch, with an unshown preview. No native
        // window or tray is created. Prevent the first-open path from running.
        var type = typeof(Hub);
        const BindingFlags instance = BindingFlags.NonPublic | BindingFlags.Instance;
        var current = type.GetField("current", BindingFlags.NonPublic | BindingFlags.Static);
        var page = type.GetField("page", instance);
        Check(current.GetValue(null) == null, "isolated hub fixture");
        object hub = Activator.CreateInstance(type, instance, null, new object[] { 0, true, 900d, 640d }, null);
        var w = (Window)type.GetField("w", instance).GetValue(hub);
        var interop = new WindowInteropHelper(w);
        try
        {
            current.SetValue(null, hub);
            page.SetValue(hub, 2);
            w.WindowState = WindowState.Minimized;
            Check(interop.Handle == IntPtr.Zero && Hub.Visible, "preloaded hub has no HWND");
            Hub.Open(0);
            Check(current.GetValue(null) == hub && (int)page.GetValue(hub) == 0 &&
                  w.WindowState == WindowState.Normal, "restore existing minimized hub, home page");
            Check(!w.IsVisible && interop.Handle == IntPtr.Zero, "hub fixture remained unshown");
        }
        finally { current.SetValue(null, null); w.Close(); }
    }

#if !TRAY_ONLY
    static void Options()
    {
        var xml = new XmlSerializer(typeof(Layout));
        foreach (string source in new[] { "<Layout/>", "<Layout><Monitor/></Layout>",
                                          "<Layout><Monitor Mask='63'/></Layout>" })
        {
            var legacy = (Layout)xml.Deserialize(new StringReader(source));
            legacy.Monitor.Normalize();
            Check(!legacy.Monitor.Enabled && legacy.Monitor.Mask == 63 &&
                  legacy.Monitor.Drives == "", "legacy six-item defaults, no opt-in");
        }

        var data = new Layout();
        var m = data.Monitor;
        m.Enabled = true;
        m.Mask = 255;
        m.Drives = "cCfF";
        m.Normalize();
        Check(m.Mask == 255 && m.Drives == "CF", "upper-case, distinct drive selection");
        var copy = m.Copy();
        copy.Mask = CpuHeat;
        copy.Drives = "Z";
        Check(m.Mask == 255 && m.Drives == "CF", "settings draft is independent");
        using (var buffer = new MemoryStream())
        {
            xml.Serialize(buffer, data);
            buffer.Position = 0;
            var restored = ((Layout)xml.Deserialize(buffer)).Monitor;
            restored.Normalize();
            Check(restored.Mask == 255 && restored.Drives == "CF" && restored.Enabled,
                  "XML round-trip preserves both extra bits and selected volumes");
            restored.PreservePause(new MonitorOptions { Enabled = false, Fold = true });
            Check(!restored.Enabled && restored.Fold && restored.Mask == 255 && restored.Drives == "CF",
                  "restore cannot unpause monitoring or discard selection");
        }
        m.Drives = null;
        m.Mask = 256;
        m.Normalize();
        Check(m.Drives == "" && m.Mask == 3, "invalid mask and missing volumes are safe");
        m.Drives = @"f:/，C:\ c:, f;0!中";
        m.Normalize();
        Check(m.Drives == "CF", "mixed separators, local roots, duplicates, invalid token");
        Check(MeterDisks.Normalize(@"\\server\share;C:\folder;\LogicalDisk(*)") == "",
              "paths and PDH expressions are not volume selections");

        for (int mask = 1; mask <= 255; mask++)
        {
            m.Mask = mask | 0x100;
            m.Normalize();
            Check(m.Mask == mask && Desk.LiveMask(m, true, true) == mask, "effective mask " + mask);
            Check(Desk.LiveMask(m, false, true) == 0 && Desk.LiveMask(m, true, false) == 0,
                  "inactive or invisible " + mask);
            m.Fold = true;
            Check(Desk.LiveMask(m, true, true) == 0 && m.Height == 33, "folded " + mask);
            m.Fold = false;
            m.Enabled = false;
            Check(Desk.LiveMask(m, true, true) == 0, "disabled " + mask);
            m.Enabled = true;
        }
    }

    static void Heights()
    {
        foreach (bool compact in new[] { true, false })
        {
            double row = MonitorView.BodyHeight(1, compact);
            Check(row > 0 && MonitorView.BodyHeight(63, compact) == 6 * row,
                  "unchanged single-volume layout");
            foreach (string drives in new[] { "", "C", "CF", "CFZ" })
            {
                for (int mask = 0; mask <= 255; mask++)
                {
                    int rows = 0;
                    for (int bit = 1; bit <= GpuHeat; bit <<= 1)
                        if ((mask & bit) != 0)
                            rows += (bit == IO || bit == Space) ? Math.Max(1, drives.Length) : 1;
                    double height = MonitorView.BodyHeight(mask, compact, drives);
                    Check(height == rows * row, "row count " + mask + "/" + drives + "/" + compact);
                    if (drives == "") Check(height == MonitorView.BodyHeight(mask, compact),
                                            "backward-compatible sizing " + mask);
                    if (mask != 0)
                    {
                        var m = new MonitorOptions { Mask = mask, Compact = compact, Drives = drives };
                        Check(m.ExpandedHeight == height + (compact ? 31 : 45), "settings height " + mask);
                    }
                }
            }
        }
    }

    static MachineSample Example()
    {
        var s = new MachineSample {
            Cpu = 17, Gpu = 51, CpuTemperature = 53, GpuTemperature = 67,
            Drive = "Q:", DiskFree = 95 * GiB, DiskTotal = 110 * GiB,
            ReadRate = 77 * MiB, WriteRate = 88 * MiB
        };
        // Insert in reverse selection order. The key, never enumeration order,
        // decides which label, capacity and rates belong together.
        s.Volumes.Add("F:", new VolumeSample { DiskFree = 39 * GiB, DiskTotal = 64 * GiB,
                                               ReadRate = 23 * MiB, WriteRate = 24 * MiB });
        s.Volumes.Add("C:", new VolumeSample { DiskFree = 6 * GiB, DiskTotal = 20 * GiB,
                                               ReadRate = 11 * MiB, WriteRate = 12 * MiB });
        return s;
    }

    static IEnumerable<TextBlock> Texts(DependencyObject node)
    {
        var element = node as UIElement;
        if (element != null && element.Visibility != Visibility.Visible) yield break;
        var text = node as TextBlock;
        if (text != null) yield return text;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (var child in Texts(VisualTreeHelper.GetChild(node, i))) yield return child;
    }

    static string Clean(string s)
    {
        return s.Replace(" ", "").Replace("℃", "°C").Replace("MiB", "MB").Replace("GiB", "GB");
    }
    static string Draw(MonitorView view, IList<MachineSample> history, int mask,
                       bool compact, string drives, bool legacy = false)
    {
        if (legacy) view.Render(history, mask, compact);
        else view.Render(history, mask, compact, drives);
        var size = new Size(210, MonitorView.BodyHeight(mask, compact, drives));
        view.Measure(size);
        view.Arrange(new Rect(size));
        string s = Clean(String.Join("|", Texts(view).Select(t => t.Text)));
        Check(!s.Contains("NaN") && !s.Contains("Infinity") && !s.Contains("∞"),
              "no nonfinite display values " + s);
        return s;
    }
    static void Has(string actual, params string[] expected)
    {
        foreach (string part in expected)
            Check(actual.Contains(part), "missing [" + part + "] in [" + actual + "]");
    }
    static void Lacks(string actual, params string[] forbidden)
    {
        foreach (string part in forbidden)
            Check(!actual.Contains(part), "unexpected [" + part + "] in [" + actual + "]");
    }

    static void SameRow(MonitorView view, params string[] values)
    {
        var rows = view.Children.OfType<UIElement>().Where(r => r.Visibility == Visibility.Visible)
            .Select(r => Clean(String.Join("|", Texts(r).Select(t => t.Text))));
        Check(rows.Any(row => values.All(value => row.Contains(value))),
              "wrong drive-to-row mapping for " + String.Join(" / ", values));
    }

    static void CheckValueWidths(MonitorView view)
    {
        foreach (var text in Texts(view))
        {
            string value = Clean(text.Text);
            if (!value.Contains("°C") && !value.Contains("MB/s") && !value.Contains("GB")) continue;
            var probe = new TextBlock { Text = text.Text, FontSize = text.FontSize,
                FontFamily = text.FontFamily, FontWeight = text.FontWeight, FontStyle = text.FontStyle,
                FontStretch = text.FontStretch };
            probe.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
            Check(text.ActualWidth + 1 >= probe.DesiredSize.Width,
                  "narrow card truncates " + text.Text + " in " + text.ActualWidth + " DIP");
        }
    }

    static void Display()
    {
        var view = new MonitorView();
        var cold = new MachineSample();
        Check(Double.IsNaN(cold.CpuTemperature) && Double.IsNaN(cold.GpuTemperature),
              "unavailable temperatures start missing");
        foreach (bool compact in new[] { true, false })
        {
            var point = Example();
            var history = new List<MachineSample> { point };
            string s = Draw(view, history, IO | Space, compact, "", true);
            Has(s, "Q:", "77MB/s", "88MB/s", "95GB");
            Lacks(s, "11MB/s", "23MB/s", "39GB");
            s = Draw(view, history, IO | Space, compact, "CF");
            Has(s, "C:", "F:", "11MB/s", "12MB/s", "23MB/s", "24MB/s", "6GB", "39GB");
            Lacks(s, "Q:", "77MB/s", "88MB/s", "95GB");
            SameRow(view, "C:", "11MB/s", "12MB/s");
            SameRow(view, "F:", "23MB/s", "24MB/s");
            SameRow(view, "C:", "6GB");
            SameRow(view, "F:", "39GB");
            CheckValueWidths(view);
            s = Draw(view, history, IO, compact, "C");
            Has(s, "C:", "11MB/s", "12MB/s");
            Lacks(s, "F:", "23MB/s", "6GB");
            s = Draw(view, history, IO, compact, "F");
            Has(s, "F:", "23MB/s", "24MB/s");
            Lacks(s, "C:", "11MB/s", "39GB");
            s = Draw(view, history, Space, compact, "F");
            Has(s, "F:", "39GB");
            Lacks(s, "C:", "/s");
            s = Draw(view, history, Space, compact, "C");
            Has(s, "C:", "6GB");
            Lacks(s, "F:", "39GB", "/s");
            s = Draw(view, history, CpuHeat, compact, "CF");
            Has(s, "CPU", "53°C");
            Lacks(s, "GPU", "67°C", "%", "C:", "F:");
            s = Draw(view, history, GpuHeat, compact, "CF");
            Has(s, "GPU", "67°C");
            Lacks(s, "CPU", "53°C", "%", "C:", "F:");
            s = Draw(view, history, 1 | 4 | CpuHeat | GpuHeat, compact, "");
            Has(s, "17%", "51%", "53°C", "67°C");
            var parsed = new MeterHeat.Readings(CpuHeat | GpuHeat);
            parsed.WmiSensor("/amdcpu/0/temperature/0", "Core (Tctl/Tdie)", 107);
            parsed.WmiSensor("/gpu-nvidia/0/temperature/0", "GPU Core", 79);
            var hot = new MachineSample { CpuTemperature = parsed.CpuValue, GpuTemperature = parsed.GpuValue };
            s = Draw(view, new[] { point, hot }, CpuHeat | GpuHeat, compact, "");
            Has(s, "107°C", "79°C");
            Lacks(s, "%", "53°C", "67°C");
            CheckValueWidths(view);
            // Losing one disk or sensor must not revive the aggregate sample or
            // retain text and plots from an older record at that position.
            var gone = Example();
            gone.Volumes.Remove("F:");
            gone.CpuTemperature = Double.NaN;
            gone.GpuTemperature = Double.PositiveInfinity;
            history.Add(gone);
            s = Draw(view, history, IO | Space | CpuHeat | GpuHeat, compact, "CF");
            Has(s, "C:", "F:", "11MB/s", "12MB/s", "6GB", "—");
            Lacks(s, "23MB/s", "24MB/s", "39GB", "95GB", "77MB/s", "53°C", "67°C", "0°C");
            SameRow(view, "F:", "—");
            SameRow(view, "CPU", "—");
            SameRow(view, "GPU", "—");
            s = Draw(view, null, CpuHeat | GpuHeat, compact, "CF");
            Has(s, "CPU", "GPU", "—");
            Lacks(s, "%", "0°C", "53°C", "67°C");
            s = Draw(view, null, IO | Space, compact, "CF");
            Has(s, "C:", "F:", "—");
            Lacks(s, "Q:", "6GB", "39GB", "11MB/s", "23MB/s");
            s = Draw(view, history, IO | Space, compact, "", true);
            Has(s, "Q:", "77MB/s", "88MB/s", "95GB");
            Lacks(s, "C:", "F:", "6GB", "39GB");
        }
        Check(Desk.MeterSamples.Count == 0, "rendering synthetic data leaves live history empty");
    }

    static void TemperatureRange()
    {
        var view = new MonitorView();
        var invalid = new MachineSample { CpuTemperature = 0, GpuTemperature = 140 };
        foreach (bool compact in new[] { true, false })
        {
            string s = Draw(view, new[] { Example(), invalid }, CpuHeat | GpuHeat, compact, "");
            Has(s, "—");
            Lacks(s, "°C");
            Check(s.Count(c => c == '—') == 2, "both invalid temperatures show a placeholder");
        }
    }

    static void Host()
    {
        var options = new MonitorOptions { Enabled = true, Compact = true, Mask = 240, Drives = "CF" };
        var meter = new MeterWindow(true);
        Func<string> render = () => {
            meter.Apply(options);
            Check(meter.Hwnd == IntPtr.Zero && !meter.IsVisible, "no live monitor window");
            var body = (FrameworkElement)meter.Content;
            var size = new Size(meter.Width, meter.Height);
            body.Measure(size);
            body.Arrange(new Rect(size));
            return Clean(String.Join("|", Texts(body).Select(t => t.Text)));
        };
        try
        {
            Desk.MeterSamples.Add(Example());
            string s = render();
            Has(s, "C:", "F:", "11MB/s", "23MB/s", "6GB", "39GB", "53°C", "67°C");
            Lacks(s, "Q:", "95GB");
            options.Fold = true;
            s = render();
            Lacks(s, "11MB/s", "23MB/s", "53°C", "67°C");
            options.Fold = false;
            options.Drives = "F";
            options.Compact = false;
            s = render();
            Has(s, "F:", "23MB/s", "39GB", "53°C", "67°C");
            Lacks(s, "C:", "11MB/s", "6GB", "Q:", "95GB");
        }
        finally { Desk.MeterSamples.Clear(); meter.Close(); }
    }

    static void Cancelled()
    {
        // Cancellation occurs before the first volume check or heat provider.
        // A temperature-only mask must reach a cancellation gate of its own.
        using (var feed = new Telemetry())
        {
            foreach (int mask in new[] { IO, Space, CpuHeat, GpuHeat, CpuHeat | GpuHeat, 255 })
            {
                int calls = 0;
                var s = feed.Read(mask, () => { calls++; return true; }, "CF");
                Check(calls > 0 && s.Volumes.Count == 0 && Double.IsNaN(s.DiskFree) &&
                      Double.IsNaN(s.CpuTemperature) && Double.IsNaN(s.GpuTemperature),
                      "cancel before selected channels " + mask);
            }
            var off = feed.Read(0, null, "CF");
            Check(off.Volumes.Count == 0 && Double.IsNaN(off.CpuTemperature) &&
                  Double.IsNaN(off.GpuTemperature), "disabled telemetry stays cold");
        }
    }

    static void Reconfigure()
    {
        int deliveries = 0;
        using (var pump = new MeterPump(action => deliveries++, point => deliveries++))
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var gate = typeof(MeterPump).GetField("gate", flags).GetValue(pump);
            var generation = typeof(MeterPump).GetField("version", flags);
            var last = typeof(MeterPump).GetField("last", flags);
            // Configure's monitor is reentrant. Hold it until disabled: the
            // worker cannot reach Telemetry.Read or observe a real disk.
            lock (gate)
            {
                try
                {
                    pump.Configure(IO, 2, "C");
                    int start = (int)generation.GetValue(pump);
                    var old = Example();
                    last.SetValue(pump, old);
                    pump.Configure(IO, 2, "c:");
                    Check((int)generation.GetValue(pump) == start && last.GetValue(pump) == old,
                          "same normalized volume keeps sample generation");
                    pump.Configure(IO, 2, "F");
                    Check((int)generation.GetValue(pump) != start && last.GetValue(pump) == null,
                          "change drive, same metric and interval drops old readings");
                    pump.Configure(CpuHeat, 2, "F");
                    int thermal = (int)generation.GetValue(pump);
                    pump.Configure(CpuHeat, 2, "CF");
                    Check((int)generation.GetValue(pump) == thermal,
                          "volume choice cannot restart temperature-only feed");
                }
                finally { pump.Configure(0, 2); }
            }
            Check(pump.WaitIdle(2000) && deliveries == 0, "no sample escaped synthetic reconfiguration");
        }
    }

#endif

    [STAThread]
    public static int Main()
    {
        try
        {
            Desk.Testing = true;
            Desk.Scale = 1;
            Desk.Data = new Layout { Managed = false };
            Tray();
            RestoreHub();
#if !TRAY_ONLY
            Options();
            Heights();
            Cancelled();
            Reconfigure();
            Display();
            Host();
            TemperatureRange();
#endif
            Console.WriteLine("COMPLETE MeterExtrasCheck " + passed);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("FAIL after " + passed + " assertions: " + ex);
            return 1;
        }
    }
}
