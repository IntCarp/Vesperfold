using System;
using System.Linq;
using System.IO;
using System.Xml;
using System.Xml.Serialization;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Diagnostics;
using System.Threading;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

internal static partial class Desk {
    public const int MaxBoxes=200;
    public const string Bin="shell:RecycleBinFolder",Computer="shell:MyComputerFolder";
    static readonly StringComparer Compare=StringComparer.OrdinalIgnoreCase;
    public static bool Eq(string a,string b){return Compare.Equals(a,b);}
    public static bool Special(string p){return p==Bin||p==Computer;}
    public static string Label(string p){
        if(p==Bin)return "回收站";
        if(p==Computer)return "此电脑";
        string ext=Path.GetExtension(p);
        return Eq(ext,".lnk")||Eq(ext,".url")?Path.GetFileNameWithoutExtension(p):Path.GetFileName(p);
    }
    public static string Display(string p){
        string n=Label(p);
        if(Data.ShortLabels&&Eq(Path.GetExtension(p),".lnk")){
            const string tail=" - 快捷方式";
            if(n.EndsWith(tail)&&n.Length>tail.Length)n=n.Substring(0,n.Length-tail.Length);
            if(n.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)&&n.Length>4)n=n.Substring(0,n.Length-4);
        }
        return n;
    }
    public static string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Vesperfold");
    public static string Config {get{return Path.Combine(Home,"frames.xml");}}
    static string Import {get{return Path.Combine(Home,"initial-layout.xml");}}
    public static string BackupFolder {get{return Path.Combine(Home,"Backups");}}
    public static string[] Dirs={Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)};
    static readonly XmlSerializer Serializer=new XmlSerializer(typeof(Layout));
    public static Layout Data;
    static List<Frame> windows=new List<Frame>();
    static Forms.NotifyIcon tray;
    static List<FileSystemWatcher> watchers=new List<FileSystemWatcher>();
    public static DesktopActions Actions;
    static MapEntry mapping;
    public static void EnableMapping(bool on){
        if(Testing)return;
        if(on){
            if(mapping==null)mapping=new MapEntry(path=>Post(()=>Guard(()=>ConfirmMap(path))));
            if(!mapping.Listening){mapping.Dispose();mapping=null;throw new IOException("文件夹映射入口暂时不可用。请稍后重试。");}
            try{if(!MapEntry.Enabled)MapEntry.SetEnabled(true);}
            catch{mapping.Dispose();mapping=null;throw;}
        }else{
            MapEntry.SetEnabled(false);
            if(mapping!=null){mapping.Dispose();mapping=null;}
        }
    }
    static bool confirming;
    static void ConfirmMap(string path){
        if(Closing||confirming||!MapEntry.Enabled)return;
        confirming=true;
        try{
            if(Ask("将此文件夹映射到桌面？\n\n"+path+"\n\n整理框会显示目录内容，原文件保留在原位。","映射文件夹","确认映射")){
                MapFolder(path);
                Hub.Reload();
            }
        }finally{confirming=false;}
    }
    public static double Scale;
    public static int PX(double v){return (int)Math.Round(v*Scale);}
    public static double Dip(int n){return n/Scale;}
    public static bool Testing,Hidden,Busy,Closing;
    static bool dirty,clean,saveWarned;
    static DateTime saveAfter=DateTime.MinValue;
    static int hideAttempts;
    static DateTime rescan=DateTime.MaxValue;
    static Dispatcher ui;
    static List<byte[]> undo=new List<byte[]>();
    public static bool HasUndo {get{return undo.Count>0;}}
    public static bool IsDesktop(string p){return !Special(p)&&Dirs.Contains(Path.GetDirectoryName(p),Compare);}
    public static void Post(Action call){
        if(ui!=null&&!Closing&&!ui.HasShutdownStarted)ui.BeginInvoke(DispatcherPriority.Background,call);
    }
    public static bool Ask(string message,string title="确认操作",string action="继续"){
        if(Testing)return true;
        return Dialogs.Notice(title,message,action);
    }
    public static void Warn(string message){
        if(Testing)throw new ApplicationException(message);
        Dialogs.Notice("提示",message);
    }
    public static void Guard(Action call){
        try{call();}
        catch(Exception e){if(Testing)throw;Warn(e.GetBaseException().Message);}
    }
    public static void Notify(string message){
        if(tray!=null&&!Closing)tray.ShowBalloonTip(3500,"Vesperfold",message,Forms.ToolTipIcon.Info);
    }
    static List<string> Desktop(){
        var list=new List<string>();
        foreach(string d in Dirs.Distinct(Compare)){
            if(!Directory.Exists(d))continue;
            try{
                foreach(var f in new DirectoryInfo(d).GetFileSystemInfos())
                    if((f.Attributes&(FileAttributes.System|FileAttributes.Hidden))==0&&(Data.PublicFolders||!Eq(d,Dirs[1])||!(f is DirectoryInfo)))list.Add(f.FullName);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        return list.Distinct(Compare).OrderBy(Label).ToList();
    }
    public static bool Local(string p){
        if(p==null||p.Length<3||!Char.IsLetter(p[0])||p[1]!=':'||p[2]!='\\'||p.IndexOfAny(Path.GetInvalidPathChars())>=0||p.IndexOf(':',2)>=0)return false;
        try{return new DriveInfo(p.Substring(0,3)).DriveType!=DriveType.Network;}catch{return false;}
    }
    public static IEnumerable<string> All(){return Data.Regular.SelectMany(b=>b.Items).Concat(Data.Loose);}
    public static IEnumerable<string> Searchable(){return All().Concat(Data.Boxes.Where(b=>!b.Regular).SelectMany(b=>b.Paths)).Distinct(Compare);}
    public static void Reconcile(){
        DesktopStrip.Remember(Data);
        var desk=Desktop();
        var known=new HashSet<string>(Compare);
        foreach(var items in Data.Regular.Select(b=>b.Items).Concat(new[]{Data.Loose}))
            items.RemoveAll(p=>(!Special(p)&&(!Local(p)||(IsDesktop(p)&&Directory.Exists(Path.GetDirectoryName(p))&&!desk.Contains(p,Compare)&&!File.Exists(p)&&!Directory.Exists(p))))||!known.Add(p));
        var incoming=new[]{Bin,Computer}.Concat(desk).Where(p=>known.Add(p)).ToList();
        Data.Loose.AddRange(incoming);
        if(Data.Auto)Classify(incoming);
        Normalize();
    }
    public static void Normalize(){
        if(Data.Monitor==null)Data.Monitor=new MonitorOptions();
        Data.Monitor.Normalize();TrimSpots();
        Data.DblScope=ValidScope(Data.DblScope);
        Data.DesktopSize=Math.Max(0,Math.Min(2,Data.DesktopSize));
        Data.DesktopSort=Math.Max(0,Math.Min(Catalog.SortNames.Length-1,Data.DesktopSort));
        DesktopStrip.Sync(Data);
        for(int i=0;i<Data.Boxes.Count;i++)Data.Boxes[i].Normalize(i);
    }
    static Layout Read(Stream stream){
        using(var f=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=8388608})){
            var d=(Layout)Serializer.Deserialize(f);
            if(d.Boxes.Count>MaxBoxes)throw new InvalidDataException("整理框数量超出限制。");
            if(d.Boxes.Any(b=>b.Map&&!Local(b.Source)))throw new InvalidDataException("布局里包含无效的目录映射，请检查磁盘连接。");
            foreach(var b in d.Boxes)if(!b.Regular)b.Items.Clear();
            return d;
        }
    }
    public static Layout Read(string file){using(var f=File.OpenRead(file))return Read(f);}
    static byte[] Encode(Layout d){using(var f=new MemoryStream()){Serializer.Serialize(f,d);return f.ToArray();}}
    internal static Layout Initial(){
        Layout d;
        if(File.Exists(Import)){
            d=Read(Import);d.Loose.InsertRange(0,new[]{Bin,Computer});
        }else{
            d=new Layout();Data=d;
            d.Loose.AddRange(new[]{Bin,Computer});
            Classify(Desktop());
            if(d.Boxes.Count==0)d.Boxes.Add(Make("我的应用"));
        }
        return d;
    }
    public static void SetDay(bool day){
        if(Art.Day==day&&Data.Day==day)return;
        Art.SetDay(day);Data.Day=day;
        foreach(var w in windows)w.Restyle();
        if(meter!=null)meter.Restyle();
        Changed();
    }
    internal static void SetRendering(bool lightweight){
        var desired=lightweight?RenderMode.SoftwareOnly:RenderMode.Default;
        if(System.Windows.Media.RenderOptions.ProcessRenderMode!=desired)
            System.Windows.Media.RenderOptions.ProcessRenderMode=desired;
        if(Data.Lightweight==lightweight)return;
        Data.Lightweight=lightweight;
        foreach(var w in windows)w.Build();
    }
    public static void Changed(){
        dirty=true;
        if(!Testing&&!Closing){
            Soon();SyncAccent();
            SyncBlankInput();
            if(Actions!=null&&Data.Dbl&&Data.DblScope==FramesOnly&&Actions.DoubleClickActive!=NeedsDesktopInput())SyncDoubleClick();
        }
    }
    public static void Snapshot(){
        EndFileHistory();
        SaveSnapshot();
    }
    static void SaveSnapshot(){
        if(Data==null)return;
        FlushHistoryChanges();
        if(undo.Count>=18)undo.RemoveAt(0);
        undo.Add(Encode(Data));
    }
    public static void Undo(){
        if(!HasUndo)return;
        EndFileHistory();
        FlushHistoryChanges();
        using(var ms=new MemoryStream(undo.Last())){
            Layout d=Read(ms);undo.RemoveAt(undo.Count-1);Install(d);
        }
    }
    public static void Export(string file){
        using(var f=new FileStream(file,FileMode.Create,FileAccess.Write,FileShare.None))Serializer.Serialize(f,Data);
    }
    public static string Backup(string reason){
        Directory.CreateDirectory(BackupFolder);
        string stamp=DateTime.Now.ToString("yyyy-MM-dd  HH-mm-ss-fff")+"  "+reason;
        var path=Path.Combine(BackupFolder,stamp+".xml");
        for(int i=2;File.Exists(path);i++)path=Path.Combine(BackupFolder,stamp+" ("+i+").xml");
        using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))Serializer.Serialize(f,Data);
        return path;
    }
    static void Install(Layout d){
        foreach(var b in Data.Boxes)if(b.Map)Unwatch(b);
        d.Hotkey=Data.Hotkey;d.Dbl=Data.Dbl;d.DblScope=Data.DblScope;d.Lightweight=Data.Lightweight;d.Day=Data.Day;
        Data=d;Reconcile();Refresh();Save();
    }
    public static bool Restore(string path){
        var original=Data;
        Layout next;
        try{next=path==null?Initial():Read(path);}finally{Data=original;}
        if(!Ask("将应用 "+next.Boxes.Count+" 个整理框的布局，并先备份当前布局。系统文件不会移动。","还原布局","确认还原"))return false;
        // Importing a layout never silently opts the user into performance sampling.
        if(next.Monitor!=null)next.Monitor.PreservePause(Data.Monitor);
        Backup("还原前");Snapshot();Install(next);Reveal();return true;
    }
    internal static void SaveCurrent(){
        Export(Config+".tmp");
        if(File.Exists(Config))File.Replace(Config+".tmp",Config,Config+".bak");else File.Move(Config+".tmp",Config);
    }
    static void Save(){
        if(Testing||!dirty)return;
        try{
            SaveCurrent();
            dirty=saveWarned=false;saveAfter=DateTime.MinValue;
        }catch(Exception e){
            saveAfter=DateTime.UtcNow.AddSeconds(4);
            if(Closing)Warn("退出时无法保存最新布局。"+e.Message);
            else if(!saveWarned){saveWarned=true;Notify("布局暂时无法保存，将自动重试。"+e.Message);}
        }
    }
    public static void Open(string p){
        if(Testing)return;
        try{
            if(Special(p))Process.Start("explorer.exe",p);
            else if(Local(p)){
                Process.Start(new ProcessStartInfo(p){UseShellExecute=true});
                if(Data.Boxes.Any(b=>b.Recent||b.Frequent)){Activity.Record(p);Post(RefreshActivity);}
            }
        }catch(Exception ex){Warn("无法打开该项目。"+ex.Message);}
    }
    static void ShowFrames(){
        if(!Testing&&NativeLayer.Recheck==null)NativeLayer.Recheck=RepairLayers;
        if(Hidden||Testing)return;
        foreach(var w in windows)if(!w.IsVisible)w.Show();
        ApplyMeter();Order();Activity.Tick();Soon();
        if(Data.Managed)NativeLayer.CoverIcons();else NativeLayer.RestoreIcons();
        SyncBlankInput();
    }
    static void Order(){
        if(!Testing)NativeLayer.ObserveDesktop(LiveSourcesAllowed&&
            (windows.Any(f=>f.IsVisible)||meter!=null&&meter.IsVisible));
        NativeLayer.Arrange(LayerHandles());
        if(Data.Managed)
            NativeLayer.LowerIcons(windows.Where(f=>f.Model==null&&f.IsVisible).Select(f=>f.Hwnd));
    }
    static void RepairLayers(){
        if(!Testing&&!Closing&&LiveSourcesAllowed&&Dragging==null)Order();
    }
    public static void Redraw(Box b){
        var frame=windows.FirstOrDefault(w=>w.Model==b);
        if(frame!=null){frame.Build();if(b!=null)ReflowDesktop();}
    }
    public static void Refresh(bool clear=false){
        if(clear){ShellIcons.Clear();Catalog.Reset();}
        Normalize();SyncSources();
        foreach(var w in windows.ToList()){
            if(w.Model==null?!Data.Managed:!Data.Boxes.Contains(w.Model)){windows.Remove(w);w.Close();}
        }
        foreach(var b in Data.Boxes)if(!windows.Any(w=>w.Model==b))windows.Add(new Frame(b));
        foreach(var w in windows)if(w.Model!=null)w.Build();
        DesktopWindows();
        foreach(var w in windows)if(w.Model==null)w.Build();
        ShowFrames();Changed();Hub.GroupsChanged();
    }
    public static void DropAt(string[] items,Box target,string hit,bool after){
        if(items==null||items.Length==0||(target!=null&&!Data.Boxes.Contains(target)))return;
        if(target!=null&&!target.Regular){Place(items,target);return;}
        var list=target==null?Data.Loose:target.Items;
        bool sorted=target==null?Data.DesktopSort!=0:target.Sort!=0||target.Dates;
        bool manual=sorted&&items.All(p=>list.Contains(p,Compare));
        if(manual){
            if(!Ask("当前列表已排序。要切回自由排列并调整顺序吗？","调整排列方式","自由排列"))return;
            var ordered=target==null?Catalog.OrderedLoose():Catalog.Ordered(target,list);
            SnapshotIcons();
            // Keep filtered-out files at their original indices.
            var show=new HashSet<string>(ordered,Compare);
            int pos=0;
            for(int i=0;i<list.Count;i++)if(show.Contains(list[i]))list[i]=ordered[pos++];
            if(target==null)Data.DesktopSort=0;
            else{target.Sort=0;target.Dates=false;}
        }
        int at=hit==null?-1:list.FindIndex(p=>Eq(p,hit));
        if(at>=0&&after)at++;
        Place(items,target,at,!manual,null,true);
    }
    public static void Place(IEnumerable<string> paths,Box target,int at=-1,bool remember=true,System.Drawing.Point? desktopPoint=null,bool dropped=false){
        if(target!=null&&!Data.Boxes.Contains(target))return;
        var selected=paths.Where(p=>Special(p)||Local(p)).Distinct(Compare).ToList();
        if(selected.Count==0)return;
        if(target!=null&&target.Map){
            var valid=selected.Where(Local).ToArray();
            if(valid.Length>0)LocalFiles.CopyInto(valid,target.Source,AfterFile);
            return;
        }
        if(target!=null&&target.Frequent){
            foreach(var p in selected.Where(Local))Activity.Pin(p,true);
            RefreshActivity();return;
        }
        if(target!=null&&target.Recent)return;
        if(remember)SnapshotIcons(selected);
        DesktopStrip.Remember(Data);
        bool insertLeft=target==null&&at>=0;
        var to=target==null?Data.Loose:target.Items;
        string incoming=dropped&&target!=null?selected.FirstOrDefault(p=>!to.Contains(p,Compare)):null;
        var batch=new HashSet<string>(selected,Compare);
        if(at>=0)at-=to.Take(at).Count(batch.Contains);
        foreach(var group in Data.Regular.Select(b=>b.Items).Concat(new[]{Data.Loose}))group.RemoveAll(batch.Contains);
        if(at<0||at>to.Count)at=to.Count;
        to.InsertRange(at,selected);
        int beforeSpots=Data.Spots.Count,beforeGaps=Data.LeftGaps.Count;
        UpdateSpots(selected,target==null?desktopPoint:null,insertLeft);
        if(dropped&&target!=null&&!String.IsNullOrEmpty(target.Filter)&&selected.Any(p=>Catalog.Classify(p)!=target.Filter))
            target.Filter="";
        var receiving=incoming==null?null:windows.FirstOrDefault(w=>w.Model==target);
        if(receiving!=null)receiving.PrepareIncoming(selected,incoming);
        Refresh();
        if(receiving!=null)receiving.RevealIncoming(incoming);
        if(beforeSpots!=Data.Spots.Count||beforeGaps!=Data.LeftGaps.Count)Hub.Reload();
    }
    public static void Remove(Box box){
        if(box==null||!Data.Boxes.Contains(box))return;
        string title=box.Regular?"解散整理框":box.Map?"取消映射":"关闭列表";
        var detail=box.Regular?box.Items.Count>0?"框中的 "+box.Items.Count+" 个项目会排到桌面左侧，原文件保留在原位。":"这个整理框里还没有项目。":
            box.Map?"原文件夹和里面的内容都会保留。":"只关闭这个视图，原文件和本地记录都会保留。";
        if(!Ask("确定"+title+"“"+box.Caption+"”吗？\n"+detail,title,box.Regular?"解散":box.Map?"确认取消映射":"关闭列表")||!Data.Boxes.Contains(box))return;
        Snapshot();
        if(box.Regular)Data.Loose.AddRange(box.Items);
        Data.Boxes.Remove(box);Refresh();
    }
    public static bool Rename(Box box,string name){
        if(box==null||!Data.Boxes.Contains(box)||!Box.ValidTitle(name))return false;
        if(name.Trim()==box.Caption)return true;
        Snapshot();box.SetTitle(name);Redraw(box);Changed();Hub.Reload();
        return true;
    }
    public static string SuggestedName(){
        var used=new HashSet<string>(Data.Boxes.Select(b=>b.Caption),Compare);
        const string basis="新建整理框";
        if(!used.Contains(basis))return basis;
        for(int i=2;;i++)if(!used.Contains(basis+" "+i))return basis+" "+i;
    }
    public static void Add(){AddWith(null);}
    public static void AddWith(IEnumerable<string> paths){
        if(!RoomForBoxes())return;
        var b=Make(SuggestedName(),6,Data.Boxes.Count%Art.Colors.Length);
        if(!Editor.Show(b,true))return;
        AddConfirmed(b,paths);
    }
    internal static void AddConfirmed(Box b,IEnumerable<string> paths){
        if(b==null||Data.Boxes.Contains(b)||!Box.ValidTitle(b.Caption))return;
        if(!RoomForBoxes())return;
        Snapshot();
        if(paths!=null){
            var list=paths.Distinct(Compare).ToList();
            foreach(var items in Data.Regular.Select(x=>x.Items).Concat(new[]{Data.Loose}))items.RemoveAll(p=>list.Contains(p,Compare));
            b.Items.AddRange(list);
        }
        Data.Boxes.Add(b);Refresh();Reveal();
    }
    public static void Search(){
        string p=Finder.Search(Searchable().ToArray());if(!String.IsNullOrEmpty(p))Open(p);
    }
    // Returning from wallpaper-only restores the previous desktop. Explicit
    // "show frames" always chooses Vesperfold, including from the native desktop.
    static bool returnToSystem,hiddenByGesture;
    internal static bool WallpaperActive {get{return clean;}}
    public static void WallpaperOnly(){SwitchWallpaper(false);}
    static void SwitchWallpaper(bool gesture){
        if(clean){SetDesktop(returnToSystem,false,false);return;}
        returnToSystem=Hidden;
        SetDesktop(true,true,gesture);
    }
    static void SetDesktop(bool hidden,bool wallpaper,bool gesture){
        EndPasteTargets();
        Hidden=hidden;clean=wallpaper;hiddenByGesture=wallpaper&&gesture;
        if(!clean)returnToSystem=false;
        SyncDoubleClick();hideAttempts=0;Hub.DesktopChanged();
        if(!Hidden){ShowFrames();return;}
        if(!Testing)NativeLayer.ObserveDesktop(false);
        ApplyMeter();Activity.Tick();
        if(!Testing){
            if(clean)NativeLayer.CoverIcons();
            else NativeLayer.RestoreIcons();
        }
        foreach(var w in windows)w.HideOnDesktop();
        if(clean)Soon();
    }
    public static void Reveal(){if(Hidden)SetDesktop(false,false,false);}
    public static void Toggle(){SetDesktop(!Hidden,false,false);}
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool Startup {
        get{return Registry.GetValue(@"HKEY_CURRENT_USER\"+RunKey,"Vesperfold",null)!=null;}
        set{
            if(Testing)return;
            using(var k=Registry.CurrentUser.CreateSubKey(RunKey)){
                if(value)k.SetValue("Vesperfold","\""+Forms.Application.ExecutablePath+"\"");
                else k.DeleteValue("Vesperfold",false);
            }
        }
    }
    public static void FoldAll(bool folded){Snapshot();foreach(var b in Data.Boxes)b.Fold=folded;Refresh();}
    static void TrayDoubleClick(object sender,Forms.MouseEventArgs e){
        if(e.Button!=Forms.MouseButtons.Left||Closing)return;
        Post(()=>{if(!Closing)Guard(()=>Hub.Open(0));});
    }
    static void Tray(){
        tray=new Forms.NotifyIcon{Icon=System.Drawing.Icon.ExtractAssociatedIcon(Forms.Application.ExecutablePath),Text="Vesperfold  ·  双击打开主页 · 右键显示菜单",Visible=true};
        tray.MouseDoubleClick+=TrayDoubleClick;
        var m=new Forms.ContextMenuStrip{ShowImageMargin=false,ShowCheckMargin=true,Font=new System.Drawing.Font("Microsoft YaHei UI",9.5f)};
        Func<string,Action,Forms.ToolStripMenuItem> add=(name,action)=>{
            var i=new Forms.ToolStripMenuItem(name);
            i.Click+=delegate{Post(()=>Guard(action));};m.Items.Add(i);return i;
        };
        var hub=add("Vesperfold  ·  整理中心",()=>Hub.Open(0));
        hub.Font=new System.Drawing.Font(m.Font,System.Drawing.FontStyle.Bold);
        add("一键整理…",()=>Hub.Open(1));
        var finder=add("搜索桌面和本机",Search);
        m.Items.Add(new Forms.ToolStripSeparator());
        add("新建整理框…",Add);
        add("映射文件夹…",()=>MapFolder());
        var freq=add("常用项目",()=>ToggleLive(false));
        var recent=add("最近文档",()=>ToggleLive(true));
        var system=add("系统监控…",MeterPanel.Open);
        add("刷新文件和图标",AfterFile);
        m.Items.Add(new Forms.ToolStripSeparator());
        add("全部收起",()=>FoldAll(true));add("全部展开",()=>FoldAll(false));
        var quiet=add("只看壁纸",WallpaperOnly);
        var dbl=add("双击隐藏图标",()=>SetDoubleClick(!Data.Dbl,Data.DblScope));
        var toggle=add("显示或隐藏整理框",Toggle);
        m.Items.Add(new Forms.ToolStripSeparator());
        var revert=add("撤销上次布局调整",Undo);
        add("备份与还原…",()=>Hub.Open(2));
        add("设置…",()=>Hub.Open(3));
        add("退出 Vesperfold",Exit);
        m.Opening+=delegate{
            system.Checked=Data.Monitor.Enabled;
            system.Text=!Data.Monitor.Enabled?"系统监控…":Hidden?"系统监控 · 已隐藏…":Data.Monitor.Fold?"系统监控 · 已收起…":"系统监控…";
            quiet.Text=clean?"恢复桌面图标":"只看壁纸";quiet.Checked=clean;
            dbl.Checked=Data.Dbl;
            toggle.Text=Hidden?"显示整理框":"隐藏整理框，恢复系统图标";
            freq.Checked=Data.Boxes.Any(b=>b.Frequent);recent.Checked=Data.Boxes.Any(b=>b.Recent);
            finder.ShortcutKeyDisplayString=Actions!=null&&Actions.HotkeyActive?Data.Hotkey:"";revert.Enabled=HasUndo;
        };
        TraySkin.Apply(m);
        tray.ContextMenuStrip=m;
    }
    static void Exit(){
        if(Closing)return;
        if(LocalFiles.Copying){Notify("文件仍在复制。请等待复制完成，再退出 Vesperfold。");return;}
        Closing=true;
        NativeLayer.RestoreIcons();Save();if(tray!=null)tray.Visible=false;
        Application.Current.Shutdown();
    }
    // Idle maintenance and event coalescing share a single, normally slow timer.
    // No recurring timer is needed on a hidden desktop or during a session lock.
    static DispatcherTimer maintenance;
    static DateTime due=DateTime.MaxValue;
    static void Schedule(int ms){
        if(maintenance==null||Closing||Testing)return;
        var when=DateTime.UtcNow.AddMilliseconds(ms);
        if(maintenance.IsEnabled&&due<=when)return;
        due=when;maintenance.Stop();maintenance.Interval=TimeSpan.FromMilliseconds(ms);maintenance.Start();
    }
    internal static void Soon(){Schedule(550);}
    static void Maintain(object sender,EventArgs args){
        maintenance.Stop();due=DateTime.MaxValue;
        if(Closing)return;
        Frame.CheckCutOwnership();
        if(sessionRetries!=0&&!sleeping){
            lockedSession=InitiallyLocked();
            if(!lockedSession)RefreshUsage();
            if(sessionRetries!=0)Schedule(1500);
        }
        if(Busy){Soon();return;}
        if(DateTime.Now>=rescan){rescan=DateTime.MaxValue;Reconcile();Refresh(true);}
        if(rescan!=DateTime.MaxValue)Soon();
        if(LiveSourcesAllowed){
            if(NativeLayer.OrderDue)Order();
            if(Data.Monitor.Enabled&&!Data.Monitor.Fold)SyncSampling();
            if(Data.Managed){
                if(NativeLayer.CoverIcons())hideAttempts=0;
                else if(++hideAttempts==2)Notify("系统桌面图标仍然可见，可在设置中关闭桌面图标接管。");
            }
            SourceTick();
        }else if(clean&&!sleeping&&!lockedSession){
            if(NativeLayer.CoverIcons())hideAttempts=0;
            else if(++hideAttempts==2)Notify("系统图标暂时无法隐藏。可在托盘选择“恢复桌面图标”返回原来的桌面。");
        }
        if(dirty&&DateTime.UtcNow>=saveAfter)Save();
        if(dirty||(!sleeping&&!lockedSession&&(!Hidden||clean)))Schedule(3200);
    }
    static void Watch(){
        foreach(var dir in Dirs.Distinct(Compare)){
            if(!Directory.Exists(dir))continue;
            try{
                var w=new FileSystemWatcher(dir){NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.Attributes};
                FileSystemEventHandler changed=(sender,e)=>Post(()=>{rescan=DateTime.Now.AddMilliseconds(500);Soon();});
                w.Created+=changed;w.Deleted+=changed;w.Changed+=changed;
                w.Error+=delegate{Post(()=>{rescan=DateTime.Now;Soon();});};
                w.Renamed+=(sender,e)=>Post(()=>{Renamed(e.OldFullPath,e.FullPath);rescan=DateTime.Now.AddMilliseconds(500);Soon();});
                w.EnableRaisingEvents=true;watchers.Add(w);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        SystemEvents.DisplaySettingsChanged+=delegate{Post(()=>Refresh());};
        maintenance=new DispatcherTimer(DispatcherPriority.Background);
        maintenance.Tick+=Maintain;Soon();
    }
    static Dictionary<string,Action> commands=new Dictionary<string,Action>{
        {"--toggle",Toggle},{"--wallpaper",WallpaperOnly},{"--exit",Exit},{"--new",Add},{"--search",Search},
        {"--double-click-desktop",()=>SetDoubleClick(true,DesktopOnly)},
        {"--double-click-frames",()=>SetDoubleClick(true,FramesOnly)},
        {"--double-click-both",()=>SetDoubleClick(true,Either)},
        {"--disable-double-click",()=>SetDoubleClick(false,Data.DblScope)},
        {"--monitor",MeterPanel.Open},{"--enable-monitor",EnableMonitor},{"--pause-monitor",PauseMonitor},
        {"--disable-monitor",()=>{if(Data.Monitor.Enabled)ModifyMonitor(o=>o.Enabled=false);}},
        {"--organize",()=>Hub.Open(1)},{"--settings",()=>Hub.Open(3)},{"--home",()=>Hub.Open(0)}};
    static List<EventWaitHandle> signals=new List<EventWaitHandle>();
    static string SignalName(string key){return @"Local\Vesperfold3-"+key.Substring(2);}
    static void Setup(){
        foreach(var cmd in commands){
            var evt=new EventWaitHandle(false,EventResetMode.AutoReset,SignalName(cmd.Key));signals.Add(evt);
            ThreadPool.RegisterWaitForSingleObject(evt,(o,t)=>Post(()=>Guard(cmd.Value)),null,-1,false);
        }
        Actions=new DesktopActions(BlankDoubleClick,()=>{if(!Busy&&!Closing)Guard(Search);}){BlankTarget=DesktopTarget};
        ComponentDispatcher.EnterThreadModal+=ModalInputChanged;
        ComponentDispatcher.LeaveThreadModal+=ModalInputChanged;
        StartVisuals();SyncDoubleClick();
        if(!Actions.SetHotkey(Data.Hotkey))Notify(Actions.HotkeyError);
        if(MapEntry.Enabled)try{EnableMapping(true);}catch(Exception e){Notify(e.Message);}
        Activity.RecentChanged+=RefreshActivity;
        Watch();
    }
    [STAThread] static void Main(string[] args){
        Testing=args.Contains("--test");
        bool requestedMap=args.Length>0&&Eq(args[0],"--map");
        var folder=requestedMap?MapEntry.Parse(args):null;
        if(requestedMap&&!Testing&&(!MapEntry.Enabled||folder==null)){
            Warn("请在偏好设置中启用文件夹右键映射，并选择可用的本地文件夹。");return;
        }
        var cmd=args.FirstOrDefault(commands.ContainsKey);
        bool first;
        // Keep the previous release's mutex to avoid two programs managing shell icons at once.
        using(var mutex=new Mutex(true,Testing?"VesperfoldFramesTests":"QingGeDesktop_1",out first)){
            if(!first){
                if(Testing){Environment.ExitCode=10;return;}
                if(requestedMap){
                    if(!MapEntry.Send(folder))Warn("未能将文件夹交给整理中心，请在程序中选择映射文件夹。");
                    return;
                }
                EventWaitHandle evt;
                if(EventWaitHandle.TryOpenExisting(SignalName(cmd??"--home"),out evt))using(evt){evt.Set();}
                else MessageBox.Show("Vesperfold 已启动，请用托盘菜单打开整理中心。","Vesperfold");
                return;
            }
            if(cmd=="--exit"||cmd=="--disable-monitor")return;
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            ui=app.Dispatcher;
            try{
                using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))Scale=g.DpiX/96.0;
                Directory.CreateDirectory(Home);
                if(!Testing)NativeLayer.RecoverIcons();
                try{Data=File.Exists(Config)?Read(Config):Initial();}
                catch(Exception){
                    if(Testing||!File.Exists(Config+".bak"))throw;
                    Data=Read(Config+".bak");
                    File.Copy(Config,Config+"."+DateTime.Now.Ticks+".invalid");
                    Warn("布局文件无法读取，已保留损坏的文件，并从上一份备份恢复。");
                }
                Art.SetDay(Data.Day);SetRendering(Data.Lightweight);
                Reconcile();
                if(Testing){SelfTest.Run(windows);return;}
                if(cmd=="--pause-monitor"){Data.Monitor.Enabled=true;Data.Monitor.Fold=true;cmd=null;}
                if(cmd!=null&&(cmd.StartsWith("--double-click-",StringComparison.Ordinal)||cmd=="--disable-double-click")){
                    commands[cmd]();cmd=null;
                }
                Tray();Setup();
                if(cmd=="--wallpaper"){WallpaperOnly();cmd=null;}
                Refresh();
                if(requestedMap)Post(()=>Guard(()=>ConfirmMap(folder)));
                app.SessionEnding+=delegate{NativeLayer.RestoreIcons();Save();};
                if(cmd!=null&&cmd!="--toggle")Post(()=>Guard(commands[cmd]));
                app.Run();
            }catch(Exception err){
                if(Testing){File.WriteAllText(Path.Combine(Home,"test-error.txt"),err.ToString());Environment.ExitCode=1;return;}
                NativeLayer.RestoreIcons();
                File.WriteAllText(Path.Combine(Home,"error.txt"),err.ToString());
                Warn("Vesperfold 已停止并尝试恢复系统桌面图标。"+err.Message);
            }finally{
                Closing=true;
                NativeLayer.ObserveDesktop(false);NativeLayer.Recheck=null;
                if(!Testing)NativeLayer.RestoreIcons();
                if(maintenance!=null)maintenance.Stop();
                StopVisuals();Activity.Shutdown();
                foreach(var w in watchers)w.Dispose();
                foreach(var w in maps.Values)w.Dispose();
                foreach(var e in signals)e.Dispose();
                ComponentDispatcher.EnterThreadModal-=ModalInputChanged;
                ComponentDispatcher.LeaveThreadModal-=ModalInputChanged;
                EndPasteTargets();
                Frame.ForgetCut();
                if(Actions!=null)Actions.Dispose();
                if(mapping!=null)mapping.Dispose();
                if(tray!=null)tray.Dispose();
            }
        }
    }
}
