using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using System.Threading.Tasks;
using System.Threading;
using Forms=System.Windows.Forms;

internal static class Catalog {
    [System.Runtime.InteropServices.DllImport("shlwapi.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,ExactSpelling=true)]
    static extern int StrCmpLogicalW(string a,string b);
    static readonly IComparer<string> WindowsNames=Comparer<string>.Create(StrCmpLogicalW);
    public static readonly string[] Categories={"文件夹","应用","游戏","文档","图片","影音","压缩包","网页","其他"};
    public static readonly int[] Symbols={3,6,1,9,10,2,11,4,6};
    public static readonly string[] SortNames={"自由排列","名称","文件类型","修改时间","大小"};
    static readonly Dictionary<string,string> types=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    static readonly string[][] groups={
        new string[0],
        new[]{".exe",".lnk",".msc",".msi",".appref-ms",".bat",".cmd",".ps1",".com"},
        new string[0],
        new[]{".txt",".xls",".xlsx",".xlsm",".ppt",".pptx",".pdf",".doc",".docx",".md",".csv",".wps",".rtf",".epub",".log",".odt",".json"},
        new[]{".jpg",".jpeg",".webp",".png",".bmp",".psd",".ai",".svg",".gif",".tif",".tiff",".ico",".heic",".avif"},
        new[]{".mp3",".flac",".wav",".m4a",".mp4",".mkv",".wmv",".avi",".mov",".webm",".aac",".ogg",".wma",".rmvb",".flv"},
        new[]{".zip",".rar",".gz",".7z",".tar",".cab",".bz2",".xz",".iso"},
        new[]{".url",".htm",".html",".website",".webloc"}};
    public static void Reset(){types.Clear();}
    public static string Classify(string path){
        if(Desk.Special(path))return Categories[0];
        string type;
        if(types.TryGetValue(path,out type))return type;
        int idx=8;
        try{
            if(Directory.Exists(path))idx=0;
            else {
                string ext=Path.GetExtension(path).ToLowerInvariant();
                for(int i=1;i<groups.Length;i++)if(groups[i].Contains(ext)){idx=i;break;}
                if(ext==".lnk"){
                    var target=ShellIcons.Target(path);
                    if(!String.IsNullOrEmpty(target)&&Directory.Exists(target))idx=0;
                } else if(ext==".url"&&new FileInfo(path).Length<65536){
                    using(var r=new StreamReader(path,true)){
                        for(int i=0;i<24&&!r.EndOfStream;i++)if((r.ReadLine()??"").StartsWith("URL=steam:",StringComparison.OrdinalIgnoreCase)){idx=2;break;}
                    }
                }
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        if(types.Count>=12000)types.Clear();
        return types[path]=Categories[idx];
    }
    public static string DirectoryOf(string p){
        if(!Desk.Local(p))return null;
        if(Directory.Exists(p))return p;
        string q=ShellIcons.Target(p);
        return !String.IsNullOrEmpty(q)&&Directory.Exists(q)?q:null;
    }
    public static DateTime Time(Box b,string path){
        if(b!=null&&(b.Recent||b.Frequent))return Activity.LastUsed(path);
        try{return Desk.Special(path)?DateTime.MinValue:File.GetLastWriteTime(path);}catch{return DateTime.MinValue;}
    }
    public static long Bytes(string p){
        try{return Desk.Special(p)?-1L:new FileInfo(p).Length;}catch{return -1;}
    }
    public static string Period(DateTime d){
        if(d>=DateTime.Today)return "今天";
        if(d>=DateTime.Today.AddDays(-6))return "过去 7 天";
        if(d>=DateTime.Today.AddDays(-29))return "过去 30 天";
        return "更早";
    }
    public static List<string> OrderedLoose(){
        var d=Desk.Data;
        if(d.DesktopSort==0)return d.Loose.ToList();
        var view=new Box{Sort=d.DesktopSort,Desc=d.DesktopDesc};
        return d.Loose.Where(Desk.Special).Concat(Ordered(view,d.Loose.Where(p=>!Desk.Special(p)))).ToList();
    }
    public static List<string> Ordered(Box b,IEnumerable<string> paths){
        IEnumerable<string> items=paths;
        if(b==null)return items.ToList();
        if(!String.IsNullOrEmpty(b.Filter))items=items.Where(p=>Classify(p)==b.Filter);
        switch(b.Sort){
            case 1:items=items.OrderBy(Desk.Display,WindowsNames).ThenBy(Desk.Label,WindowsNames);break;
            case 2:items=items.OrderBy(Classify).ThenBy(p=>Path.GetExtension(p)).ThenBy(Desk.Display,WindowsNames);break;
            case 3:items=items.OrderBy(p=>Time(b,p));break;
            case 4:items=items.OrderBy(Bytes);break;
        }
        if(b.Desc&&b.Sort!=0)items=items.Reverse();
        if(b.Dates)items=items.OrderBy(p=>PeriodRank(Time(b,p)));
        if(b.Frequent&&!b.Dates)items=items.OrderByDescending(Activity.Pinned);
        return items.ToList();
    }
    static int PeriodRank(DateTime d){return d>=DateTime.Today?0:d>=DateTime.Today.AddDays(-6)?1:d>=DateTime.Today.AddDays(-29)?2:3;}
}
internal static partial class Desk {
    static readonly Dictionary<Box,FileSystemWatcher> maps=new Dictionary<Box,FileSystemWatcher>();
    public static void Unwatch(Box b){
        FileSystemWatcher old;
        if(maps.TryGetValue(b,out old)){maps.Remove(b);old.Dispose();}
        b.Rev++;b.Loading=false;
    }
    static void SyncSources(){
        foreach(var b in maps.Keys.ToArray())if(!Data.Boxes.Contains(b))Unwatch(b);
        foreach(var b in Data.Boxes){
            if(b.Map&&b.Rev==0&&!b.Loading&&(Testing||LiveSourceVisible(b)))Reload(b);
            if(b.Frequent||b.Recent)b.Live=Activity.Get(b);
        }
    }
    static void SourceTick(){
        Activity.Tick();
        var now=DateTime.Now;
        foreach(var b in Data.Boxes){
            if(!b.Map||b.Loading||!LiveSourceVisible(b))continue;
            if(b.Rev==0||now>=b.Reload)Reload(b);
            else if(b.Reload!=DateTime.MaxValue&&(b.Reload-now).TotalMilliseconds<550)Soon();
        }
    }
    public static void RefreshActivity(){
        if(Closing)return;
        foreach(var b in Data.Boxes.Where(z=>z.Recent||z.Frequent)){
            b.Live=Activity.Get(b);Redraw(b);Hub.UpdateCount(b);
        }
    }
    public static string[] Listing(string source){
        if(!Local(source)||!Directory.Exists(source))throw new DirectoryNotFoundException("请重新选择本地文件夹");
        var dir=new DirectoryInfo(source);
        return dir.EnumerateFileSystemInfos().Where(p=>(p.Attributes&(FileAttributes.Hidden|FileAttributes.System))==0)
            .OrderByDescending(p=>(p.Attributes&FileAttributes.Directory)!=0).ThenBy(p=>p.Name,StringComparer.CurrentCultureIgnoreCase)
            .Select(p=>p.FullName).ToArray();
    }
    static void ArmWatcher(Box b){
        if(Testing||maps.ContainsKey(b))return;
        FileSystemWatcher w=null;
        try{
            w=new FileSystemWatcher(b.Source){NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.LastWrite|NotifyFilters.Size|NotifyFilters.Attributes};
            Action mark=()=>{
                FileSystemWatcher current;
                if(maps.TryGetValue(b,out current)&&current==w){
                    b.Reload=DateTime.Now.AddMilliseconds(400);
                    if(LiveSourceVisible(b))Soon();
                }
            };
            int queued=0;
            Action refresh=()=>{
                if(Interlocked.Exchange(ref queued,1)!=0)return;
                Post(delegate{Interlocked.Exchange(ref queued,0);mark();});
            };
            FileSystemEventHandler update=(s,e)=>refresh();
            w.Created+=update;w.Changed+=update;w.Deleted+=update;
            w.Renamed+=(s,e)=>Post(()=>{if(maps.ContainsKey(b)&&maps[b]==w){Renamed(e.OldFullPath,e.FullPath);mark();}});
            w.Error+=(s,e)=>Post(()=>{if(maps.ContainsKey(b)&&maps[b]==w){Unwatch(b);b.Reload=DateTime.Now;Soon();}});
            w.EnableRaisingEvents=true;maps.Add(b,w);
        }catch(Exception){if(w!=null)w.Dispose();b.Reload=DateTime.Now.AddSeconds(12);}
    }
    public static void Reload(Box b){
        if(!b.Map)return;
        int rev=++b.Rev;
        b.Loading=true;b.Reload=DateTime.MaxValue;b.Error="";
        var source=b.Source;
        // Subscribe before listing, so a change during enumeration stays queued.
        ArmWatcher(b);
        Action<string[],string> finish=(items,error)=>{
            if(b.Rev!=rev||!Data.Boxes.Contains(b)||Closing)return;
            b.Live=items.ToList();b.Loading=false;b.Error=error;
            if(error.Length!=0){Unwatch(b);b.Reload=DateTime.Now.AddSeconds(12);}
            else if(b.Reload!=DateTime.MaxValue)Soon();
            Catalog.Reset();Redraw(b);Hub.UpdateCount(b);
        };
        if(Testing){try{finish(Listing(source),"");}catch(Exception){finish(new string[0],"暂时无法读取文件夹");}return;}
        Task.Run(delegate{
            try{var items=Listing(source);Post(()=>finish(items,""));}
            catch(Exception){Post(()=>finish(new string[0],"文件夹不可用，点此重新选择"));}
        });
    }
    public static void AfterFile(){
        FlushHistoryChanges();
        Reconcile();Refresh(true);foreach(var box in Data.Boxes.Where(q=>q.Map)){
            if(Testing||LiveSourceVisible(box))Reload(box);
            else box.Reload=DateTime.Now;
        }
    }
    static bool Rewrite(Layout d,string before,string after){
        DesktopStrip.Remember(d);
        bool changed=false;
        foreach(var items in d.Regular.Select(b=>b.Items).Concat(new[]{d.Loose})){
            for(int i=items.Count-1;i>=0;i--){
                var v=items[i];if(!Eq(v,before)&&!v.StartsWith(before+"\\",StringComparison.OrdinalIgnoreCase))continue;
                if(after==null)items.RemoveAt(i);
                else items[i]=after+v.Substring(before.Length);
                changed=true;
            }
        }
        for(int i=d.Spots.Count-1;i>=0;i--){
            var spot=d.Spots[i];
            if(spot==null||String.IsNullOrEmpty(spot.File))continue;
            if(!Eq(spot.File,before)&&!spot.File.StartsWith(before+"\\",StringComparison.OrdinalIgnoreCase))continue;
            if(after==null)d.Spots.RemoveAt(i);else spot.File=after+spot.File.Substring(before.Length);
            changed=true;
        }
        // A rename only changes the string in its existing slot. A deletion
        // leaves a vacancy, including in old layouts held by Undo.
        if(after!=null)d.PreviousLeft=null;
        DesktopStrip.Sync(d);
        if(after!=null)foreach(var b in d.Boxes.Where(z=>z.Map).ToArray()){
            if(Eq(b.Source,before)||b.Source.StartsWith(before+"\\",StringComparison.OrdinalIgnoreCase)){
                if(d==Data)Unwatch(b);
                b.Source=after+b.Source.Substring(before.Length);changed=true;
                if(d==Data)Reload(b);
            }
        }
        return changed;
    }
    public static void Renamed(string before,string after){
        if(String.IsNullOrEmpty(before)||before==after)return;
        Frame.CutPathChanged(before);
        Rewrite(Data,before,after);
        if(after==null||!Eq(Path.GetDirectoryName(before),Path.GetDirectoryName(after)))
            EndFileHistory();
        if(undo.Count>0||future.Count>0){
            // Batch rename notifications. A large paste or delete must not
            // deserialize every layout snapshot once per selected item.
            historyChanges.Add(new KeyValuePair<string,string>(before,after));
            if(historyChanges.Count==1&&!Testing)Post(FlushHistoryChanges);
        }
        Activity.Renamed(before,after);Catalog.Reset();Changed();
    }
    static readonly List<KeyValuePair<string,string>> historyChanges=new List<KeyValuePair<string,string>>();
    static byte[] UpdateImage(byte[] bytes){
        using(var ms=new MemoryStream(bytes)){
            var previous=Read(ms);
            bool changed=false;
            foreach(var move in historyChanges)changed|=Rewrite(previous,move.Key,move.Value);
            return changed?Encode(previous):bytes;
        }
    }
    static void FlushHistoryChanges(){
        if(historyChanges.Count==0)return;
        for(int i=0;i<undo.Count;i++){
            var old=undo[i];
            undo[i]=UpdateImage(old);
            if(old!=undo[i])ReplacedImage(old,undo[i]);
        }
        foreach(var action in future)if(action.Image!=null)action.Image=UpdateImage(action.Image);
        historyChanges.Clear();
    }
    public static string ChoosePath(){
        using(var picker=new Forms.FolderBrowserDialog{Description="选择需要显示在桌面上的本地文件夹",ShowNewFolderButton=true}){
            return picker.ShowDialog()==Forms.DialogResult.OK?picker.SelectedPath:null;
        }
    }
    internal static bool RoomForBoxes(int requested=1){
        int free=MaxBoxes-Data.Boxes.Count;
        if(requested<=free)return true;
        Warn("每个布局最多容纳 "+MaxBoxes+" 个整理框。当前已有 "+Data.Boxes.Count+" 个，本次需要新增 "+requested+
            " 个。请先合并或移除至少 "+(requested-free)+" 个整理框后重试。当前布局未更改。");
        return false;
    }
    public static void MapFolder(string path=null,Box current=null){
        if(path==null){
            if(current==null&&!RoomForBoxes())return;
            path=ChoosePath();
        }
        if(String.IsNullOrWhiteSpace(path))return;
        // The folder picker pumps messages. A second command may have used the last slot.
        if(current==null&&!RoomForBoxes())return;
        if(current!=null&&!Data.Boxes.Contains(current))return;
        if(!Local(path)||!Directory.Exists(path)){Warn("请选用可访问的本地目录。");return;}
        string canon=new DirectoryInfo(path).FullName;
        if(canon.Length>3)canon=canon.TrimEnd('\\');
        var duplicate=Data.Boxes.FirstOrDefault(z=>z.Map&&z!=current&&Eq(z.Source,canon));
        if(duplicate!=null){Warn("该目录已显示在“"+duplicate.Caption+"”中。");return;}
        Snapshot();
        var b=current??Make(new DirectoryInfo(canon).Name,3,3);
        if(current!=null)Unwatch(b);
        b.Kind="map";b.Source=canon;b.Rev=0;if(current==null){b.List=true;Data.Boxes.Add(b);}
        Refresh();Reveal();
    }
    public static void ToggleLive(bool recent){
        var existing=Data.Boxes.FirstOrDefault(b=>recent?b.Recent:b.Frequent);
        if(existing!=null){Remove(existing);return;}
        if(!RoomForBoxes())return;
        Snapshot();
        Box box=Make(recent?"最近文档":"常用项目",recent?8:7,recent?4:5);
        box.List=true;box.Kind=recent?"recent":"freq";box.Dates=recent;
        Data.Boxes.Add(box);Refresh();Reveal();
    }
    public static Box Make(string title,int icon=6,int tint=0){
        var b=new Box{Name=title,Glyph=icon,Tint=tint,W=PX(262),H=PX(254)};
        FindSpace(b,Data.Boxes.ToList());
        return b;
    }
    // Search actual monitor work areas. Prefer free space nearest an outer edge.
    public static void FindSpace(Box b,List<Box> reserved){
        var slot=MonitorSlot();if(slot!=null)reserved=reserved.Concat(new[]{slot}).ToList();
        var screens=Forms.Screen.AllScreens.OrderByDescending(s=>s.Primary);
        long best=Int64.MaxValue;
        foreach(var monitor in screens){
            var a=monitor.WorkingArea;
            int w=Math.Min(a.Width,b.W),h=b.Fold?PX(36):Math.Min(a.Height,b.H),gap=PX(4);
            var xs=new HashSet<int>{a.Left+gap,a.Right-w-gap};
            var ys=new HashSet<int>{a.Top+gap,a.Bottom-h-gap};
            foreach(var z in reserved){
                xs.Add(z.X);xs.Add(z.X-w-gap);xs.Add(z.X+z.W+gap);
                ys.Add(z.Y);ys.Add(z.Y+(z.Fold?PX(36):z.H)+gap);ys.Add(z.Y-h-gap);
            }
            int reserve=monitor.Primary&&Data.Managed?PX(Frame.LeftWidth(Dip(a.Height))+9):0;
            if(reserve>0)xs.Add(a.Left+reserve+gap);
            var occupied=reserved.Select(z=>new System.Drawing.Rectangle(z.X,z.Y,z.W,z.Fold?PX(36):z.H)).ToList();
            if(reserve>0)occupied.Add(new System.Drawing.Rectangle(a.Left,a.Top,reserve,a.Height));
            foreach(int x in xs.Where(v=>v>=a.Left&&v+w<=a.Right))foreach(int y in ys.Where(v=>v>=a.Top&&v+h<=a.Bottom)){
                var bounds=new System.Drawing.Rectangle(x,y,w,h);
                long cost=Math.Min(x-a.Left,a.Right-x-w)*4+y-a.Top+(monitor.Primary?0:10000);
                foreach(var r in occupied){
                    var hit=System.Drawing.Rectangle.Intersect(bounds,r);
                    cost+=(long)hit.Width*hit.Height*50;
                }
                if(cost<best){best=cost;b.X=x;b.Y=y;}
            }
        }
    }
    public static void Tidy(){
        Snapshot();
        var fixedBoxes=Data.Boxes.Where(b=>b.ActiveLock).ToList();
        foreach(var b in Data.Boxes.Where(q=>!q.ActiveLock)){FindSpace(b,fixedBoxes);fixedBoxes.Add(b);}
        Refresh();
    }
    public static IEnumerable<string> Candidates(bool full){
        return (full?All():Data.Loose).Where(p=>!Special(p)&&IsDesktop(p)).Distinct(Compare);
    }
    public static IEnumerable<IGrouping<object,string>> Destinations(IEnumerable<string> paths){
        var ordered=Data.Regular.ToList();
        var custom=ordered.Where(Rules.Has).ToList();
        return paths.GroupBy(p=>{
            Box target=Rules.Match(p,custom);
            if(target!=null)return (object)target;
            string key=Catalog.Classify(p);
            return (object)ordered.FirstOrDefault(b=>b.Category==key&&!Rules.Has(b))??key;
        });
    }
    public static void Classify(IEnumerable<string> candidates){
        var paths=candidates.Where(p=>!Special(p)&&IsDesktop(p)).Distinct(Compare).ToList();
        if(paths.Count==0)return;
        ApplyGroups(Destinations(paths).ToArray());
    }
    static void ApplyGroups(IGrouping<object,string>[] groups){
        if(groups.Length==0)return;
        var targets=new List<KeyValuePair<Box,IEnumerable<string>>>();
        var selected=new HashSet<string>(Compare);
        HashSet<string> tracked=null;
        foreach(var group in groups){
            Box dst=group.Key as Box;
            if(dst==null){
                if(Data.Boxes.Count>=MaxBoxes){
                    // Incoming files normally already have a desktop slot. Keep their order,
                    // and retain references even if a caller supplied previously unseen paths.
                    if(tracked==null)tracked=new HashSet<string>(All(),Compare);
                    foreach(var path in group)if(tracked.Add(path))Data.Loose.Add(path);
                    continue;
                }
                string key=(string)group.Key;
                int i=Array.IndexOf(Catalog.Categories,key);
                dst=Make(key,Catalog.Symbols[i],Design.ColorFor(Catalog.Symbols[i]));
                dst.Category=key;dst.List=i==0||i==3;dst.Fold=Data.Boxes.Count>=5;
                if(dst.Fold)FindSpace(dst,Data.Boxes);
                Data.Boxes.Add(dst);
            }
            selected.UnionWith(group);
            targets.Add(new KeyValuePair<Box,IEnumerable<string>>(dst,group));
        }
        if(selected.Count==0)return;
        foreach(var list in Data.Regular.Select(z=>z.Items).Concat(new[]{Data.Loose}))list.RemoveAll(selected.Contains);
        foreach(var target in targets)target.Key.Items.AddRange(target.Value);
    }
    public static void Organize(bool full){
        // Commit exactly the plan that passed the capacity check. A partial manual
        // operation would contradict the preview, especially for an entire desktop.
        var groups=Destinations(Candidates(full)).ToArray();
        if(groups.Length==0||!RoomForBoxes(groups.Count(g=>!(g.Key is Box))))return;
        Backup("整理前");
        Snapshot();ApplyGroups(groups);Refresh();Reveal();
    }
    public static void Merge(Box src,Box dst){
        if(src==null||dst==null||src==dst||!src.Regular||!dst.Regular||!Data.Boxes.Contains(src)||!Data.Boxes.Contains(dst))return;
        if(!Ask("将“"+src.Caption+"”的 "+src.Items.Count+" 个项目并入“"+dst.Caption+"”？原文件保持在原位。","合并整理框","确认合并"))return;
        if(!Data.Boxes.Contains(src)||!Data.Boxes.Contains(dst))return;
        Snapshot();dst.Items.AddRange(src.Items);Data.Boxes.Remove(src);Refresh();
    }
    public static string GroupTitle(Box b){
        return (Data.Boxes.IndexOf(b)+1).ToString("00")+"   "+b.Caption+"   ·   "+b.Paths.Count;
    }
}
