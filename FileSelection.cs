using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PixelRect=System.Drawing.Rectangle;

internal static partial class Desk {
    // The strip and freely placed columns are separate HWNDs but form one
    // file view. A regular frame is always a separate selection scope.
    internal static Frame[] IconFrames(){
        return windows.Where(f=>f.Model==null&&(Testing||f.IsVisible)&&f.WindowState!=WindowState.Minimized).ToArray();
    }
    internal static void SelectScope(Frame target){
        foreach(var f in windows){
            if(f==target||(target!=null&&target.Model==null&&f.Model==null))continue;
            f.ClearOwnSelection();
        }
    }
}

internal sealed partial class Frame {
    string fileCursor;
    bool showFocus;
    internal string CommandCursor {get{return fileCursor;}}
    Frame[] FileViews(){
        if(!Loose)return new[]{this};
        var group=Desk.IconFrames();
        return group.Contains(this)?group:new[]{this};
    }
    internal string[] CommandOrder(){
        if(!Loose)return visible.ToArray();
        var scope=FileViews();
        if(scope.Length<=1)return visible.ToArray();
        var shown=new HashSet<string>(scope.SelectMany(f=>f.visible),StringComparer.OrdinalIgnoreCase);
        return Catalog.OrderedLoose().Where(shown.Contains).ToArray();
    }
    internal void ClearOwnSelection(){
        InvalidateResultSelection();
        if(selected.Count==0&&anchor==null&&fileCursor==null&&!showFocus)return;
        selected.Clear();fileCursor=anchor=null;showFocus=false;
        PaintSelection();
    }
    void ClearFiles(){
        foreach(var f in FileViews())f.ClearOwnSelection();
    }
    string[] Selection(string include=null){
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var f in FileViews())paths.UnionWith(f.selected);
        if(include!=null)paths.Add(include);
        return CommandOrder().Where(paths.Contains).ToArray();
    }
    bool MultipleSelected {
        get{return selected.Count>1||(Loose&&FileViews().Sum(f=>f.selected.Count)>1);}
    }
    void ApplyFiles(HashSet<string> paths,string cursor,string origin,bool keyboard){
        Desk.SelectScope(this);
        foreach(var f in FileViews()){
            f.InvalidateResultSelection();
            f.fileCursor=cursor;f.anchor=origin;f.showFocus=keyboard;
            f.selected.Clear();
            foreach(string path in f.visible)if(paths.Contains(path))f.selected.Add(path);
            f.PaintSelection();
        }
    }
    void SelectAllFiles(){
        var order=CommandOrder();
        var path=order.FirstOrDefault(p=>Desk.Eq(p,fileCursor))??order.FirstOrDefault();
        ApplyFiles(new HashSet<string>(order,StringComparer.OrdinalIgnoreCase),path,path,false);
    }
    void Choose(string path,ModifierKeys mods,bool keyboard,bool toggle){
        var order=CommandOrder();
        int to=Array.FindIndex(order,p=>Desk.Eq(p,path));
        if(to<0)return;
        bool ctrl=(mods&ModifierKeys.Control)!=0;
        bool extend=(mods&ModifierKeys.Shift)!=0;
        var keep=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(ctrl)foreach(var f in FileViews())keep.UnionWith(f.selected);
        string basis=anchor;
        if(extend){
            int start=Array.FindIndex(order,p=>Desk.Eq(p,basis));
            if(start<0)start=Array.FindIndex(order,p=>Desk.Eq(p,fileCursor));
            if(start<0)start=to;
            basis=order[start];
            for(int i=Math.Min(start,to);i<=Math.Max(start,to);i++)keep.Add(order[i]);
        }else if(!ctrl||toggle){
            if(!keep.Add(path))keep.Remove(path);
            basis=path;
        }
        ApplyFiles(keep,path,basis,keyboard);
    }
    void Select(string path,ModifierKeys mods){Choose(path,mods,false,true);}
    internal void MoveCommandCursor(string file,ModifierKeys mods,bool toggle){
        var next=FileViews().FirstOrDefault(w=>w.visible.Any(p=>Desk.Eq(p,file)));
        if(next==null)return;
        Choose(file,mods,true,toggle);
        if(!next.Loose){
            int at=next.visible.FindIndex(p=>Desk.Eq(p,file));
            int desired=at/PageSize;
            if(next.page!=desired){next.page=desired;next.Build();}
        }
        next.RevealIncoming(file);
        next.FocusFiles();
    }
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SetForegroundWindow")]
    static extern bool RequestFileForeground(IntPtr hwnd);
    void ActivateForInput(){
        IntPtr window=Hwnd;
        if(window==IntPtr.Zero)return;
        // WS_EX_NOACTIVATE can leave a frame active in this UI thread while
        // another process still owns keyboard input. Request focus only as
        // part of this explicit click or keyboard navigation.
        if(!Desk.Testing&&FileForeground()!=window)RequestFileForeground(window);
        if(!IsActive)Activate();
        if(ActiveThreadWindow()!=window)ActivateThreadWindow(window);
    }
    void FocusFiles(){
        if(Desk.Testing||!IsVisible||!Desk.LiveSourcesAllowed||Desk.Closing||Desk.Busy||Folded||
           WindowState==WindowState.Minimized||ComponentDispatcher.IsThreadModal)return;
        // Use the same explicit activation policy as in-frame text search.
        // No global keyboard registration. Never keep retrying on focus loss.
        ActivateForInput();
        if(IsVisible&&Hwnd!=IntPtr.Zero&&ActiveThreadWindow()==Hwnd)Keyboard.Focus(root);
    }
}
