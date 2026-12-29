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
using System.Windows.Threading;
using Com=System.Runtime.InteropServices.ComTypes;

internal enum FileAction {
    Copy, Cut, CopyPath, Rename, Recycle, Properties, Locate,
    Paste, PasteLink, NewFolder, NewText, NewMarkdown
}

// Physical file operations are separate from changes to virtual groups.
internal static class LocalFiles
{
    static readonly StringComparer Same = StringComparer.OrdinalIgnoreCase;
    const string DropEffect = "Preferred DropEffect";
    internal const string LayoutCut = "Vesperfold.LayoutCut.v1";
    [DllImport("user32.dll")]
    static extern bool IsClipboardFormatAvailable(uint format);
    internal static bool HasFileDrop(){return IsClipboardFormatAvailable(15);} // CF_HDROP

    static bool Run(Action action)
    {
        try { action(); return true; }
        catch (Exception ex) {
            Dialogs.Notice("文件操作",ex.GetBaseException().Message,null,true);
            return false;
        }
    }

    // Copy/Cut are synchronous. Only remember a virtual cut if the clipboard
    // write succeeded. Disk actions report their actual results after refresh.
    internal static bool Execute(FileAction action, string[] selected, string directory, Action<string[]> created,
        bool quick=false, bool useLayout=false, Action<string[]> placeCut=null,Func<string[],bool,bool> validateCut=null)
    {
        return Run(delegate {
            switch (action) {
                case FileAction.NewFolder:
                case FileAction.NewText:
                case FileAction.NewMarkdown:
                    NewItem(directory,action==FileAction.NewText?".txt":action==FileAction.NewMarkdown?".md":null,
                        Desk.AfterFile,created,quick);
                    return;
                case FileAction.Paste:
                case FileAction.PasteLink:
                    Paste(directory,action==FileAction.PasteLink,Desk.Renamed,Desk.AfterFile,created,quick,useLayout,placeCut,validateCut);
                    return;
            }
            // Reject a mixed selection instead of silently deleting or cutting
            // only its disk-backed subset.
            Require(selected!=null && selected.Length>0 && selected.All(Desk.Local),
                "请先选择本地文件或文件夹。此电脑和回收站不能执行此操作。");
            var files=selected.Distinct(Same).ToArray();
            switch (action) {
                case FileAction.Copy: case FileAction.Cut:
                    SetFiles(files,action==FileAction.Cut,useLayout); return;
                case FileAction.CopyPath:
                    ClipboardAccess(()=>Clipboard.SetText(String.Join(Environment.NewLine,files))); return;
                case FileAction.Recycle:
                    Recycle(files,Desk.Renamed,Desk.AfterFile); return;
            }
            Require(files.Length==1,"请只选择一个文件或文件夹。");
            switch (action) {
                case FileAction.Rename: Rename(files[0],Desk.Renamed,Desk.AfterFile,created); break;
                case FileAction.Properties: ShowProperties(files[0]); break;
                case FileAction.Locate: SelectInExplorer(files[0]); break;
                default: throw new ArgumentOutOfRangeException("action");
            }
        });
    }

    static MenuItem Add(ItemsControl menu, string caption, Action clicked,string shortcut="")
    {
        var item = new MenuItem { Header = caption, InputGestureText=shortcut };
        if (clicked != null) item.Click += delegate(object sender, RoutedEventArgs e) {
            e.Handled = true;
            Run(clicked);
        };
        menu.Items.Add(item);
        return item;
    }

    public static void Append(ItemsControl menu, string[] selected, string directory, Action<string,string> renamed, Action refresh,
        Action<FileAction> dispatch=null)
    {
        var files = (selected ?? new string[0]).Where(Desk.Local).Distinct(Same).ToArray();
        bool dest = IsPlainDirectory(directory);
        bool single = files.Length == 1;
        renamed = renamed ?? delegate {};
        refresh = refresh ?? delegate {};
        Func<FileAction,Action,Action> route=(key,original)=>dispatch==null?original:(Action)(()=>dispatch(key));
        if (files.Length > 0) {
            Add(menu, "复制", route(FileAction.Copy,()=>SetFiles(files,false)),"Ctrl+C");
            Add(menu, "剪切", route(FileAction.Cut,()=>SetFiles(files,true)),"Ctrl+X");
            Add(menu, "复制完整路径", route(FileAction.CopyPath,()=>ClipboardAccess(()=>Clipboard.SetText(String.Join(Environment.NewLine,files)))),"Ctrl+Shift+C");
            if (single) {
                Add(menu, "打开文件所在位置", () => SelectInExplorer(files[0]),"Ctrl+Enter");
                Add(menu, "重命名…", route(FileAction.Rename,()=>Rename(files[0],renamed,refresh)),"F2");
                Add(menu, "属性", () => ShowProperties(files[0]),"Alt+Enter");
            }
            string parent = dest ? directory : Path.GetDirectoryName(files[0]);
            if (Desk.Local(parent) && (dest || files.All(p => Same.Equals(parent,Path.GetDirectoryName(p)))))
                Add(menu, "整理至新文件夹…", () => GroupFiles(files, parent, renamed, refresh));
            Add(menu, "移到回收站…", () => Recycle(files, renamed, refresh),"Del");
        }
        if (dest) {
            var paste=Add(menu, "粘贴…", route(FileAction.Paste,()=>Paste(directory,false,renamed,refresh)),"Ctrl+V");
            var link=Add(menu, "粘贴为快捷方式…", route(FileAction.PasteLink,()=>Paste(directory,true,renamed,refresh)),"Ctrl+Shift+V");
            paste.IsEnabled=link.IsEnabled=HasFileDrop();
            var create = Add(menu, "新建", null);
            Add(create, "文件夹…", route(FileAction.NewFolder,()=>NewItem(directory,null,refresh)),"Ctrl+Shift+N");
            Add(create, "文本文档…", route(FileAction.NewText,()=>NewItem(directory,".txt",refresh)),"Ctrl+Shift+T");
            Add(create, "Markdown 文档…", route(FileAction.NewMarkdown,()=>NewItem(directory,".md",refresh)));
        }
    }

    static void Require(bool ok, string reason) { if (!ok) throw new IOException(reason); }

    internal static Desk.FileIdentity Identify(string path){
        Desk.FileIdentity id;
        Require(Desk.IdentityOf(path,out id),"无法验证文件身份，请在资源管理器中操作。\n"+path);
        return id;
    }
    static void VerifySource(string path,Desk.FileIdentity id){
        Require(id.Same(Identify(path)),"原文件已被替换，操作已取消。\n"+path);
    }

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

    static void NewItem(string directory, string ext, Action refresh, Action<string[]> created=null, bool quick=false)
    {
        string proposed = Suggest(directory,ext == null ? "新建文件夹" : "新建文档",ext ?? "");
        string name = quick?proposed:Dialogs.Ask(ext == null ? "新建文件夹" : "新建文档", proposed, proposed.Length-(ext??"").Length);
        if (String.IsNullOrWhiteSpace(name)) return;
        if (ext != null && !name.EndsWith(ext,StringComparison.OrdinalIgnoreCase)) name += ext;
        string path = NameIn(directory, name);
        Unused(path);
        if (!quick&&!Confirm("新建项目", "将在磁盘上创建\n" + path)) return;
        Full(Path.GetDirectoryName(path));
        if (ext == null) MakeDirectory(path);
        else using (File.Open(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {}
        refresh();
        if (created!=null) created(new[]{path});
    }

    internal static void Rename(string path, Action<string,string> renamed, Action refresh, Action<string[]> created=null)
    {
        int stem;
        string leaf=RenameText(path,out stem);
        var id=Identify(path);
        string name=Dialogs.Ask("重命名磁盘上的项目",leaf,stem);
        if (String.IsNullOrWhiteSpace(name)) return;
        string next=CommitRename(path,name,false,()=>id.Same(Identify(path)));
        if(next==null)return;
        renamed(path,next);
        refresh();
        if (created!=null) created(new[]{next});
    }

    static string RenameExtension(string path)
    {
        var attr=File.GetAttributes(path);
        Require((attr&FileAttributes.System)==0,"系统项目不能在此重命名。");
        string leaf=Path.GetFileName(path);
        string ext=(attr&FileAttributes.Directory)!=0?"":Path.GetExtension(leaf);
        return ext.Length==leaf.Length?"":ext;
    }

    static bool ShortcutExtension(string ext)
    {
        return Same.Equals(ext,".lnk")||Same.Equals(ext,".url");
    }

    internal static string RenameText(string path,out int stem)
    {
        path=Source(path);
        string ext=RenameExtension(path);
        string leaf=Path.GetFileName(path);
        stem=leaf.Length-ext.Length;
        // Preserve the actual name even when the desktop hides ".exe" or
        // a shortcut suffix. Windows never edits the shortcut extension.
        return ShortcutExtension(ext)?leaf.Substring(0,stem):leaf;
    }

    internal static string CommitRename(string path,string name,bool inline,Func<bool> sameTarget=null)
    {
        path=Source(path);
        string ext=RenameExtension(path);
        Require(!String.IsNullOrWhiteSpace(name),"请输入文件或文件夹名称。");
        if(ShortcutExtension(ext)){
            if(name==Path.GetFileNameWithoutExtension(path))return null;
            if(name.EndsWith(ext,StringComparison.OrdinalIgnoreCase))name=name.Substring(0,name.Length-ext.Length);
            Require(!String.IsNullOrWhiteSpace(name)&&name.TrimEnd(' ','.')==name,"请输入有效的快捷方式名称。");
            name+=ext;
        }
        string next = NameIn(Path.GetDirectoryName(path),name);
        if(next==path)return null;
        if (!Same.Equals(path,next)) Unused(next);
        string nextExt=Path.GetExtension(name);
        if(name.Length==nextExt.Length)nextExt="";
        string note = File.Exists(path) && !Same.Equals(ext,nextExt)
            ? "\n\n扩展名将改变，可能无法用原程序打开。" : "";
        if((!inline||note.Length>0)&&!Confirm("重命名","原路径\n"+path+"\n\n新路径\n"+next+note))return null;
        Require(sameTarget==null||sameTarget(),"原文件已被移动或替换，未改动当前文件。");
        Move(path,next);
        return next;
    }

    internal static void ReplayRename(string source,string destination)
    {
        var previous=Source(source);
        var folder=Path.GetDirectoryName(previous);
        var next=NameIn(folder,Path.GetFileName(destination));
        Require(Same.Equals(next,destination),"无法跨目录撤销重命名。");
        if(!Same.Equals(previous,next))Unused(next);
        Move(previous,next);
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

    static void SetFiles(string[] files, bool cut, bool useLayout=false)
    {
        var data = new DataObject();
        var paths=files.Select(Source).ToArray();
        data.SetData(DataFormats.FileDrop,paths);
        data.SetData(DropEffect,new MemoryStream(BitConverter.GetBytes(cut ? 2 : 1)));
        // Keep a real CF_HDROP for Explorer. The extra marker prevents a
        // stale virtual cut from ever falling back to a physical desktop move.
        if(cut&&useLayout)data.SetData(LayoutCut,new MemoryStream(new byte[]{1}));
        ClipboardAccess(()=>Clipboard.SetDataObject(data,true),delegate{
            var posted=Clipboard.GetDataObject();
            var actual=posted==null?null:posted.GetData(DataFormats.FileDrop,false) as string[];
            return actual!=null&&paths.SequenceEqual(actual,Same)&&IsCut(posted)==cut&&
                posted.GetDataPresent(LayoutCut,false)==(cut&&useLayout);
        });
    }

    // The shell or a clipboard manager can briefly hold OpenClipboard.
    // Retry only that call. Never repeat a disk operation or replay a
    // paste against a clipboard changed during the wait.
    [DllImport("user32.dll")]
    static extern uint GetClipboardSequenceNumber();
    internal static void ClipboardAccess(Action action,Func<bool> posted=null)
    {
        uint sequence=GetClipboardSequenceNumber();
        for(int retry=0;;retry++){
            try{action();return;}
            catch(ExternalException e){
                if(e.ErrorCode!=unchecked((int)0x800401D0))throw;
                if(retry==3)throw new IOException("剪贴板正在被其他程序使用，请稍后重试。");
            }
            System.Threading.Thread.Sleep(15<<retry);
            if(GetClipboardSequenceNumber()!=sequence){
                // OleSetClipboard can succeed while OleFlushClipboard is busy.
                // Verify both paths and operation without writing a second time.
                if(posted!=null){
                    bool match=false;
                    ClipboardAccess(()=>match=posted());
                    if(match)return;
                }
                throw new IOException("剪贴板内容有变化，请重新操作。");
            }
        }
    }

    [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr handle);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr handle);
    [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref Com.STGMEDIUM medium);

    // Preferred DropEffect is a shell DWORD. Read that value directly, never
    // deserialize an application-defined clipboard payload as a managed object.
    static bool IsCut(IDataObject data)
    {
        if (!data.GetDataPresent(DropEffect,false)) return false;
        const string invalid="剪贴板中的文件操作信息无效，请重新复制或剪切。";
        var native=data as Com.IDataObject;
        Require(native!=null,invalid);
        var format=new Com.FORMATETC {
            cfFormat=unchecked((short)DataFormats.GetDataFormat(DropEffect).Id),
            dwAspect=Com.DVASPECT.DVASPECT_CONTENT, lindex=-1, tymed=Com.TYMED.TYMED_HGLOBAL
        };
        Com.STGMEDIUM medium;
        native.GetData(ref format,out medium);
        try {
            var handle=medium.unionmember;
            Require(medium.tymed==Com.TYMED.TYMED_HGLOBAL && handle!=IntPtr.Zero && GlobalSize(handle).ToUInt64()>=4,invalid);
            var p=GlobalLock(handle);
            Require(p!=IntPtr.Zero,invalid);
            try {
                int effect=Marshal.ReadInt32(p);
                // Explorer can advertise both COPY and LINK. Only an explicit
                // MOVE may remove anything from the previous location.
                Require(effect==2 || ((effect & 1)!=0 && (effect & ~7)==0),invalid);
                return effect==2;
            } finally { GlobalUnlock(handle); }
        } finally { ReleaseStgMedium(ref medium); }
    }

    internal static bool IsCurrentCut(string[] paths,bool logical)
    {
        bool match=false;
        ClipboardAccess(delegate{
            var data=Clipboard.GetDataObject();
            var list=data==null?null:data.GetData(DataFormats.FileDrop,false) as string[];
            match=list!=null&&list.SequenceEqual(paths,Same)&&IsCut(data)&&data.GetDataPresent(LayoutCut,false)==logical;
        });
        return match;
    }
    static void Paste(string directory, bool link, Action<string,string> renamed, Action refresh, Action<string[]> created=null,
        bool quick=false,bool useLayout=false,Action<string[]> placeCut=null,Func<string[],bool,bool> validateCut=null)
    {
        Require(IsPlainDirectory(directory),"请选择有效的本地目标文件夹。");
        bool cut=false,group=false;
        string[] files=null;
        ClipboardAccess(delegate{
            uint before=GetClipboardSequenceNumber();
            var data=Clipboard.GetDataObject();
            files=data==null?null:data.GetData(DataFormats.FileDrop,false) as string[];
            cut=!link&&files!=null&&IsCut(data);
            group=cut&&data.GetDataPresent(LayoutCut,false);
            Require(before==GetClipboardSequenceNumber(),"剪贴板内容有变化，请重新操作。");
        });
        Require(files != null && files.Length > 0, "剪贴板里没有可粘贴的文件或文件夹。");
        if(group)Require(validateCut!=null,"剪切的图标已变化，请重新剪切。");
        if(cut&&validateCut!=null&&!validateCut(files,group))return;
        if(group&&useLayout){
            Require(placeCut!=null,"请重新剪切要移动的图标。");
            placeCut(files);
            return;
        }
        Transfer(files,directory,link?Mode.Link:cut?Mode.Move:Mode.Copy,null,renamed,refresh,created,quick);
    }

    public static void CopyInto(string[] paths, string directory, Action refresh)
    {
        Run(() => Transfer(paths, directory, Mode.Copy, null, delegate {}, refresh ?? delegate {}));
    }
    internal static void DuplicateDrop(string[] paths,string directory,bool link,Action<string[]> created){
        Run(()=>Transfer(paths,directory,link?Mode.Link:Mode.Copy,null,delegate{},Desk.AfterFile,created,true));
    }

    static void GroupFiles(string[] files, string parent, Action<string,string> renamed, Action refresh)
    {
        var paths=files.Select(Source).Distinct(Same).ToArray();
        var identities=paths.Select(Identify).ToArray();
        string name = Dialogs.Ask("整理至新文件夹", Suggest(parent, "新建文件夹", ""));
        if(String.IsNullOrWhiteSpace(name))return;
        for(int i=0;i<paths.Length;i++)VerifySource(paths[i],identities[i]);
        Transfer(paths,parent,Mode.Move,name,renamed,refresh);
    }

    enum Mode { Copy, Move, Link }

    // Source has already normalized these absolute paths and expanded aliases.
    // A same-directory batch needs no index or parent substrings.
    internal static bool HasNestedSelection(string[] paths)
    {
        if (paths.Length < 2) return false;
        int shortest = paths.Min(p => p.Length);
        HashSet<string> selected = null;
        foreach (string path in paths) {
            for (int end = path.LastIndexOf('\\'); end >= shortest; end = path.LastIndexOf('\\',end-1)) {
                if (selected == null) selected = new HashSet<string>(paths,Same);
                if (selected.Contains(path.Substring(0,end))) return true;
            }
        }
        return false;
    }

    static string[] Targets(string[] from, string folder, Mode kind)
    {
        if (kind == Mode.Move)
            Require(!HasNestedSelection(from), "请勿同时移动文件夹及其内部项目。");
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
                }
            }
            string dest = Path.Combine(folder,leaf);
            if (kind == Mode.Move) {
                Require(reserved.Add(dest), "所选项目中有同名文件，请分别移动。");
                if (!Same.Equals(f,dest)) Unused(dest);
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

    static void Transfer(string[] files, string directory, Mode kind, string sub, Action<string,string> renamed, Action refresh, Action<string[]> created=null,bool quick=false)
    {
        var from = (files ?? new string[0]).Select(Source).Distinct(Same).ToArray();
        if (from.Length == 0) return;
        directory = Full(directory);
        Require(Directory.Exists(directory), "目标文件夹不存在。");
        string folder = sub == null ? directory : NameIn(directory, sub);
        if (sub != null) Unused(folder);
        var targets = Targets(from,folder,kind);
        // Pasting a cut file back into its current folder may still change its
        // group. Keep it in the result and omit the physical move.
        var indices=Enumerable.Range(0,from.Length).Where(i=>!Same.Equals(from[i],targets[i])).ToArray();
        if (indices.Length==0) {
            refresh();
            if (created!=null) created(targets);
            return;
        }
        string title = kind == Mode.Link ? "创建快捷方式" : kind == Mode.Copy ? "复制文件" : "移动文件";
        string effect = kind == Mode.Move ? "会移动实际文件，原位置将不再保留这些项目。" :
            (kind == Mode.Copy ? "保留原文件。" : "仅新建指向原文件的快捷方式。") + "同名项目将自动编号。";
        bool simpleCopy=quick&&sub==null&&(kind==Mode.Copy||kind==Mode.Link)&&
            from.All(p=>File.Exists(p)&&Same.Equals(Path.GetDirectoryName(p),folder));
        var ids=kind==Mode.Move?from.Select(Identify).ToArray():null;
        if (!simpleCopy&&!Confirm(title, Preview(indices.Select(i=>from[i]).ToArray()) + "\n\n" + (sub == null ? "目标文件夹" : "新建目标文件夹") +
            "\n" + folder + "\n\n" + effect)) return;
        if (kind == Mode.Copy) { CopyAsync(from,targets,refresh,created); return; }
        if(ids!=null)foreach(int i in indices)VerifySource(from[i],ids[i]);
        if (sub != null) MakeDirectory(folder);
        int completed = 0;
        try {
            foreach (int i in indices) {
                if (kind == Mode.Link) Shortcut(from[i],targets[i]);
                else {
                    if(completed!=0)VerifySource(from[i],ids[i]);
                    Move(from[i],targets[i]); renamed(from[i],targets[i]);
                }
                completed++;
            }
        } catch (Exception ex) {
            throw new IOException("已处理 " + completed + " 项，其余操作中止。\n" + ex.GetBaseException().Message);
        } finally {
            refresh();
            if (created!=null && completed>0)
                created(completed==indices.Length ? targets : indices.Take(completed).Select(i=>targets[i]).ToArray());
        }
    }

    static int copying;
    public static bool Copying { get { return copying>0; } }
    static async void CopyAsync(string[] from, string[] targets, Action refresh, Action<string[]> created)
    {
        int done = 0;
        copying++;
        var started=DateTime.UtcNow;
        var dispatcher=Dispatcher.CurrentDispatcher;
        string error=null;
        try {
            await Task.Run(delegate {
                for (int i=0; i<from.Length; i++) {
                    CopyTree(from[i],targets[i]);
                    done++;
                }
            });
        } catch(Exception ex) {
            error=ex.GetBaseException().Message;
        }
        Action finish=delegate {
            copying--;
            Run(delegate {
                refresh();
                if (created!=null && done>0) created(targets.Take(done).ToArray());
            });
            if(error!=null)
                Dialogs.Notice("复制中止","已完整复制 " + done + " 项。中断的文件夹可能只复制了一部分，请检查目标位置。\n" +
                    error,null,true);
            else if((DateTime.UtcNow-started).TotalSeconds>1.5)Desk.Notify("已复制 "+done+" 项。");
        };
        if(dispatcher.CheckAccess())finish();
        else await dispatcher.InvokeAsync(finish);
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
        // A second program can claim the destination during the confirmation.
        // The subsequent move also refuses replacement if a race occurs later.
        Unused(dst);
        string temp = Path.Combine(Path.GetDirectoryName(dst),Guid.NewGuid().ToString("N")+".lnk");
        Unused(temp);
        Type t = Type.GetTypeFromProgID("WScript.Shell",true);
        object shell = Activator.CreateInstance(t);
        object link = null;
        try {
            link = t.InvokeMember("CreateShortcut",System.Reflection.BindingFlags.InvokeMethod,null,shell,new object[]{temp});
            link.GetType().InvokeMember("TargetPath",System.Reflection.BindingFlags.SetProperty,null,link,new object[]{src});
            link.GetType().InvokeMember("Save",System.Reflection.BindingFlags.InvokeMethod,null,link,null);
            var created=Identify(temp);
            try { Move(temp,dst); }
            catch {
                Desk.FileIdentity current;
                if(Desk.IdentityOf(temp,out current)&&created.Same(current)){
                    try { File.Delete(temp); }
                    catch(IOException) {}
                    catch(UnauthorizedAccessException) {}
                }
                throw;
            }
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
        Require(!HasNestedSelection(paths), "请勿同时选中文件夹及其内部项目。");
        foreach (string p in paths) {
            Require(new DriveInfo(Path.GetPathRoot(p)).DriveType == DriveType.Fixed,
                "此处只允许从本地固定磁盘移到回收站。");
            Require(!p.Substring(3).StartsWith("$Recycle.Bin",StringComparison.OrdinalIgnoreCase), "不能在回收站内执行此操作。");
        }
        var ids=paths.ToDictionary(p=>p,Identify,Same);
        if (!Confirm("移到回收站", Preview(paths) + "\n\n将磁盘上的项目移到系统回收站，快捷方式的目标不会被删除。\n如果系统提示永久删除，请选取消。")) return;
        foreach(string p in paths)VerifySource(p,ids[p]);
        try {
            foreach(string p in paths) {
                if(paths.Length>1)VerifySource(p,ids[p]);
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
