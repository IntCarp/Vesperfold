using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

internal sealed partial class Frame {
    void Change(Action fix){
        Desk.Snapshot();fix();page=0;viewer.ScrollToTop();if(Loose)Desk.Refresh();else{Build();Desk.Changed();}
    }
    static MenuItem Cmd(ItemsControl target,string caption,Action action,int icon=-1,bool on=false){
        return Art.Command(target,caption,action==null?null:(Action)(()=>Desk.Guard(action)),icon,on);
    }
    public ContextMenu MenuFor(string file){
        var menu=new ContextMenu{Placement=PlacementMode.MousePoint,HasDropShadow=false};
        Art.AddMenuStyles(menu);
        var files=file==null?new string[0]:Selection(file);
        if(files.Length>0){
            FileCommands(menu,file,files);
            if(Loose)LooseSort(menu);
            Art.Rule(menu);
            Cmd(menu,"搜索桌面和本机",Desk.Search,15);
            Cmd(menu,"整理中心",()=>Hub.Open(0),23);
            Cmd(menu,"只看壁纸",Desk.WallpaperOnly,27);
        }else{
            if(Loose)MenuDesign.Caption(menu,"桌面图标",24,visible.Count);
            else MenuDesign.Caption(menu,Model.Caption,Model.Glyph<0?38:Model.Glyph,Model.Paths.Count);
            Cmd(menu,"新建整理框…",Desk.Add,40);
            if(Loose){
                DesktopCreate(menu);
                HistoryCommands(menu);
                Art.Rule(menu);
                LooseSort(menu);
                Art.Rule(menu);
                DesktopCommands(menu);
            }else{
                Cmd(menu,"重命名…",()=>Editor.Rename(Model),37);
                Cmd(menu,"外观设置…",()=>Editor.Show(Model),36);
                AppearanceCommands(menu);
                if(Model.Regular||Model.Map){DestinationCommands(menu);HistoryCommands(menu);}
                Art.Rule(menu);
                ViewCommands(menu);
                Art.Rule(menu);
                Cmd(menu,Folded?"展开整理框":transient?"固定展开":"收起整理框",Toggle,Folded?12:13);
                var locked=Cmd(menu,Desk.Data.Locked?"已全局锁定":Model.Locked?"解锁位置和大小":"锁定位置和大小",
                    delegate{
                        if(Desk.Data.Locked)return;
                        Desk.Snapshot();Model.Locked=!Model.Locked;Build();Desk.Changed();Hub.GroupsChanged();
                    },19,Model.ActiveLock);
                locked.IsEnabled=!Desk.Data.Locked;
                if(Model.Map)Cmd(menu,"打开映射目录",()=>Desk.Open(Model.Source),3).ToolTip=Model.Source;
                ManageCommands(Cmd(menu,"管理整理框",null,14));
                Art.Rule(menu);
                var tools=Cmd(menu,"桌面工具",null,6);
                DesktopCreate(tools);
                Art.Rule(tools);
                DesktopCommands(tools);
            }
            Cmd(menu,"整理中心",()=>Hub.Open(0),23);
        }
        return menu;
    }

    void HistoryCommands(ItemsControl menu){
        if(Folded||LocalFiles.Copying)return;
        HistoryCommand(menu,false);
        HistoryCommand(menu,true);
    }
    void HistoryCommand(ItemsControl menu,bool redo){
        string label;
        var action=Desk.RecallTip(redo,out label);
        if(action==null)return;
        Cmd(menu,label,delegate{
            // Never apply a later step in place of the one named in this menu.
            Desk.Post(()=>Desk.Guard(delegate{
                string caption;
                if(!IsVisible||Folded||Desk.Busy||!Desk.LiveSourcesAllowed||
                    Desk.RecallTip(redo,out caption)!=action||LocalFiles.Copying)return;
                if(!Desk.Testing){
                    if(!NativeLayer.DesktopOrAppHasFocus())return;
                    FocusFiles();
                }
                RecallCommand(redo);
            }));
        },redo?-1:29).InputGestureText=redo?"Ctrl+Y":"Ctrl+Z";
    }
    static void DesktopCreate(ItemsControl menu){
        Cmd(menu,"文件夹映射…",()=>Desk.MapFolder(),31);
        var desktop=Cmd(menu,"桌面文件和文件夹",null,3);
        LocalFiles.Append(desktop,new string[0],Desk.Dirs[0],Desk.Renamed,Desk.AfterFile,Desk.DesktopFileCommand);
        desktop.IsEnabled=desktop.HasItems;
    }

    void DestinationCommands(ItemsControl menu){
        var target=Cmd(menu,"新建与粘贴",null,3);
        target.IsEnabled=!Model.Map||String.IsNullOrEmpty(Model.Error);
        target.ToolTip=Model.Map?Model.Source:"文件保存在个人桌面，会自动加入此整理框";
        Cmd(target,"新建文件夹",()=>MenuFileCommand(FileAction.NewFolder,null),3).InputGestureText="Ctrl+Shift+N";
        Cmd(target,"新建文本文档",()=>MenuFileCommand(FileAction.NewText,null),9).InputGestureText="Ctrl+Shift+T";
        Art.Rule(target);
        var paste=Cmd(target,"粘贴…",()=>MenuFileCommand(FileAction.Paste,null));
        var link=Cmd(target,"粘贴为快捷方式…",()=>MenuFileCommand(FileAction.PasteLink,null));
        paste.InputGestureText="Ctrl+V";link.InputGestureText="Ctrl+Shift+V";
        paste.IsEnabled=link.IsEnabled=Desk.Testing||LocalFiles.HasFileDrop();
    }

    static void DesktopCommands(ItemsControl menu){
        Cmd(menu,"一键整理…",()=>Hub.Open(1),22);
        if(Desk.HasUndo)Cmd(menu,"撤销上次布局调整",Desk.Undo,29);
        Cmd(menu,"搜索桌面和本机",Desk.Search,15);
        Cmd(menu,"系统监控…",MeterPanel.Open,32);
        Cmd(menu,"只看壁纸",Desk.WallpaperOnly,27);
    }

    void FileCommands(ContextMenu menu,string file,string[] files){
        bool single=files.Length==1;
        var dir=single&&!Desk.Special(file)?Catalog.DirectoryOf(file):null;
        MenuDesign.Caption(menu,single?Desk.Label(file):"已选择 "+files.Length+" 个项目",single?(dir==null?9:3):22);
        if(single)Cmd(menu,"打开",()=>Desk.Open(file),30).InputGestureText="Enter";
        var dest=Cmd(menu,"整理到…",null,22);
        Cmd(dest,"新整理框…",()=>Desk.AddWith(files),40);
        if(!Loose||Placed){
            var back=Cmd(dest,Desk.Data.Managed?"桌面左侧":"系统桌面",()=>Desk.Place(files,null),24);
            back.IsEnabled=Desk.Data.Managed||files.All(p=>Desk.Special(p)||Desk.IsDesktop(p));
        }
        if(Desk.Data.Regular.Any())Art.Rule(dest);
        foreach(var box in Desk.Data.Regular){
            var label=Desk.GroupTitle(box);
            var sub=Cmd(dest,label,()=>Desk.Place(files,box),box.Glyph<0?38:box.Glyph,box==Model);
            sub.IsEnabled=box!=Model;
            if(label.Length>16)sub.ToolTip=label;
        }
        if(files.All(Desk.Local)){
            var disk=Cmd(menu,"文件操作",null,3);
            LocalFiles.Append(disk,files,Loose?Desk.Dirs[0]:Model.Map?Model.Source:null,Desk.Renamed,Desk.AfterFile,
                action=>MenuFileCommand(action,files));
        }
        if(dir!=null)Cmd(menu,"映射这个文件夹…",()=>Desk.MapFolder(dir),31);
        if(!Loose&&(Model.Frequent||Model.Recent)){
            var b=Model;
            if(b.Frequent){
                var pin=Activity.Pinned(file);
                Cmd(menu,pin?"取消固定":"固定到顶部",()=>{foreach(var p in files)Activity.Pin(p,!pin);Desk.RefreshActivity();},7);
            }
            Cmd(menu,"从此列表移除",()=>{foreach(var p in files)Activity.Exclude(b,p);Desk.RefreshActivity();},16);
        }
        if(Desk.Data.Boxes.Any(z=>z.Frequent)&&files.Any(Desk.Local)&&(Loose||!Model.Frequent))
            Cmd(menu,"固定到常用项目",()=>{foreach(var p in files.Where(Desk.Local))Activity.Pin(p,true);Desk.RefreshActivity();},7);
        if((Loose||Model.Regular)&&files.Any(p=>!Desk.Special(p)&&!Desk.IsDesktop(p)))
            Cmd(menu,"移除外部引用",delegate{
                Desk.Snapshot();(Loose?Desk.Data.Loose:Model.Items).RemoveAll(p=>files.Contains(p)&&!Desk.IsDesktop(p)&&!Desk.Special(p));Desk.Refresh();
            },16);
        if(visible.Count>1||Loose)Art.Rule(menu);
        if(visible.Count>1){
            SelectAllCommand(menu);
            if(selected.Count>0)Cmd(menu,"取消选择",ClearFiles,16);
        }
    }

    void SelectAllCommand(ItemsControl menu){
        Cmd(menu,"全选当前列表",SelectAllFiles,18).InputGestureText="Ctrl+A";
    }

    void LooseSort(ItemsControl menu){
        if(Desk.Data.Spots.Count>0||Desk.Data.LeftGaps.Count>0)
            Cmd(menu,Desk.Data.Spots.Count>0?"全部收回桌面左侧":"排紧左侧图标",Desk.GatherIcons,24);
        var sort=Cmd(menu,"左侧图标排序",null,25);
        for(int i=0;i<Catalog.SortNames.Length;i++){
            int n=i;
            Cmd(sort,Catalog.SortNames[n],()=>Change(()=>{Desk.Data.DesktopSort=n;Desk.Data.DesktopDesc=n>=3;}),-1,Desk.Data.DesktopSort==n);
        }
        Art.Rule(sort);
        Cmd(sort,"降序",()=>Change(()=>Desk.Data.DesktopDesc=!Desk.Data.DesktopDesc),-1,Desk.Data.DesktopDesc&&Desk.Data.DesktopSort!=0).IsEnabled=Desk.Data.DesktopSort!=0;
    }

    void AppearanceCommands(ItemsControl menu){
        var surface=Cmd(menu,"背景与边框",null,24);
        Cmd(surface,"全透明背景",()=>Change(()=>Model.ClearPanel=Model.NoFill?0:1),-1,Model.NoFill);
        Cmd(surface,"无边框",()=>Change(()=>Model.Borderless=Model.NoEdge?0:1),-1,Model.NoEdge);
        Cmd(surface,"边框跟随 Windows 强调色",()=>Change(()=>Model.UseAccent=Model.SystemBorder?0:1),-1,Model.SystemBorder);
        Art.Rule(surface);
        Cmd(surface,"跟随全局设置",()=>Change(()=>Model.ClearPanel=Model.Borderless=Model.UseAccent=-1),-1,Model.Borderless<0&&Model.ClearPanel<0&&Model.UseAccent<0);
    }

    void ViewCommands(ItemsControl menu){
        Cmd(menu,Model.List?"切换为图标":"切换为列表",()=>Change(()=>Model.List=!Model.List),Model.List?6:25);
        var size=Cmd(menu,"图标大小",null,26);
        string[] labels={"小","中","大"};
        for(int i=0;i<3;i++){int n=i;Cmd(size,labels[i],()=>Change(()=>{Model.Size=n;Model.List=false;}),-1,!Model.List&&Model.Size==n);}
        var sort=Cmd(menu,"排序与分组",null,22);
        for(int i=0;i<Catalog.SortNames.Length;i++){
            int n=i;
            Cmd(sort,n==0&&!Model.Regular?"默认顺序":Catalog.SortNames[i],()=>Change(()=>{Model.Sort=n;Model.Desc=n==3||n==4;if(n==0)Model.Dates=false;}),-1,Model.Sort==n);
        }
        Art.Rule(sort);
        Cmd(sort,"降序",()=>Change(()=>Model.Desc=!Model.Desc),-1,Model.Desc&&Model.Sort!=0).IsEnabled=Model.Sort!=0;
        Cmd(sort,"按时间分组",()=>Change(()=>Model.Dates=!Model.Dates),-1,Model.Dates);
        var filter=Cmd(menu,String.IsNullOrEmpty(Model.Filter)?"筛选文件":"筛选 · "+Model.Filter,null,20);
        Cmd(filter,"全部",()=>Change(()=>Model.Filter=""),-1,String.IsNullOrEmpty(Model.Filter));
        for(int i=0;i<Catalog.Categories.Length;i++){
            string type=Catalog.Categories[i];Cmd(filter,type,()=>Change(()=>Model.Filter=type),Catalog.Symbols[i],Model.Filter==type);
        }
        if(visible.Count>1&&!Folded)SelectAllCommand(menu);
    }

    void ManageCommands(ItemsControl menu){
        if(Model.Map){
            if(Model.Error==""){
                var d=Cmd(menu,"目录内新建或粘贴",null,3);
                LocalFiles.Append(d,new string[0],Model.Source,Desk.Renamed,Desk.AfterFile,
                    action=>MenuFileCommand(action,null));
                d.IsEnabled=d.HasItems;
            }
            Cmd(menu,"更换映射目录…",()=>Desk.MapFolder(null,Model),31);
            Cmd(menu,"复制目录路径",()=>Clipboard.SetText(Model.Source),9);
        }
        if(Model.Regular){
            Cmd(menu,Rules.Has(Model)?"修改归类规则…":"设置归类规则…",()=>Rules.Edit(Model),20);
            if(Desk.Data.Regular.Count()>1){
                var merge=Cmd(menu,"并入其他框",null,22);
                foreach(var group in Desk.Data.Regular.Where(q=>q!=Model)){
                    var label=Desk.GroupTitle(group);
                    var sub=Cmd(merge,label,()=>Desk.Merge(Model,group),group.Glyph<0?38:group.Glyph);
                    if(label.Length>16)sub.ToolTip=label;
                }
            }
        }
        Cmd(menu,"刷新",()=>{if(Model.Map)Desk.Reload(Model);else Desk.AfterFile();},29);
        Art.Rule(menu);
        if(Model.Recent||Model.Frequent){
            Cmd(menu,"清空列表…",delegate{
                if(Desk.Ask("清空这份列表？不会删除原文件或修改 Windows 使用记录。","清空列表","确认清空")){
                    if(!Activity.TryClear(Model))Desk.Warn(Activity.LastError??"未清空列表，请重试。");
                    Desk.RefreshActivity();
                }
            },25);
        }
        Cmd(menu,Model.Regular?"解散整理框…":Model.Map?"取消映射…":"关闭此列表…",()=>Desk.Remove(Model),16);
    }

    void ShowKeyboardMenu(){
        var selection=Selection();
        string file=selection.FirstOrDefault(p=>Desk.Eq(p,CommandCursor))??
            selection.FirstOrDefault(p=>selected.Contains(p))??selection.FirstOrDefault();
        var owner=file==null?this:FileViews().FirstOrDefault(f=>f.selected.Contains(file))??this;
        owner.ShowMenu(file,owner.MenuAnchor(file));
    }

    // Keep WPF placement in window DIPs. Only the native Shell popup needs
    // screen pixels, including negative positions on secondary monitors.
    Point MenuAnchor(string file){
        var view=new Rect(viewer.TranslatePoint(new Point(),this),viewer.RenderSize);
        if(file!=null){
            var tile=tiles.Children.OfType<Border>().FirstOrDefault(t=>Desk.Eq(t.Tag as string,file));
            if(tile!=null){
                var area=new Rect(tile.TranslatePoint(new Point(),this),tile.RenderSize);
                area.Intersect(view);
                if(!area.IsEmpty&&area.Width>0&&area.Height>0)
                    return new Point(ListMode?Math.Min(area.Right-1,area.Left+Picture+10):area.Right-1,
                        area.Top+area.Height/2);
            }
        }
        return new Point(view.Left+8,view.Top+8);
    }

    ContextMenu PositionedMenu(string file,Point? anchor){
        var menu=MenuFor(file);
        if(anchor.HasValue){
            menu.Placement=PlacementMode.RelativePoint;
            menu.HorizontalOffset=anchor.Value.X;
            menu.VerticalOffset=anchor.Value.Y;
        }
        return menu;
    }

    void ShowMenu(string file,Point? anchor=null){
        Desk.Guard(delegate{
            if(file!=null&&!Desk.Testing){
                if(Desk.Busy||!Desk.LiveSourcesAllowed||!IsVisible)return;
                var files=Selection(file);
                if(files.Length==0)return;
                Action rename=files.Length==1&&!Desk.Special(file)?
                    (Action)(()=>BeginInlineRename(file)):null;
                Action organize=delegate{
                    if(IsVisible&&!Desk.Closing&&visible.Any(p=>Desk.Eq(p,file)))MenuDismiss.Show(this,PositionedMenu(file,anchor));
                };
                System.Drawing.Point? screen=null;
                if(anchor.HasValue){
                    var p=PointToScreen(anchor.Value);
                    screen=new System.Drawing.Point((int)Math.Round(p.X),(int)Math.Round(p.Y));
                }
                if(Desk.ShowFileMenu(this,files,rename,organize,screen))return;
            }
            MenuDismiss.Show(this,PositionedMenu(file,anchor));
        });
    }
}

internal static partial class Desk {
    internal static bool ShowFileMenu(Frame owner,string[] files,Action rename,Action organize,System.Drawing.Point? screen){
        bool shown;
        Action command=null;
        Busy=true;
        try{
            ResetInput();owner.PauseHover();
            Action<FileAction> transfer=files.All(Local)&&
                (owner.Model==null||owner.Model.Regular||owner.Model.Map)?
                (Action<FileAction>)(action=>command=()=>owner.MenuFileCommand(action,files)):null;
            shown=NativeFileMenu.Show(owner,files,rename==null?null:(Action)(()=>command=rename),()=>command=organize,screen,transfer);
        }finally{
            Busy=false;
            ResetInput();
            if(owner.IsVisible)owner.ResumeHover();
            if(!Closing&&LiveSourcesAllowed)Order();
        }
        if(command!=null)Post(()=>{if(!Closing)Guard(command);});
        return shown;
    }
}
