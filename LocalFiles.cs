using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

// Physical file operations are separate from changes to virtual groups.
internal static class LocalFiles
{
    static readonly StringComparer Same = StringComparer.OrdinalIgnoreCase;
    const string DropEffect = "Preferred DropEffect";

    static void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) {
            Dialogs.Notice("文件操作",ex.GetBaseException().Message,null,true);
        }
    }

    static MenuItem Add(ItemsControl menu, string caption, Action clicked)
    {
        var item = new MenuItem { Header = caption };
        if (clicked != null) item.Click += delegate(object sender, RoutedEventArgs e) {
            e.Handled = true;
            Run(clicked);
        };
        menu.Items.Add(item);
        return item;
    }

    public static void Append(ItemsControl menu, string[] selected, string directory, Action<string,string> renamed, Action refresh)
    {
        var files = (selected ?? new string[0]).Where(Desk.Local).Distinct(Same).ToArray();
        bool dest = IsPlainDirectory(directory);
        bool single = files.Length == 1;
        renamed = renamed ?? delegate {};
        refresh = refresh ?? delegate {};
        if (files.Length > 0) {
            Add(menu, "复制", () => SetFiles(files, false));
            Add(menu, "剪切", () => SetFiles(files, true));
            Add(menu, "复制完整路径", () => Clipboard.SetText(String.Join(Environment.NewLine, files)));
            if (single) {
                Add(menu, "在资源管理器中选中", () => SelectInExplorer(files[0]));
                Add(menu, "重命名文件或文件夹…", () => Rename(files[0], renamed, refresh));
                Add(menu, "属性", () => ShowProperties(files[0]));
            }
            string parent = dest ? directory : Path.GetDirectoryName(files[0]);
            if (Desk.Local(parent) && (dest || files.All(p => Same.Equals(parent,Path.GetDirectoryName(p)))))
                Add(menu, "整理至新文件夹…", () => GroupFiles(files, parent, renamed, refresh));
            Add(menu, "移到回收站…", () => Recycle(files, renamed, refresh));
        }
        if (dest) {
            Add(menu, "粘贴…", () => Paste(directory, false, renamed, refresh));
            Add(menu, "粘贴为快捷方式…", () => Paste(directory, true, renamed, refresh));
            var create = Add(menu, "新建", null);
            Add(create, "文件夹…", () => NewItem(directory, null, refresh));
            Add(create, "文本文档…", () => NewItem(directory, ".txt", refresh));
            Add(create, "Markdown 文档…", () => NewItem(directory, ".md", refresh));
        }
    }

    static void Require(bool ok, string reason) { if (!ok) throw new IOException(reason); }

    static bool IsPlainDirectory(string path)
    {
        if (!Desk.Local(path)) return false;
        try { return Directory.Exists(Full(path)); }
        catch (Exception) { return false; }
    }

    // Check in root-to-leaf order. Looking up a child before checking its
    // ancestors would already follow a junction or an offline mount.
    static void Plain(string path)
    {
        const FileAttributes skip = FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Device;
        string current = Path.GetPathRoot(path);
        Require(!String.IsNullOrEmpty(current), "请选择本地路径。");
        Require((File.GetAttributes(current) & skip) == 0, "无法操作重定向或离线的磁盘。");
        foreach (string part in path.Substring(current.Length).Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries)) {
            current = Path.Combine(current,part);
            Require((File.GetAttributes(current) & skip) == 0,
                "路径包含联接、符号链接或离线项目，已停止文件操作。请在资源管理器中检查。\n" + current);
        }
    }

    static string Full(string path)
    {
        Require(Desk.Local(path) && path.IndexOf(':', 2) < 0, "仅支持本地文件或文件夹。");
        var full = Path.GetFullPath(path);
        string drive = Path.GetPathRoot(full);
        Require(new DriveInfo(drive).DriveType != DriveType.Network, "此处仅支持本地磁盘。");
        Plain(full);
        // Expand existing 8.3 aliases before checking nested folders.
        if (full.Contains("~")) {
            var name = new System.Text.StringBuilder(32768);
            uint n = GetLongPathNameW(full,name,(uint)name.Capacity);
            if (n > 0 && n < name.Capacity) full = name.ToString();
        }
        return full.Length == drive.Length ? drive : full.TrimEnd('\\');
    }

    static string Source(string path)
    {
        var f = Full(path);
        Require(f.Length > 3 && (File.Exists(f) || Directory.Exists(f)), "无法操作此项目，请检查路径和权限。\n" + f);
        return f;
    }

    static string NameIn(string parent, string name)
    {
        parent = Full(parent);
        Require(Directory.Exists(parent), "目标文件夹不存在。\n" + parent);
        Require(!String.IsNullOrWhiteSpace(name) && name.Length <= 255 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
            name.TrimEnd(' ','.') == name && !Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³]) *(\.|$)",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            "请输入合法的 Windows 名称。请勿输入路径或保留设备名。");
        return Path.Combine(parent, name);
    }

    static void Unused(string path)
    {
        Require(!File.Exists(path) && !Directory.Exists(path), "已有同名项目，操作已停止。\n" + path);
    }

    static string Suggest(string directory, string name, string ext)
    {
        directory = Full(directory);
        string candidate = name + ext;
        for (int i=2; Directory.Exists(Path.Combine(directory,candidate)) || File.Exists(Path.Combine(directory,candidate)); i++)
            candidate = name + " (" + i + ")" + ext;
        return candidate;
    }

    static bool Confirm(string title, string text)
    {
        return Dialogs.Notice(title,text,title,true);
    }

    static string Preview(string[] from)
    {
        return String.Join("\n", from.Take(6)) + (from.Length > 6 ? "\n…共 " + from.Length + " 项" : "");
    }

    [DllImport("kernel32.dll", EntryPoint="CreateDirectoryW", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool CreateDirectoryW(string path, IntPtr attrs);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern uint GetLongPathNameW(string path, System.Text.StringBuilder result, uint capacity);
    static void MakeDirectory(string path)
    {
        Full(Path.GetDirectoryName(path));
        if (!CreateDirectoryW(path, IntPtr.Zero)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }

    static void NewItem(string directory, string ext, Action refresh)
    {
        string name = Dialogs.Ask(ext == null ? "新建文件夹" : "新建文档", Suggest(directory,ext == null ? "新建文件夹" : "新建文档",ext ?? ""));
        if (String.IsNullOrWhiteSpace(name)) return;
        if (ext != null && !name.EndsWith(ext,StringComparison.OrdinalIgnoreCase)) name += ext;
        string path = NameIn(directory, name);
        Unused(path);
        if (!Confirm("新建项目", "将在磁盘上创建\n" + path)) return;
        Full(Path.GetDirectoryName(path));
        if (ext == null) MakeDirectory(path);
        else using (File.Open(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {}
        refresh();
    }

    internal static void Rename(string path, Action<string,string> renamed, Action refresh)
    {
        path = Source(path);
        string name = Dialogs.Ask("重命名磁盘上的项目", Path.GetFileName(path));
        if (String.IsNullOrWhiteSpace(name)) return;
        string next = NameIn(Path.GetDirectoryName(path),name);
        if (next == path) return;
        if (!Same.Equals(path,next)) Unused(next);
        string note = File.Exists(path) && !Same.Equals(Path.GetExtension(path),Path.GetExtension(next))
            ? "\n\n扩展名将改变，可能无法用原程序打开。" : "";
        if (!Confirm("重命名", "原路径\n" + path + "\n\n新路径\n" + next + note)) return;
        Move(path,next);
        renamed(path,next);
        refresh();
    }

    [DllImport("kernel32.dll", EntryPoint="MoveFileExW", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool MoveFileExW(string path, string to, uint flags);
    static void Move(string path, string to)
    {
        // Confirmations can stay open while the filesystem changes.
        Source(path);
        Full(Path.GetDirectoryName(to));
        // No replacement and no automatic copy/delete fallback between volumes.
        if (!MoveFileExW(path,to,0)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }

    static void SetFiles(string[] files, bool cut)
    {
        var data = new DataObject();
        data.SetData(DataFormats.FileDrop,files.Select(Source).ToArray());
        data.SetData(DropEffect,new MemoryStream(BitConverter.GetBytes(cut ? 2 : 1)));
        Clipboard.SetDataObject(data, true);
    }

    static void Paste(string directory, bool link, Action<string,string> renamed, Action refresh)
    {
        var data = Clipboard.GetDataObject();
        var files = data == null ? null : data.GetData(DataFormats.FileDrop) as string[];
        Require(files != null && files.Length > 0, "剪贴板里没有可粘贴的文件或文件夹。");
        var effect = data.GetData(DropEffect) as MemoryStream;
        bool cut = effect != null && effect.Length >= 4 && BitConverter.ToInt32(effect.ToArray(),0) == 2;
        Transfer(files, directory, link ? Mode.Link : cut ? Mode.Move : Mode.Copy, null, renamed, refresh);
    }

    public static void CopyInto(string[] paths, string directory, Action refresh)
    {
        Run(() => Transfer(paths, directory, Mode.Copy, null, delegate {}, refresh ?? delegate {}));
    }

    static void GroupFiles(string[] files, string parent, Action<string,string> renamed, Action refresh)
    {
        string name = Dialogs.Ask("整理至新文件夹", Suggest(parent, "新建文件夹", ""));
        if (!String.IsNullOrWhiteSpace(name)) Transfer(files,parent,Mode.Move,name,renamed,refresh);
    }

    enum Mode { Copy, Move, Link }

    static string[] Targets(string[] from, string folder, Mode kind)
    {
        var reserved = new HashSet<string>(Same);
        var targets = new List<string>();
        foreach (var f in from) {
            string leaf = Path.GetFileName(f);
            if (kind == Mode.Link) leaf = Desk.Label(f) + " - 快捷方式.lnk";
            else {
                Plain(f);
                Require(!folder.StartsWith(f+"\\", StringComparison.OrdinalIgnoreCase) && !Same.Equals(f,folder),
                    "不能将文件夹放入自身或其子目录。");
                if (kind == Mode.Move) {
                    Require(Same.Equals(Path.GetPathRoot(f),Path.GetPathRoot(folder)),
                        "跨盘移动请使用资源管理器，或先复制到目标磁盘。");
                    Require(!from.Any(other => f.StartsWith(other+"\\",StringComparison.OrdinalIgnoreCase)),
                        "请勿同时移动文件夹及其内部项目。");
                }
            }
            string dest = Path.Combine(folder,leaf);
            if (kind == Mode.Move) {
                Require(reserved.Add(dest), "所选项目中有同名文件，请分别移动。");
                Unused(dest);
            } else {
                string ext = kind != Mode.Link && Directory.Exists(f) ? "" : Path.GetExtension(leaf);
                string stem = leaf.Substring(0,leaf.Length-ext.Length);
                for (int i=2; File.Exists(dest) || Directory.Exists(dest) || !reserved.Add(dest); i++)
                    dest = Path.Combine(folder,stem+" ("+i+")"+ext);
            }
            targets.Add(dest);
        }
        return targets.ToArray();
    }

    static void Transfer(string[] files, string directory, Mode kind, string sub, Action<string,string> renamed, Action refresh)
    {
        var from = (files ?? new string[0]).Select(Source).Distinct(Same).ToArray();
        if (from.Length == 0) return;
        directory = Full(directory);
        Require(Directory.Exists(directory), "目标文件夹不存在。");
        string folder = sub == null ? directory : NameIn(directory, sub);
        if (sub != null) Unused(folder);
        var targets = Targets(from,folder,kind);
        string title = kind == Mode.Link ? "创建快捷方式" : kind == Mode.Copy ? "复制文件" : "移动文件";
        string effect = kind == Mode.Move ? "会移动实际文件，原位置将不再保留这些项目。" :
            (kind == Mode.Copy ? "保留原文件。" : "仅新建指向原文件的快捷方式。") + "同名项目将自动编号。";
        if (!Confirm(title, Preview(from) + "\n\n" + (sub == null ? "目标文件夹" : "新建目标文件夹") +
            "\n" + folder + "\n\n" + effect)) return;
        if (kind == Mode.Copy) { CopyAsync(from,targets,refresh); return; }
        if (sub != null) MakeDirectory(folder);
        int completed = 0;
        try {
            for (int i=0; i<from.Length; i++) {
                if (kind == Mode.Link) Shortcut(from[i],targets[i]);
                else { Move(from[i],targets[i]); renamed(from[i],targets[i]); }
                completed++;
            }
        } catch (Exception ex) {
            throw new IOException("已处理 " + completed + " 项，其余操作中止。\n" + ex.GetBaseException().Message);
        } finally { refresh(); }
    }

    static int copying;
    public static bool Copying { get { return copying>0; } }
    static async void CopyAsync(string[] from, string[] targets, Action refresh)
    {
        int done = 0;
        copying++;
        var started=DateTime.UtcNow;
        try {
            await Task.Run(delegate {
                for (int i=0; i<from.Length; i++) {
                    CopyTree(from[i],targets[i]);
                    done++;
                }
            });
            if((DateTime.UtcNow-started).TotalSeconds>1.5)Desk.Notify("已复制 "+done+" 项。");
        } catch(Exception ex) {
            Dialogs.Notice("复制中止","已完整复制 " + done + " 项。中断的文件夹可能只复制了一部分，请检查目标位置。\n" +
                ex.GetBaseException().Message,null,true);
        } finally { copying--;Run(refresh); }
    }

    static void CopyTree(string src, string dst)
    {
        Plain(src);
        if (!Directory.Exists(src)) { Plain(Path.GetDirectoryName(dst)); File.Copy(src,dst,false); return; }
        var contents = Directory.GetFileSystemEntries(src);
        MakeDirectory(dst);
        foreach(string child in contents) CopyTree(child,Path.Combine(dst, Path.GetFileName(child)));
    }

    static void Shortcut(string src, string dst)
    {
        Source(src);
        Full(Path.GetDirectoryName(dst));
        Type t = Type.GetTypeFromProgID("WScript.Shell",true);
        object shell = Activator.CreateInstance(t);
        string temp = Path.Combine(Path.GetDirectoryName(dst),Guid.NewGuid().ToString("N")+".lnk");
        object link = null;
        try {
            link = t.InvokeMember("CreateShortcut",System.Reflection.BindingFlags.InvokeMethod,null,shell,new object[]{temp});
            link.GetType().InvokeMember("TargetPath",System.Reflection.BindingFlags.SetProperty,null,link,new object[]{src});
            link.GetType().InvokeMember("Save",System.Reflection.BindingFlags.InvokeMethod,null,link,null);
            Move(temp,dst);
        } finally {
            if (link != null) Marshal.ReleaseComObject(link);
            Marshal.ReleaseComObject(shell);
        }
    }

    static void SelectInExplorer(string path)
    {
        Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + Source(path) + "\"") { UseShellExecute=true });
    }

    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct ShellInfo {
        public int size, mask;
        public IntPtr window;
        public string verb,file,args,folder;
        public int show;
        public IntPtr instance, id, className, classKey;
        public uint hotKey;
        public IntPtr icon, process;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool ShellExecuteEx(ref ShellInfo info);
    static void ShowProperties(string path)
    {
        var info = new ShellInfo { size=Marshal.SizeOf(typeof(ShellInfo)), mask=0x10c, show=1, verb="properties", file=Source(path) };
        if (!ShellExecuteEx(ref info)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }

    static void Recycle(string[] files, Action<string,string> renamed, Action refresh)
    {
        var paths = files.Select(Source).Distinct(Same).ToArray();
        foreach (string p in paths) {
            Require(new DriveInfo(Path.GetPathRoot(p)).DriveType == DriveType.Fixed,
                "此处只允许从本地固定磁盘移到回收站。");
            Require(!p.Substring(3).StartsWith("$Recycle.Bin",StringComparison.OrdinalIgnoreCase), "不能在回收站内执行此操作。");
            Require(!paths.Any(other => p.StartsWith(other + "\\",StringComparison.OrdinalIgnoreCase)),
                "请勿同时选中文件夹及其内部项目。");
        }
        if (!Confirm("移到回收站", Preview(paths) + "\n\n将磁盘上的项目移到系统回收站，快捷方式的目标不会被删除。\n如果系统提示永久删除，请选取消。")) return;
        try {
            foreach(string p in paths) {
                if (!RecycleOne(p)) {
                    Dialogs.Notice("回收站","系统未确认移入回收站，后续操作已停止。请检查原位置。\n"+p,null,true);
                    break;
                }
                renamed(p,null);
            }
        } finally { refresh(); }
    }

    // IFileOperation can report an aborted request as S_OK. Check both outcomes.
    static bool RecycleOne(string path)
    {
        Source(path);
        var op = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09"),true));
        IntPtr item = IntPtr.Zero;
        try {
            var iid = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out item));
            // RECYCLEONDELETE | ALLOWUNDO | WANTNUKEWARNING. No silent/permanent fallback.
            op.SetOperationFlags(0x00080000 | 0x0040 | 0x4000);
            var guard = new ShellRecycleGuard();
            op.DeleteItem(item,guard);
            op.PerformOperations();
            bool aborted;
            op.GetAnyOperationsAborted(out aborted);
            GC.KeepAlive(guard);
            return !aborted && guard.Recycled;
        } finally {
            if (item != IntPtr.Zero) Marshal.Release(item);
            Marshal.ReleaseComObject(op);
        }
    }

    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SHCreateItemFromParsingName(string name,IntPtr context,ref Guid iid,out IntPtr item);

    [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperation
    {
        void Advise(); void Unadvise(); void SetOperationFlags(uint flags);
        void SetProgressMessage(); void SetProgressDialog(); void SetProperties(); void SetOwnerWindow();
        void ApplyPropertiesToItem(); void ApplyPropertiesToItems(); void RenameItem(); void RenameItems();
        void MoveItem(); void MoveItems(); void CopyItem(); void CopyItems();
        void DeleteItem(IntPtr item,[MarshalAs(UnmanagedType.Interface)] IFileOperationProgressSink guard);
        void DeleteItems(); void NewItem(); void PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

}

    [ComVisible(true), Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IFileOperationProgressSink
    {
        void StartOperations(); void FinishOperations(int result);
        void PreRenameItem(uint f,IntPtr i,IntPtr n);
        void PostRenameItem(uint f,IntPtr i,IntPtr n,int r,IntPtr d);
        void PreMoveItem(uint f,IntPtr i,IntPtr t,IntPtr n);
        void PostMoveItem(uint f,IntPtr i,IntPtr t,IntPtr n,int r,IntPtr d);
        void PreCopyItem(uint f,IntPtr i,IntPtr t,IntPtr n);
        void PostCopyItem(uint f,IntPtr i,IntPtr t,IntPtr n,int r,IntPtr d);
        [PreserveSig] int PreDeleteItem(uint flags,IntPtr item);
        void PostDeleteItem(uint flags,IntPtr item,int result,IntPtr recycled);
        void PreNewItem(uint f,IntPtr i,IntPtr n);
        void PostNewItem(uint f,IntPtr i,IntPtr n,IntPtr template,uint attr,int r,IntPtr d);
        void UpdateProgress(uint total,uint done);
        void ResetTimer(); void PauseTimer(); void ResumeTimer();
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class ShellRecycleGuard : IFileOperationProgressSink
    {
        public bool Recycled;
        // TSF_DELETE_RECYCLE_IF_POSSIBLE. Veto permanent delete callbacks.
        public int PreDeleteItem(uint flags,IntPtr item) { return (flags & 0x80) != 0 ? 0 : unchecked((int)0x80004004); }
        public void PostDeleteItem(uint f,IntPtr i,int result,IntPtr recycled) { Recycled = result >= 0 && recycled != IntPtr.Zero; }
        public void StartOperations() {} public void FinishOperations(int result) {}
        public void PreRenameItem(uint f,IntPtr i,IntPtr n) {}
        public void PostRenameItem(uint f,IntPtr i,IntPtr n,int r,IntPtr d) {}
        public void PreMoveItem(uint f,IntPtr i,IntPtr t,IntPtr n) {}
        public void PostMoveItem(uint f,IntPtr i,IntPtr t,IntPtr n,int r,IntPtr d) {}
        public void PreCopyItem(uint f,IntPtr i,IntPtr t,IntPtr n) {}
        public void PostCopyItem(uint f,IntPtr i,IntPtr t,IntPtr n,int r,IntPtr d) {}
        public void PreNewItem(uint f,IntPtr i,IntPtr n) {}
        public void PostNewItem(uint f,IntPtr i,IntPtr n,IntPtr template,uint attr,int r,IntPtr d) {}
        public void UpdateProgress(uint total,uint done) {}
        public void ResetTimer() {} public void PauseTimer() {} public void ResumeTimer() {}
    }
