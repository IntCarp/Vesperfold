using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Forms=System.Windows.Forms;

internal static partial class Desk {
    internal static void RepaintCut(){
        foreach(var frame in windows)frame.PaintCut();
    }

    internal static void DesktopFileCommand(FileAction action){
        var view=IconFrames().FirstOrDefault();
        if(view!=null)view.MenuFileCommand(action,null);
        else LocalFiles.Execute(action,new string[0],Dirs[0],null,false,true);
    }
}

internal sealed partial class Frame {
    // Only watch clipboard ownership while we have an outstanding cut.
    // WM_CLIPBOARDUPDATE carries no content. Never inspect other clipboard data.
    sealed class CutListener:Forms.NativeWindow,IDisposable {
        [DllImport("user32.dll")]
        static extern bool AddClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll")]
        static extern bool RemoveClipboardFormatListener(IntPtr h);
        internal CutListener(){
            CreateHandle(new Forms.CreateParams{Parent=new IntPtr(-3)});
            if(!AddClipboardFormatListener(Handle)){DestroyHandle();throw new System.ComponentModel.Win32Exception();}
        }
        protected override void WndProc(ref Forms.Message message){
            base.WndProc(ref message);
            if(message.Msg==0x31D&&cutSequence!=GetClipboardSequenceNumber())
                Desk.Post(CheckCutOwnership);
        }
        public void Dispose(){
            if(Handle!=IntPtr.Zero){RemoveClipboardFormatListener(Handle);DestroyHandle();}
        }
    }
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();

    static CutListener cutListener;
    static uint cutSequence;
    static Box cutOwner;
    static HashSet<string> pendingCut;
    static Dictionary<string,Desk.FileIdentity> cutItems;
    internal void PaintCut(){PaintSelection();}
    internal static bool CutMarked(string path){return pendingCut!=null&&pendingCut.Contains(path);}
    static void TrackCut(string[] files,Box owner,Dictionary<string,Desk.FileIdentity> identities){
        ForgetCut();
        uint seq=GetClipboardSequenceNumber();
        if(seq==0||!LocalFiles.IsCurrentCut(files,owner==null||owner.Regular)||seq!=GetClipboardSequenceNumber())return;
        cutSequence=seq;
        cutOwner=owner;
        cutItems=identities;
        pendingCut=new HashSet<string>(files,StringComparer.OrdinalIgnoreCase);
        if(!Desk.Testing){
            try{cutListener=new CutListener();}
            catch(System.ComponentModel.Win32Exception){cutListener=null;}
        }
        Desk.RepaintCut();
    }
    internal static void CheckCutOwnership(){
        if(pendingCut!=null&&cutSequence!=GetClipboardSequenceNumber()){
            Desk.EndPasteTargets();
            ForgetCut();
        }
    }
    internal static void ForgetCut(){
        if(pendingCut==null)return;
        if(cutListener!=null){cutListener.Dispose();cutListener=null;}
        pendingCut=null;cutOwner=null;cutItems=null;cutSequence=0;
        Desk.RepaintCut();
    }

    // Test the ownership sequence again under the clipboard lock so that
    // Escape cannot clear something copied in another app in the meantime.
    static bool FinishCut(){
        if(pendingCut==null)return false;
        bool ours=cutSequence!=0&&cutSequence==GetClipboardSequenceNumber();
        if(ours&&!Desk.Testing){
            LocalFiles.ClipboardAccess(delegate{
                if(!OpenClipboard(IntPtr.Zero))throw new COMException("剪贴板暂时不可用。",unchecked((int)0x800401D0));
                try{
                    ours=cutSequence==GetClipboardSequenceNumber();
                    if(ours&&!EmptyClipboard())throw new IOException("无法取消剪切，请重试。");
                }finally{CloseClipboard();}
            });
        }
        ForgetCut();
        return ours;
    }
    void CancelFileSelection(){
        Desk.EndPasteTargets();
        if(pendingCut!=null){FinishCut();return;}
        ClearFiles();
    }
    static bool SameCutFile(string path){
        Desk.FileIdentity prior,current;
        return cutItems!=null&&cutItems.TryGetValue(path,out prior)&&
            Desk.IdentityOf(path,out current)&&prior.Same(current);
    }
    internal static void CutPathChanged(string before){
        if(pendingCut==null||!pendingCut.Contains(before)&&
            !pendingCut.Any(path=>path.StartsWith(before+"\\",StringComparison.OrdinalIgnoreCase)))return;
        // The successful disk change must still be recorded even when a
        // clipboard manager has the system clipboard locked at this instant.
        try{FinishCut();}
        catch(IOException){ForgetCut();}
        catch(ExternalException){ForgetCut();}
    }
    static bool CheckCutFiles(string[] paths,bool logical){
        CheckCutOwnership();
        if(pendingCut==null&&!logical)return true;
        if(pendingCut==null||!pendingCut.SetEquals(paths)||!paths.All(SameCutFile)){
            FinishCut();
            Desk.Notify("剪切的项目已变化，请重新选择。");
            return false;
        }
        return true;
    }
    void PasteVirtual(string[] files){
        var source=cutOwner;
        var current=source==null?Desk.Data.Loose:source.Items;
        bool valid=pendingCut!=null&&files.Length==pendingCut.Count&&pendingCut.SetEquals(files)&&
            (source==null||source.Regular&&Desk.Data.Boxes.Contains(source))&&
            files.All(p=>current.Contains(p,StringComparer.OrdinalIgnoreCase));
        if(!FinishCut()||!valid){
            Desk.Notify("剪贴板或原整理位置已变化，请重新剪切。");
            return;
        }
        if(source!=Model)Desk.Place(files,Model,-1,true,null,true);
        SelectResults(files,ResultFocused);
    }
    internal void MenuFileCommand(FileAction action,string[] captured){
        if(Desk.Closing||!Desk.LiveSourcesAllowed||(!Loose&&!Desk.Data.Boxes.Contains(Model)))return;
        // Menu commands can run after a refresh. Never act on a later selection.
        if(captured!=null&&captured.Length!=0){
            var order=new HashSet<string>(CommandOrder(),StringComparer.OrdinalIgnoreCase);
            if(!captured.All(order.Contains))return;
        }
        // A popup can temporarily own focus. Let it close before opening an
        // inline editor or choosing the next selection in the target view.
        if(!Desk.Testing&&(action==FileAction.NewFolder||action==FileAction.NewText||
           action==FileAction.NewMarkdown||action==FileAction.Paste||action==FileAction.PasteLink)){
            var layout=Desk.Data;
            string source=Loose?null:Model.Source;
            bool paste=action==FileAction.Paste||action==FileAction.PasteLink;
            uint sequence=paste?GetClipboardSequenceNumber():0;
            Desk.Post(delegate{
                if(Desk.Data!=layout||Desk.Closing||!Desk.LiveSourcesAllowed||!IsVisible||Desk.Busy||
                   (!Loose&&(!layout.Boxes.Contains(Model)||!Desk.Eq(source,Model.Source))))return;
                if(paste&&sequence!=GetClipboardSequenceNumber()){
                    Desk.Notify("剪贴板已更新，请重新粘贴。");return;
                }
                if(!NativeLayer.DesktopOrAppHasFocus())return;
                Desk.Guard(delegate{
                    if(!Folded)FocusFiles();
                    ExecuteFileKey(action,captured);
                });
            });
            return;
        }
        ExecuteFileKey(action,captured);
    }
}
