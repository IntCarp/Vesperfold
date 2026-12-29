using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

internal static partial class Desk {
    static DispatcherTimer pasteTimeout;
    internal static void EndPasteTargets(){
        if(pasteTimeout==null)return;
        pasteTimeout.Stop();pasteTimeout=null;
        foreach(var frame in windows)frame.PasteSurface(false);
    }
    internal static void StartPasteTargets(){
        EndPasteTargets();
        if(!LiveSourcesAllowed)return;
        bool armed=false;
        foreach(var frame in windows)armed|=frame.PasteSurface(true);
        if(!armed)return;
        pasteTimeout=new DispatcherTimer{Interval=TimeSpan.FromSeconds(30)};
        pasteTimeout.Tick+=delegate{EndPasteTargets();};
        pasteTimeout.Start();
    }
}

internal sealed partial class Frame {
    bool pasteSurface;
    internal bool PasteSurface(bool enable){
        // A zero-alpha pixel routes clicks to Explorer, which would handle
        // Ctrl+V as a disk paste. Give the next click a local target, only
        // inside an expanded transparent destination after our own copy/cut.
        bool next=enable&&ClearPanel&&IsVisible&&!Folded&&(Model.Regular||Model.Map);
        if(next!=pasteSurface){
            pasteSurface=next;
            if(!dragSurface)root.Background=next?Tone(1):null;
        }
        return next;
    }
    [DllImport("user32.dll",EntryPoint="GetForegroundWindow")]
    static extern IntPtr FileForeground();
    [DllImport("user32.dll")]
    static extern uint GetClipboardSequenceNumber();

    void SetupFileKeys(){
        root.Focusable=true;
        root.FocusVisualStyle=null;
        KeyboardNavigation.SetIsTabStop(root,false);
        root.LostKeyboardFocus+=delegate{CancelResultFocus();};
        Deactivated+=delegate{CancelResultFocus();};
        IsVisibleChanged+=delegate{if(!IsVisible)CancelResultFocus();};
        InstallFileBand();
        PreviewMouseLeftButtonUp+=delegate{Desk.EndPasteTargets();};
        root.PreviewKeyDown+=FileKeyDown;
        root.PreviewTextInput+=(s,e)=>{
            if(e.Handled||!FileKeyFocus()||(Keyboard.Modifiers&~ModifierKeys.Shift)!=0)return;
            if(TypeToSelect(e.Text,e.Timestamp))e.Handled=true;
        };
    }
    bool FileKeyFocus(){
        return root.IsKeyboardFocused&&IsVisible&&IsActive&&!Folded&&!tracking&&!Desk.Busy&&!EditingName&&!Desk.FileBandActive&&
            Desk.LiveSourcesAllowed&&Desk.Dragging==null&&Mouse.Captured==null&&
            !ComponentDispatcher.IsThreadModal&&Hwnd!=IntPtr.Zero&&FileForeground()==Hwnd;
    }

    internal static FileAction? FileShortcut(Key key,ModifierKeys mods){
        if(mods==ModifierKeys.None){
            if(key==Key.Delete)return FileAction.Recycle;
            if(key==Key.F2)return FileAction.Rename;
        }else if(mods==ModifierKeys.Control){
            if(key==Key.D)return FileAction.Recycle;
            if(key==Key.C||key==Key.Insert)return FileAction.Copy;
            if(key==Key.X)return FileAction.Cut;
            if(key==Key.V)return FileAction.Paste;
            if(key==Key.Enter)return FileAction.Locate;
        }else if(mods==(ModifierKeys.Control|ModifierKeys.Shift)){
            if(key==Key.C)return FileAction.CopyPath;
            if(key==Key.V)return FileAction.PasteLink;
            if(key==Key.N)return FileAction.NewFolder;
            if(key==Key.T)return FileAction.NewText;
        }else if(mods==ModifierKeys.Shift&&key==Key.Insert)return FileAction.Paste;
        else if(mods==ModifierKeys.Alt&&key==Key.Enter)return FileAction.Properties;
        return null;
    }

    void FileKeyDown(object sender,KeyEventArgs e){
        if(e.Handled||!FileKeyFocus())return;
        Key key=e.Key==Key.System?e.SystemKey:e.Key;
        var mods=Keyboard.Modifiers;
        if(NavigateFiles(key,mods)){e.Handled=true;return;}
        bool plain=mods==ModifierKeys.None,ctrl=mods==ModifierKeys.Control;
        var action=FileShortcut(key,mods);
        Action run;
        if(action.HasValue)run=()=>ExecuteFileKey(action.Value);
        else if(plain&&key==Key.Escape)run=CancelFileSelection;
        else if(ctrl&&key==Key.Z)run=()=>RecallCommand(false);
        else if(ctrl&&key==Key.Y||mods==(ModifierKeys.Control|ModifierKeys.Shift)&&key==Key.Z)run=()=>RecallCommand(true);
        else if(ctrl&&key==Key.A)run=SelectAllFiles;
        else if(ctrl&&key==Key.F)run=delegate{
            if(Loose)Desk.Search();
            else if(FrameSearching)FocusFrameQuery();
            else if(Desk.Data.SearchButton)ToggleFrameSearch();
            else Desk.Notify("请先在偏好设置中允许标题栏搜索。");
        };
        else if(plain&&key==Key.Enter)run=delegate{
            var files=Selection();
            if(files.Length>1&&!Desk.Ask("要打开所选的 "+files.Length+" 个项目吗？","打开多个项目","打开"))return;
            foreach(var file in files)Desk.Open(file);
        };
        else if(plain&&key==Key.F5||ctrl&&key==Key.R)run=delegate{
            if(!Loose&&Model.Map)Desk.Reload(Model);else Desk.AfterFile();
        };
        else if(plain&&key==Key.Apps||mods==ModifierKeys.Shift&&key==Key.F10)
            run=ShowKeyboardMenu;
        else if(mods==ModifierKeys.Shift&&key==Key.Delete)
            run=()=>Desk.Notify("请按 Delete 移到回收站。此处不支持永久删除。");
        else return;
        e.Handled=true;
        if(e.IsRepeat)return;
        PrefixOwner().filePrefix=null;
        Desk.Guard(run);
    }

    // A disk copy can finish after another click or after leaving and
    // returning to the same window. Neither should retarget the next Del.
    int selectionVersion,focusVersion;
    string[] mappedResults;
    string mappedSource;
    bool mappedRename;
    bool ResultFocused {get{return !Folded&&IsVisible&&(Desk.Testing||FileKeyFocus());}}
    void CancelResultFocus(){
        focusVersion++;mappedResults=null;mappedSource=null;
    }
    void InvalidateResultSelection(){
        selectionVersion++;mappedResults=null;mappedSource=null;
    }
    void SelectResults(string[] paths,bool select,bool rename=false){
        ClearFiles();
        if(!select||!ResultFocused)return;
        if(!Loose&&Model.Map&&Model.Loading){
            mappedResults=paths;mappedSource=Model.Source;mappedRename=rename;
            return;
        }
        if(rename&&!Loose&&Model.Map&&paths.Length==1&&Model.Paths.Contains(paths[0],StringComparer.OrdinalIgnoreCase)){
            // A successful create should not disappear behind this view's
            // previous filter. Only change a still-active mapped destination.
            bool filter=!String.IsNullOrEmpty(Model.Filter)&&Catalog.Classify(paths[0])!=Model.Filter;
            bool query=HasFrameQuery&&Desk.Label(paths[0]).IndexOf(frameTerm,StringComparison.OrdinalIgnoreCase)<0;
            if(filter||query){
                if(filter){Model.Filter="";Desk.Changed();}
                PrepareIncoming(paths.ToList(),paths[0]);
                Build();
            }
        }
        var keep=new HashSet<string>(paths,StringComparer.OrdinalIgnoreCase);
        var order=CommandOrder();
        int index=Array.FindIndex(order,keep.Contains);
        if(index<0)return;
        var first=order[index];
        if(!Loose&&page!=index/PageSize){page=index/PageSize;Build();}
        ApplyFiles(keep,first,first,true);
        if(!Loose)RevealIncoming(first);
        if(rename&&paths.Length==1){
            int version=selectionVersion,focus=focusVersion;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate{
                if(selectionVersion!=version||focusVersion!=focus||!ResultFocused||Desk.Closing)return;
                var owner=FileViews().FirstOrDefault(f=>f.selected.Contains(first));
                if(owner!=null)Desk.Guard(()=>owner.BeginInlineRename(first));
            }));
        }
    }
    void FinishMappedResults(){
        if(mappedResults==null||Model.Loading)return;
        var paths=mappedResults;
        bool matches=Model.Map&&Desk.Eq(mappedSource,Model.Source)&&String.IsNullOrEmpty(Model.Error);
        mappedResults=null;mappedSource=null;
        if(matches&&ResultFocused)SelectResults(paths,true,mappedRename);
    }
    void CompleteFileResults(string[] paths,int selection,int? focus,bool place,bool rename=false){
        bool current=selectionVersion==selection;
        bool select=current&&(!focus.HasValue||focus.Value==focusVersion)&&ResultFocused;
        // Still group the completed files, without clearing a new search,
        // changing page or scrolling if the user has already moved on.
        if(place)Desk.Place(paths,Model,-1,true,null,select);
        if(current&&selectionVersion==selection)SelectResults(paths,select,rename);
    }
    void ExecuteFileKey(FileAction action,string[] captured=null){
        Desk.EndPasteTargets();
        var files=captured??Selection();
        bool paste=action==FileAction.Paste||action==FileAction.PasteLink;
        if(paste&&!Desk.Testing&&!LocalFiles.HasFileDrop())return;
        bool newItem=action==FileAction.NewFolder||action==FileAction.NewText||action==FileAction.NewMarkdown;
        bool create=paste||newItem;
        if(!create&&files.Length==0)return;
        if(action==FileAction.Rename&&files.Length==1){
            var owner=FileViews().FirstOrDefault(f=>f.visible.Contains(files[0],StringComparer.OrdinalIgnoreCase));
            if(owner!=null&&owner.BeginInlineRename(files[0]))return;
        }
        bool ordinary=Loose||Model.Regular;
        if(!ordinary&&!Model.Map){
            if(action==FileAction.Recycle){
                foreach(var path in files)Activity.Exclude(Model,path);
                Desk.RefreshActivity();
                Desk.Notify("已从列表移除，文件保留在原位置。");return;
            }
            if(create||action==FileAction.Cut){
                Desk.Notify("请在桌面、普通整理框或映射文件夹中操作。");return;
            }
        }
        if(create&&!ordinary&&(!String.IsNullOrEmpty(Model.Error)||!Model.Map))return;
        string directory=ordinary?Desk.Dirs[0]:Model.Source;
        var layout=Desk.Data;
        InvalidateResultSelection();
        int selection=selectionVersion;
        int? focus=null;
        bool copying=LocalFiles.Copying;
        var originalCut=action==FileAction.Paste?pendingCut:null;
        var identities=action==FileAction.Cut&&files.All(Desk.Local)?
            files.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(p=>p,LocalFiles.Identify,StringComparer.OrdinalIgnoreCase):null;
        bool ok=LocalFiles.Execute(action,files,directory,delegate(string[] paths){
            if(originalCut!=null&&pendingCut==originalCut)FinishCut();
            if(Desk.Closing||layout!=Desk.Data||!Loose&&!layout.Boxes.Contains(Model))return;
            if(!ordinary&&Model.Map&&!Desk.Eq(directory,Model.Source))return;
            CompleteFileResults(paths,selection,focus,create&&ordinary,newItem);
            if(create)Desk.EndFileHistory();
        },true,ordinary,PasteVirtual,CheckCutFiles);
        if(!ok)return;
        // Synchronous dialogs temporarily own focus. Observe only focus
        // changes after the user has confirmed an asynchronous operation.
        focus=focusVersion;
        if(paste&&!copying&&LocalFiles.Copying&&selectionVersion==selection){
            ClearFiles();selection=selectionVersion;
        }
        if(action==FileAction.Copy||action==FileAction.CopyPath||action==FileAction.Cut)ForgetCut();
        if(action==FileAction.Cut){
            TrackCut(files,Model,identities);
        }
        if(action==FileAction.Copy||action==FileAction.Cut)Desk.StartPasteTargets();
    }
}
