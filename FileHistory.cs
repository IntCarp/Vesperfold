using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal static partial class Desk {
    // The keyboard only traverses consecutive icon gestures and in-place
    // renames. Never rewind unrelated monitor options, groups or preferences.
    sealed class FileStep {
        internal byte[] Image;
        internal string Before,After,Title;
        internal FileIdentity Identity;
        internal Dictionary<string,FileIdentity> Added;
    }
    static readonly List<FileStep> past=new List<FileStep>(),future=new List<FileStep>();
    internal static void EndFileHistory(){past.Clear();future.Clear();}
    static void PushFileStep(FileStep action){
        future.Clear();
        if(past.Count>=18)past.RemoveAt(0);
        past.Add(action);
    }
    internal static void SnapshotIcons(List<string> placed=null,string title="移动图标"){
        if(Data==null)return;
        SaveSnapshot();
        var step=new FileStep{Image=undo.Last(),Title=title};
        // Dragging an external item into an ordinary frame adds a reference.
        // Undo can remove that specific reference, never its file on disk.
        if(placed!=null){
            var known=new HashSet<string>(All(),Compare);
            foreach(var path in placed){
                if(known.Contains(path)||Special(path)||IsDesktop(path))continue;
                FileIdentity identity;
                if(!IdentityOf(path,out identity))continue;
                if(step.Added==null)step.Added=new Dictionary<string,FileIdentity>(Compare);
                step.Added[path]=identity;
                step.Title="添加图标";
            }
        }
        PushFileStep(step);
    }
    internal static void RecordRename(string before,string after){
        FileIdentity current;
        if(!Eq(Path.GetDirectoryName(before),Path.GetDirectoryName(after))||
           !IdentityOf(after,out current)){EndFileHistory();return;}
        PushFileStep(new FileStep{Before=before,After=after,Identity=current,Title="重命名"});
    }
    // Keep the shared layout snapshots connected when a rename rewrites paths.
    static void ReplacedImage(byte[] old,byte[] next){
        foreach(var step in past)if(step.Image==old)step.Image=next;
    }

    internal static bool CanRecall(bool redo){return (redo?future:past).Count!=0;}
    internal static object RecallTip(bool redo,out string label){
        var action=(redo?future:past).LastOrDefault();
        label=action==null?null:(redo?"重做":"撤销")+action.Title;
        return action;
    }
    internal static Frame RecallOwner(Frame current,string file){
        // A closed column retains its old visible list. A folder being
        // reloaded still lists the name from before the rename was replayed.
        if(current.IsVisible&&windows.Contains(current)){
            if(current.ShowsFile(file))return current;
            var model=current.Model;
            if(model!=null&&model.Map&&model.Loading&&!String.IsNullOrEmpty(model.Source)&&!Special(file)&&
                Eq((Path.GetDirectoryName(file)??"").TrimEnd('\\'),model.Source.TrimEnd('\\')))return current;
        }
        return windows.FirstOrDefault(f=>f.IsVisible&&(f.Model==null||f.Model.Regular)&&f.ShowsFile(file));
    }
    internal static string Recall(bool redo){
        var from=redo?future:past;
        var to=redo?past:future;
        if(from.Count==0||LocalFiles.Copying||Closing||Busy)return null;
        FlushHistoryChanges();
        var step=from.Last();
        string destination=null;
        if(step.Image!=null){
            if(!redo&&(undo.Count==0||undo.Last()!=step.Image)){EndFileHistory();return null;}
            Layout prior;
            using(var stream=new MemoryStream(step.Image))prior=Read(stream);
            if(!SameIconSet(prior,step.Added,redo)){EndFileHistory();Notify("桌面内容有变化，保留当前排列。");return null;}
            var reverse=Encode(Data);
            if(redo){
                if(undo.Count>=18)undo.RemoveAt(0);
                undo.Add(reverse);
            }else undo.RemoveAt(undo.Count-1);
            step.Image=reverse;
            Data.Loose=prior.Loose;Data.Spots=prior.Spots;Data.LeftGaps=prior.LeftGaps;Data.PreviousLeft=null;
            Data.DesktopSort=prior.DesktopSort;Data.DesktopDesc=prior.DesktopDesc;Data.DesktopSize=prior.DesktopSize;
            for(int i=0;i<Data.Boxes.Count;i++){
                var target=Data.Boxes[i];var saved=prior.Boxes[i];
                if(target.Regular)target.Items=saved.Items;
                target.Sort=saved.Sort;target.Desc=saved.Desc;target.Dates=saved.Dates;
                target.Filter=saved.Filter;target.List=saved.List;target.Size=saved.Size;
            }
            Refresh();
        }else{
            var original=redo?step.Before:step.After;
            destination=redo?step.After:step.Before;
            FileIdentity current;
            if(!IdentityOf(original,out current)||!step.Identity.Same(current)){
                EndFileHistory();
                Notify("文件已移走或被替换，未更改任何文件。");
                return null;
            }
            LocalFiles.ReplayRename(original,destination);
            Renamed(original,destination);
            AfterFile();
        }
        from.RemoveAt(from.Count-1);
        to.Add(step);
        return destination;
    }
    static bool SameIconSet(Layout prior,Dictionary<string,FileIdentity> added,bool redo){
        if(prior.Boxes.Count!=Data.Boxes.Count)return false;
        for(int i=0;i<Data.Boxes.Count;i++){
            var a=prior.Boxes[i];var b=Data.Boxes[i];
            if(a.Kind!=b.Kind||!Eq(a.Source,b.Source)||a.Caption!=b.Caption)return false;
        }
        var items=new HashSet<string>(prior.Regular.SelectMany(b=>b.Items).Concat(prior.Loose),Compare);
        if(added!=null)foreach(var entry in added){
            FileIdentity current;
            if(redo){
                if(!items.Remove(entry.Key)||!IdentityOf(entry.Key,out current)||!current.Same(entry.Value))return false;
            }else if(!items.Add(entry.Key))return false;
        }
        return items.SetEquals(All());
    }
}

internal sealed partial class Frame {
    internal bool ShowsFile(string path){
        return !Folded&&visible.Contains(path,StringComparer.OrdinalIgnoreCase);
    }
    // Rebuilding desktop columns can destroy the focused HWND. Park its
    // keyboard focus on the permanent strip, never on behalf of another app.
    Frame HoldFileFocus(out int version){
        var active=FileKeyFocus()?this:Loose?Desk.IconFrames().FirstOrDefault(f=>f.FileKeyFocus()):null;
        if(active!=null&&active.Placed){
            var strip=Desk.DropReceiver(null);
            if(strip!=null&&active.FileKeyFocus()){
                strip.FocusFiles();
                if(strip.FileKeyFocus())active=strip;
            }
        }
        version=active==null?0:active.focusVersion;
        return active;
    }
    bool StillOwnsFiles(int version){return version==focusVersion&&FileKeyFocus();}
    void RecallCommand(bool redo){
        if(!Desk.CanRecall(redo)||!ResultFocused||LocalFiles.Copying)return;
        var selection=Selection();
        int version;
        var active=HoldFileFocus(out version);
        var path=Desk.Recall(redo);
        if(active!=null&&!active.StillOwnsFiles(version))return;
        if(path!=null)selection=new[]{path};
        if(selection.Length==0)return;
        var owner=Desk.RecallOwner(this,selection[0]);
        if(owner==null)return;
        if(active!=null&&active!=owner&&active.StillOwnsFiles(version))owner.FocusFiles();
        if(owner.ResultFocused)owner.SelectResults(selection,true);
    }

    internal void ZoomFromPointer(int delta){
        if(!EditingName&&!FrameSearching&&!Desk.FileBandActive&&!Desk.Busy&&Desk.Dragging==null)
            ZoomIcons(delta);
    }
    int zoomDelta,zoomStamp;
    void ZoomIcons(int delta){
        if(Folded||delta==0||!Desk.LiveSourcesAllowed)return;
        int now=Environment.TickCount;
        if(Math.Sign(zoomDelta)!=Math.Sign(delta)||unchecked((uint)(now-zoomStamp))>750u)zoomDelta=0;
        zoomStamp=now;
        zoomDelta+=delta;
        int ticks=zoomDelta/120;
        if(ticks==0)return;
        zoomDelta%=120;
        // Ctrl+wheel steps through list, small, medium and large. The desktop
        // itself has no list view. Keep the active file in view after reflow.
        int old=ListMode?-1:IconScale;
        int size=Math.Max(Loose?0:-1,Math.Min(2,old+ticks));
        if(size==old)return;
        var cursor=fileCursor;
        Desk.SnapshotIcons(null,"缩放图标");
        if(Loose){
            var keep=Selection();
            int version;
            var active=HoldFileFocus(out version);
            Desk.Data.DesktopSize=size;
            Desk.Refresh();
            var owner=Desk.IconFrames().FirstOrDefault(f=>f.visible.Contains(cursor,StringComparer.OrdinalIgnoreCase));
            if(owner!=null&&(active==null||active.StillOwnsFiles(version))){
                owner.ApplyFiles(new HashSet<string>(keep,StringComparer.OrdinalIgnoreCase),cursor,anchor,showFocus);
                owner.RevealIncoming(cursor);
                if(active!=null&&active!=owner&&active.StillOwnsFiles(version))owner.FocusFiles();
            }
        }else{
            Model.List=size<0;
            if(size>=0)Model.Size=size;
            Build();Desk.Changed();
            if(cursor!=null)RevealIncoming(cursor);
        }
        Hub.GroupsChanged();
    }
}
