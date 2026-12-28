using System;
using System.Linq;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Rectangle=System.Drawing.Rectangle;

internal static partial class Desk {
    static void SyncBlankInput(){
        if(Actions!=null&&!Testing)Actions.EnableBlankInput(LiveSourcesAllowed&&
            (Data.Managed||Data.Boxes.Any(b=>b.NoFill)));
    }
    internal static bool BlankAvailable {
        get{return LiveSourcesAllowed&&!Busy&&!confirming&&Dragging==null&&
            !ComponentDispatcher.IsThreadModal;}
    }
    internal static bool ResolveBlank(int x,int y,out Frame frame){
        frame=null;
        if(!BlankAvailable)return false;
        foreach(var candidate in windows){
            var zone=candidate.TransparentZone(x,y);
            if(zone==Frame.Zone.Outside)continue;
            if(zone!=Frame.Zone.Body)return false;
            frame=candidate;
            return true;
        }
        return Data.Managed;
    }
}

// Reuse the shell-verified input stream. No keyboard hooks, synthesized
// events or permanent overlay. Normal motion packets return in Observe.
internal sealed partial class DesktopActions {
    bool blankInput,blankHeld,bandStarted;
    Point blankStart;
    Frame blankFrame;
    ModifierKeys blankMods;
    int blankX,blankY,blankSerial;
    internal void EnableBlankInput(bool enable){
        if(disposed||enable==blankInput)return;
        CancelBlankInput();
        string error;
        blankInput=SetMouse(enable||doubleClickRequested||menuReceiver!=null,out error)&&enable;
    }
    void CancelBlankInput(){
        unchecked{blankSerial++;}
        bool cancel=bandStarted;
        blankHeld=bandStarted=false;
        blankFrame=null;
        if(cancel)Desk.CancelFileBand();
    }
    void ObserveBlankInput(int buttons,Point p){
        bool swapped=GetSystemMetrics(23)!=0;
        int down=swapped?4:1,up=down<<1;
        if(buttons==down){
            CancelBlankInput();
            if(!Desk.BlankAvailable||GetAsyncKeyState(18)<0||GetAsyncKeyState(91)<0||
                GetAsyncKeyState(92)<0||!Blank(p)||!Desk.ResolveBlank(p.X,p.Y,out blankFrame))return;
            blankMods=(GetAsyncKeyState(16)<0?ModifierKeys.Shift:ModifierKeys.None)|
                (GetAsyncKeyState(17)<0?ModifierKeys.Control:ModifierKeys.None);
            blankX=DragDistance(GetSystemMetrics(68),Desk.Scale);
            blankY=DragDistance(GetSystemMetrics(69),Desk.Scale);
            blankStart=p;blankHeld=true;
            return;
        }
        if(!blankHeld)return;
        bool final=buttons==up;
        if((buttons!=0&&!final)||!Desk.BlankAvailable||GetAsyncKeyState(27)<0||
            (blankFrame!=null&&!blankFrame.IsVisible)){
            CancelBlankInput();return;
        }
        if(!bandStarted&&Math.Abs(p.X-blankStart.X)<=blankX&&Math.Abs(p.Y-blankStart.Y)<=blankY){
            if(!final)return;
            var target=blankFrame;var mods=blankMods;
            CancelBlankInput();
            if(!Blank(p))return;
            int serial=blankSerial;
            dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{
                if(serial==blankSerial&&blankInput&&Desk.BlankAvailable&&NativeLayer.DesktopHasFocus()&&
                   (target==null||target.IsVisible))Desk.FocusBlankFiles(target,mods);
            }));
            return;
        }
        if(!NativeLayer.DesktopHasFocus()){CancelBlankInput();return;}
        bandStarted=true;
        var r=Rectangle.FromLTRB(Math.Min(blankStart.X,p.X),Math.Min(blankStart.Y,p.Y),
            Math.Max(blankStart.X,p.X)+1,Math.Max(blankStart.Y,p.Y)+1);
        Desk.UpdateFileBand(blankFrame,r,blankMods,final);
        if(final){blankHeld=bandStarted=false;blankFrame=null;}
    }
}
