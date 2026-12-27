using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Called on a background STA. Only frozen images are shared with WPF.
internal static class ShellIcons
{
    const int MaxIcons = 256;
    const long MaxBytes = 8L * 1024 * 1024;

    // Avoid allocating a combined path/size string on every UI cache probe.
    struct IconKey : IEquatable<IconKey>
    {
        readonly string path;
        public readonly int Size;
        public IconKey(string value, int pixels)
        {
            path = value ?? String.Empty;
            Size = Math.Max(16, Math.Min(256, pixels));
        }
        public bool Equals(IconKey other)
        {
            return Size == other.Size && StringComparer.OrdinalIgnoreCase.Equals(path, other.path);
        }
        public override bool Equals(object other) { return other is IconKey && Equals((IconKey)other); }
        public override int GetHashCode()
        {
            return StringComparer.OrdinalIgnoreCase.GetHashCode(path ?? String.Empty) ^ Size;
        }
    }

    struct Entry
    {
        public IconKey Key;
        public ImageSource Image;
        public long Bytes;
    }

    static readonly Dictionary<IconKey, LinkedListNode<Entry>> Cache =
        new Dictionary<IconKey, LinkedListNode<Entry>>();
    static readonly LinkedList<Entry> Recency = new LinkedList<Entry>();
    static long usedBytes;
    static int version;

    public static void Clear()
    {
        lock (Cache)
        {
            Cache.Clear();
            Recency.Clear();
            usedBytes = 0;
            unchecked { version++; }
        }
    }

    // Only called with the cache lock held. The head is the most recent hit.
    static ImageSource Find(IconKey key)
    {
        LinkedListNode<Entry> node;
        if (!Cache.TryGetValue(key, out node)) return null;
        if (node != Recency.First)
        {
            Recency.Remove(node);
            Recency.AddFirst(node);
        }
        return node.Value.Image;
    }

    public static ImageSource Cached(string path, int requestedPixels)
    {
        var key = new IconKey(path, requestedPixels);
        lock (Cache) { return Find(key); }
    }

    static ImageSource Store(IconKey key, int before, ImageSource image)
    {
        var bitmap = image as BitmapSource;
        if (bitmap == null || !image.IsFrozen) return image;
        // WPF uses BGRA surfaces; account for at least 32 bits per pixel and
        // align scanlines to DWORDs even if a shell provider returns another format.
        long stride = ((long)bitmap.PixelWidth * Math.Max(32, bitmap.Format.BitsPerPixel) + 31) / 32 * 4;
        long bytes = stride * bitmap.PixelHeight;
        if (bytes <= 0 || bytes > MaxBytes) return image;
        lock (Cache)
        {
            // Another STA may have finished this icon or the user may have
            // refreshed the entire cache while extraction was in progress.
            var winner = Find(key);
            if (winner != null) return winner;
            if (version != before) return image;
            while (Cache.Count >= MaxIcons || usedBytes + bytes > MaxBytes)
            {
                Entry old = Recency.Last.Value;
                Cache.Remove(old.Key);
                Recency.RemoveLast();
                usedBytes -= old.Bytes;
            }
            var entry = new Entry { Key = key, Image = image, Bytes = bytes };
            Cache.Add(key, Recency.AddFirst(entry));
            usedBytes += bytes;
            return image;
        }
    }

    public static ImageSource Get(string path, int requestedPixels)
    {
        var key = new IconKey(path, requestedPixels);
        int size = key.Size;
        int before;
        ImageSource result;
        lock (Cache)
        {
            result = Find(key);
            if (result != null) return result;
            before = version;
        }
        try
        {
            if (path == "shell:RecycleBinFolder") result = Special(10, size);
            else if (path == "shell:MyComputerFolder") result = Special(17, size);
            else if (Local(path)) result = Read(path, size);
        }
        catch (Exception) { } // Broken links and missing icon resources are common.
        if (result == null)
            result = CopyIcon(LoadIcon(IntPtr.Zero, new IntPtr(32512)), false);
        if (result != null)
        {
            var bitmap = result as BitmapSource;
            if (bitmap != null && bitmap.PixelWidth > size && bitmap.PixelWidth == bitmap.PixelHeight)
            {
                // Resample in WIC, then detach the small image from its 256px source.
                double ratio = (double)size / bitmap.PixelWidth;
                var scaled = new TransformedBitmap(bitmap, new ScaleTransform(ratio, ratio));
                var pixels = new FormatConvertedBitmap(scaled, PixelFormats.Pbgra32, null, 0);
                int stride = pixels.PixelWidth * 4;
                byte[] data = new byte[stride * pixels.PixelHeight];
                pixels.CopyPixels(data, stride, 0);
                result = BitmapSource.Create(pixels.PixelWidth, pixels.PixelHeight, 96, 96,
                    PixelFormats.Pbgra32, null, data, stride);
            }
            if (!result.IsFrozen) result.Freeze();
            return Store(key, before, result);
        }
        return result;
    }

    static bool Local(string p)
    {
        if (String.IsNullOrEmpty(p) || p.Length < 3 || p[1] != ':' ||
            (p[2] != '\\' && p[2] != '/')) return false;
        uint type = GetDriveType(p.Substring(0, 2) + "\\");
        return type == 2 || type == 3 || type == 5 || type == 6;
    }

    // Read URL shortcuts as text. Never ask a URL handler to fetch a favicon.
    static string UrlIcon(string path, out int index)
    {
        string icon = null;
        index = 0;
        using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            if (input.Length > 1024 * 1024) return null;
            using (var lines = new StreamReader(input, Encoding.Default, true))
            {
                string line;
                while ((line = lines.ReadLine()) != null)
                {
                    if (line.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase)) icon = line.Substring(9);
                    if (line.StartsWith("IconIndex=", StringComparison.OrdinalIgnoreCase)) Int32.TryParse(line.Substring(10), out index);
                }
            }
        }
        return icon;
    }

    // Read only the saved target. Resolving a missing link can display UI or access remote paths.
    public static string Target(string path)
    {
        if (!Local(path) || !path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)) return null;
        object link = null;
        try
        {
            link = new ShellLink();
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Load(path, 0);
            var dest = new StringBuilder(32768);
            if (((IShellLinkW)link).GetPath(dest,dest.Capacity,IntPtr.Zero,4) < 0) return null;
            string p = Environment.ExpandEnvironmentVariables(dest.ToString());
            return Local(p) ? p : null;
        }
        catch (Exception) { return null; }
        finally { if (link != null && Marshal.IsComObject(link)) Marshal.ReleaseComObject(link); }
    }

    static ImageSource Read(string path, int size)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        int index = 0;
        string resource = null;
        if (ext == ".url")
            resource = UrlIcon(path, out index);
        else if (ext == ".lnk")
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Load(path, 0);
                var name = new StringBuilder(32768);
                if (link.GetIconLocation(name, name.Capacity, out index) >= 0)
                    resource = name.ToString();
                name.Length = 0;
                // SLGP_RAWPATH reads the stored target without resolving or launching it.
                if (link.GetPath(name, name.Capacity, IntPtr.Zero, 4) >= 0)
                {
                    string target = Environment.ExpandEnvironmentVariables(name.ToString());
                    if (Local(target)) path = target;
                    if (String.IsNullOrEmpty(resource) && Local(target) &&
                        String.Equals(Path.GetExtension(target), ".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        resource = target;
                        index = 0;
                    }
                }
            }
            finally { Marshal.ReleaseComObject(link); }
        }
        else if (ext == ".exe" || ext == ".ico")
            resource = path;
        if (!String.IsNullOrWhiteSpace(resource))
        {
            resource = Environment.ExpandEnvironmentVariables(resource.Trim().Trim('"'));
            if (Local(resource))
            {
                IntPtr h;
                // A 72px request often makes user32 enlarge a 48px frame. Request
                // the large resource explicitly before reducing it to display size.
                int frame = size > 32 ? 256 : size;
                uint count = PrivateExtractIcons(resource, index, frame, frame, out h, IntPtr.Zero, 1, 0);
                if (count == 1 && h != IntPtr.Zero)
                {
                    var extracted = CopyIcon(h, true);
                    if (extracted != null) return extracted;
                }
            }
        }
        // Avoid resolving shortcut targets on the network. For targetless links,
        // ask the shell for the generic association icon using a synthetic name.
        string suffix = Path.GetExtension(path);
        bool generic = String.Equals(suffix, ".lnk", StringComparison.OrdinalIgnoreCase)
            || String.Equals(suffix, ".url", StringComparison.OrdinalIgnoreCase);
        FileInfoNative info;
        uint flags = 0x4100; // SHGFI_ICON | SHGFI_SYSICONINDEX
        if (generic) flags |= 0x10; // SHGFI_USEFILEATTRIBUTES
        if (size <= 24) flags |= 1;
        SHGetFileInfo(generic ? "item" + suffix : path, 0x80, out info,
            (uint)Marshal.SizeOf(typeof(FileInfoNative)), flags);
        return FromShell(info, size);
    }

    static ImageSource Special(int csidl, int size)
    {
        IntPtr pidl;
        if (SHGetSpecialFolderLocation(IntPtr.Zero, csidl, out pidl) != 0) return null;
        try
        {
            FileInfoNative info;
            SHGetFileInfoW(pidl, 0, out info, (uint)Marshal.SizeOf(typeof(FileInfoNative)),
                size <= 24 ? 0x4109u : 0x4108u);
            return FromShell(info, size);
        }
        finally { Marshal.FreeCoTaskMem(pidl); }
    }

    static ImageSource FromShell(FileInfoNative info, int size)
    {
        var fallback = CopyIcon(info.icon, true);
        if (fallback == null || fallback.PixelWidth >= size || info.index < 0) return fallback;
        IImageList list;
        var iid = typeof(IImageList).GUID;
        if (SHGetImageList(4, ref iid, out list) != 0 || list == null) return fallback;
        try
        {
            IntPtr h;
            if (list.GetIcon(info.index, 1, out h) != 0) return fallback;
            var large = CopyIcon(h, true);
            if (large == null || large.PixelWidth <= fallback.PixelWidth) return fallback;
            // Some shell extensions put their small icon in a transparent 256px
            // canvas. Prefer the normal icon if the jumbo image has no detail.
            var pixels = new FormatConvertedBitmap(large, PixelFormats.Bgra32, null, 0);
            int stride = large.PixelWidth * 4;
            byte[] data = new byte[stride * large.PixelHeight];
            pixels.CopyPixels(data, stride, 0);
            int left = large.PixelWidth, right = -1;
            for (int i = 3; i < data.Length; i += 4)
            {
                if (data[i] < 16) continue;
                int x = (i % stride) / 4;
                left = Math.Min(x, left);
                right = Math.Max(x, right);
            }
            return right - left > large.PixelWidth / 2 ? large : fallback;
        }
        finally { Marshal.ReleaseComObject(list); }
    }

    static BitmapSource CopyIcon(IntPtr h, bool owned)
    {
        if (h == IntPtr.Zero) return null;
        try
        {
            var bmp = Imaging.CreateBitmapSourceFromHIcon(h, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bmp.Freeze();
            return bmp;
        }
        finally { if (owned) DestroyIcon(h); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileInfoNative
    {
        public IntPtr icon;
        public int index;
        public uint attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string type;
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLink { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder p, int n, IntPtr data, uint flags);
        void GetIDList(); void SetIDList(); void GetDescription(); void SetDescription();
        void GetWorkingDirectory(); void SetWorkingDirectory(); void GetArguments(); void SetArguments();
        void GetHotkey(); void SetHotkey(); void GetShowCmd(); void SetShowCmd();
        [PreserveSig] int GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder p, int n, out int index);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path, uint attrs, out FileInfoNative info, uint length, uint flags);
    [DllImport("shell32.dll", ExactSpelling = true)]
    static extern IntPtr SHGetFileInfoW(IntPtr pidl, uint attrs, out FileInfoNative info, uint length, uint flags);
    [DllImport("shell32.dll")]
    static extern int SHGetSpecialFolderLocation(IntPtr owner, int csidl, out IntPtr pidl);
    [ComImport, Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IImageList
    {
        void Add(); void ReplaceIcon(); void SetOverlayImage(); void Replace(); void AddMasked();
        void Draw(); void Remove();
        [PreserveSig] int GetIcon(int index, int flags, out IntPtr icon);
    }
    [DllImport("shell32.dll", EntryPoint = "#727")]
    static extern int SHGetImageList(int kind, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IImageList list);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetDriveType(string root);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint PrivateExtractIcons(string file, int index, int w, int h, out IntPtr icon, IntPtr id, uint count, uint flags);
    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")]
    static extern IntPtr LoadIcon(IntPtr module, IntPtr id);
}


