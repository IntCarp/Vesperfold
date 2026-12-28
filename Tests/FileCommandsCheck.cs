using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

// This file compiles with LocalFiles.cs only. Clipboard resolves to this
// in-memory adapter. Dialogs never displays a prompt or confirms recycling.
internal static class Clipboard {
    internal static IDataObject Data;
    internal static string Text;
    internal static bool Refuse;
    internal static int BusyWrites;
    internal static int Reads;
    internal static void SetText(string text){Text=text;Data=null;}
    internal static void SetDataObject(object value,bool persist){
        if(BusyWrites>0){
            BusyWrites--;
            throw new System.Runtime.InteropServices.COMException("locked",unchecked((int)0x800401D0));
        }
        if(Refuse)throw new IOException("busy clipboard");
        Data=(IDataObject)value;Text=null;
    }
    internal static IDataObject GetDataObject(){Reads++;return Data;}
}

internal static class Dialogs {
    internal static int Selection;
    internal static string Next,Initial,Message,Title;
    internal static bool Accept=true;
    internal static Action Before;
    internal static string Ask(string title,string initial,int selectLength=-1){
        Initial=initial;Selection=selectLength;
        return Next;
    }
    internal static bool Notice(string title,string message,string action=null,bool disk=false){
        Title=title;Message=message;
        if(action==null||title=="移到回收站")return false;
        var run=Before;Before=null;if(run!=null)run();
        return Accept;
    }
}

internal static class Desk {
    internal static string Root;
    internal static int UI,Refresh;
    internal static string Old,New;
    internal static bool Local(string p){
        return !String.IsNullOrEmpty(p)&&Path.IsPathRooted(p)&&
            Path.GetFullPath(p).StartsWith(Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    }
    internal static string Label(string file){return Path.GetFileName(file);}
    internal static void Renamed(string before,string after){Old=before;New=after;}
    internal static void AfterFile(){
        if(UI!=Thread.CurrentThread.ManagedThreadId)throw new InvalidOperationException("UI thread expected");
        Refresh++;
    }
    internal static void Notify(string message){}
}

internal static class FileCommandsCheck {
    static int checks,callbackCount;
    static string[] result;
    static bool callbackAfterRefresh;
    static string folder,dest;
    static void Check(bool ok,string name){
        if(!ok)throw new InvalidOperationException(name+" ["+Dialogs.Title+"] "+Dialogs.Message);
        checks++;Console.WriteLine("PASS "+name);
    }
    static bool Execute(FileAction action,string where,params string[] selected){
        result=null;callbackCount=0;callbackAfterRefresh=false;
        Dialogs.Message=Dialogs.Title="";
        int revision=Desk.Refresh;
        bool accepted=LocalFiles.Execute(action,selected,where,delegate(string[] paths){
            result=paths;callbackCount++;
            callbackAfterRefresh=Desk.Refresh>revision&&Thread.CurrentThread.ManagedThreadId==Desk.UI;
        });
        var limit=DateTime.UtcNow.AddSeconds(10);
        while(LocalFiles.Copying&&DateTime.UtcNow<limit){
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
            Thread.Sleep(2);
        }
        if(LocalFiles.Copying)throw new TimeoutException("copy worker");
        return accepted;
    }
    static bool Created(params string[] paths){
        return result!=null&&result.SequenceEqual(paths)&&callbackCount==1&&callbackAfterRefresh;
    }
    static void SetPayload(string[] files,int? effect){
        var data=new DataObject();
        data.SetData(DataFormats.FileDrop,files);
        if(effect.HasValue)data.SetData("Preferred DropEffect",new MemoryStream(BitConverter.GetBytes(effect.Value)));
        Clipboard.Data=data;
    }
    static void Run(){
        Desk.UI=Thread.CurrentThread.ManagedThreadId;
        Dispatcher.CurrentDispatcher.VerifyAccess();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        folder=Directory.CreateDirectory(Path.Combine(Desk.Root,"source")).FullName;
        dest=Directory.CreateDirectory(Path.Combine(Desk.Root,"target")).FullName;
        string first=Path.Combine(folder,"报告.v1.txt"),other=Path.Combine(folder,"data.txt");
        File.WriteAllText(first,"original");File.WriteAllText(other,"second");
        Check(!Execute(FileAction.Copy,null)&&Clipboard.Data==null,"no selection leaves clipboard untouched");
        Check(!Execute(FileAction.Cut,null,first,"shell:RecycleBinFolder")&&Clipboard.Data==null,
            "mixed cuts cannot partially rewrite clipboard");
        Check(!Execute(FileAction.Recycle,null,"shell:MyComputerFolder",first)&&File.Exists(first),
            "mixed system and disk selection never deletes a subset");
        Check(!Execute(FileAction.Rename,null,first,other),"rename requires one file");
        Check(!Execute(FileAction.Copy,null,Path.Combine(folder,"missing.txt"))&&Clipboard.Data==null,
            "missing source does not produce a clipboard success");
        Clipboard.Refuse=true;
        Check(!Execute(FileAction.Cut,null,first)&&Clipboard.Data==null,"clipboard contention rejects cut");
        Clipboard.Refuse=false;
        Clipboard.BusyWrites=1;
        Check(Execute(FileAction.Copy,null,first)&&Clipboard.BusyWrites==0&&Clipboard.Data!=null,
            "brief clipboard contention retries the copy");
        Clipboard.BusyWrites=8;
        Check(!Execute(FileAction.Cut,null,first)&&Clipboard.BusyWrites>0&&Dialogs.Message.Contains("剪贴板"),
            "persistent clipboard contention stops with a readable error");
        Clipboard.BusyWrites=0;
        Check(Execute(FileAction.CopyPath,null,first,first,other)&&Clipboard.Text==first+Environment.NewLine+other,
            "copy paths keeps order and removes duplicates");
        Check(!Execute(FileAction.Paste,folder)&&result==null,"text clipboard never creates files");
        int reads=Clipboard.Reads;
        Check(!Execute(FileAction.Paste,null)&&Clipboard.Reads==reads,"invalid target never reads clipboard");
        SetPayload(new[]{first},0x100);
        Check(!Execute(FileAction.Paste,dest)&&!Directory.EnumerateFileSystemEntries(dest).Any(),
            "invalid drop effect cannot move or create files");
        SetPayload(new[]{first},null);
        string copy=Path.Combine(dest,"报告.v1.txt");
        Check(Execute(FileAction.Paste,dest)&&Created(copy)&&File.ReadAllText(copy)=="original"&&File.Exists(first),
            "plain file drop defaults to a copy and selects the completed target on the UI thread");
        SetPayload(new[]{first},5);
        string copiedAgain=Path.Combine(dest,"报告.v1 (2).txt");
        Check(Execute(FileAction.Paste,dest)&&Created(copiedAgain)&&File.Exists(first),
            "Explorer copy and link flags copy without overwrite");
        Check(Execute(FileAction.Copy,null,first,other,first)&&Clipboard.Data.GetDataPresent(DataFormats.FileDrop,false),
            "copy offers Windows file drop data");
        string one=Path.Combine(folder,"报告.v1 (2).txt"),two=Path.Combine(folder,"data (2).txt");
        Check(Execute(FileAction.Paste,folder)&&Created(one,two)&&File.ReadAllText(one)=="original"&&File.ReadAllText(two)=="second",
            "multi-file paste in the same folder numbers new copies");
        Check(Execute(FileAction.Cut,null,first)&&File.Exists(first),"cut has no immediate disk effect");
        Check(Execute(FileAction.Paste,folder)&&Created(first)&&File.Exists(first)&&Desk.Old==null&&Dialogs.Title=="",
            "same-folder cut returns the existing path without a physical move");
        Check(!Execute(FileAction.Paste,dest)&&File.Exists(first)&&File.ReadAllText(copy)=="original",
            "same-name cut destination cannot replace an existing file");
        Dialogs.Accept=false;
        Execute(FileAction.Cut,null,other);
        Execute(FileAction.Paste,dest);
        Check(File.Exists(other)&&result==null,"cancelled move leaves file and selection unchanged");
        Dialogs.Accept=true;
        string moved=Path.Combine(dest,"data.txt");
        Check(Execute(FileAction.Paste,dest)&&Created(moved)&&!File.Exists(other)&&File.ReadAllText(moved)=="second"&&
            Desk.Old==other&&Desk.New==moved,"confirmed same-drive cut updates references and selects target");
        Check(Execute(FileAction.Cut,null,moved,one)&&!Execute(FileAction.Paste,dest)&&result==null&&File.Exists(one)&&
              File.ReadAllText(copiedAgain)=="original","mixed cut cannot overwrite a previously numbered copy");
        string movedTwo=Path.Combine(dest,Path.GetFileName(two));
        Check(Execute(FileAction.Cut,null,moved,two)&&Execute(FileAction.Paste,dest)&&Created(moved,movedTwo)&&
              !File.Exists(two)&&File.ReadAllText(movedTwo)=="second"&&File.ReadAllText(moved)=="second"&&
              Desk.Old==two&&Desk.New==movedTwo,
            "confirmed mixed cut handles items already in the destination");
        string duplicate=Path.Combine(folder,"data.txt");
        File.WriteAllText(duplicate,"different");
        Check(Execute(FileAction.Cut,null,duplicate,moved)&&!Execute(FileAction.Paste,dest)&&File.Exists(duplicate)&&File.ReadAllText(moved)=="second",
            "conflicting cuts reject the whole selection before moving");
        Dialogs.Next="报告.v2.txt";
        string renamed=Path.Combine(folder,Dialogs.Next);
        Check(Execute(FileAction.Rename,null,first)&&Created(renamed)&&File.Exists(renamed)&&!File.Exists(first)&&
            Desk.New==renamed&&Dialogs.Selection=="报告.v1".Length,"F2 selects only the stem and reports the renamed path");
        Dialogs.Next="report.md";Dialogs.Accept=false;
        Execute(FileAction.Rename,null,renamed);
        Check(Dialogs.Message.Contains("扩展名")&&result==null&&File.Exists(renamed),"extension change is highlighted before confirmation");
        Dialogs.Accept=true;
        Dialogs.Next="..\\escape";
        Check(!Execute(FileAction.Rename,null,renamed)&&File.Exists(renamed),"rename cannot leave the source directory");
        string dot=Path.Combine(folder,".config");
        File.WriteAllText(dot,"test");Dialogs.Next=null;
        Execute(FileAction.Rename,null,dot);
        Check(Dialogs.Selection==".config".Length&&File.Exists(dot),"dotfile and cancelled rename");
        Dialogs.Next="docs.1";
        string dir=Path.Combine(dest,Dialogs.Next);
        Check(Execute(FileAction.NewFolder,dest)&&Created(dir)&&Directory.Exists(dir),"new folder notifies selection once");
        Dialogs.Next="docs.2";
        string dir2=Path.Combine(dest,Dialogs.Next);
        Check(Execute(FileAction.Rename,null,dir)&&Created(dir2)&&Dialogs.Selection=="docs.1".Length,
            "dotted directory name remains selected in full");
        Dialogs.Next="note";
        string note=Path.Combine(dir2,"note.txt");
        Check(Execute(FileAction.NewText,dir2)&&Created(note)&&File.Exists(note)&&Dialogs.Initial.EndsWith(".txt")&&
            Dialogs.Selection==Dialogs.Initial.Length-4,"new text preserves extension and reports created path");
        Check(!Execute(FileAction.NewText,dir2)&&File.Exists(note)&&result==null,"new text cannot overwrite a namesake");
        Dialogs.Next="CON";
        Check(!Execute(FileAction.NewFolder,dir2)&&result==null,"device names are rejected");
        Dialogs.Next="race.txt";
        string race=Path.Combine(dir2,"race.txt");
        Dialogs.Before=()=>File.WriteAllText(race,"keep this");
        Check(!Execute(FileAction.NewText,dir2)&&File.ReadAllText(race)=="keep this"&&result==null,
            "late-arriving destination is not overwritten after confirmation");
        Execute(FileAction.Copy,null,dir2);
        Check(!Execute(FileAction.Paste,dir2)&&result==null,"a folder cannot be copied into itself");
        Check(Execute(FileAction.Paste,folder)&&Created(Path.Combine(folder,"docs.2"))&&
            File.Exists(Path.Combine(folder,"docs.2","note.txt")),"folder copy commits the resulting tree");
        Execute(FileAction.Cut,null,dir2,note);
        Check(!Execute(FileAction.Paste,folder)&&File.Exists(note),"nested moves cannot remove parent before child");
        Execute(FileAction.Recycle,null,dir2,note);
        Check(Dialogs.Title=="文件操作"&&File.Exists(note),"nested recycle selection is refused");
        Execute(FileAction.Recycle,null,note);
        Check(Dialogs.Title=="移到回收站"&&Dialogs.Message.Contains(note)&&File.Exists(note)&&result==null,
            "delete displays the actual target and the fixture always cancels it");
        var guard=new ShellRecycleGuard();
        Check(guard.PreDeleteItem(0,IntPtr.Zero)<0&&guard.PreDeleteItem(0x80,IntPtr.Zero)==0,
            "the shell progress sink vetoes permanent deletion");
        guard.PostDeleteItem(0,IntPtr.Zero,0,IntPtr.Zero);
        Check(!guard.Recycled,"a success code without a recycled item is not reported as deletion");
        Execute(FileAction.Cut,null,note);
        string link=Path.Combine(dest,"note.txt - 快捷方式.lnk");
        Check(Execute(FileAction.PasteLink,dest)&&Created(link)&&File.Exists(note)&&File.Exists(link),
            "paste shortcut never moves a cut source");
        Dialogs.Next="别名";
        string newLink=Path.Combine(dest,"别名.lnk");
        Check(Execute(FileAction.Rename,null,link)&&Created(newLink)&&File.Exists(newLink)&&File.Exists(note),
            "shortcut rename preserves the .lnk extension and target");
        Execute(FileAction.Recycle,null,newLink);
        Check(Dialogs.Title=="移到回收站"&&Dialogs.Message.Contains(newLink)&&File.Exists(newLink)&&File.Exists(note),
            "shortcut recycle confirmation addresses only the link and is cancelled");
        Check(!LocalFiles.Copying,"all asynchronous copies have finished");
    }
    [STAThread] public static int Main(){
        string parent=Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\');
        string id="Vesperfold.Files."+Guid.NewGuid().ToString("N");
        Desk.Root=Path.Combine(parent,id);
        if(Directory.Exists(Desk.Root)||File.Exists(Desk.Root))throw new IOException("fixture path collision");
        Directory.CreateDirectory(Desk.Root);
        try{Run();Console.WriteLine("COMPLETE "+checks);return 0;}
        catch(Exception e){Console.Error.WriteLine("FAIL "+e);return 1;}
        finally{
            if(!LocalFiles.Copying&&Path.GetFullPath(Desk.Root)==Path.Combine(parent,id)&&
                (File.GetAttributes(Desk.Root)&FileAttributes.ReparsePoint)==0)
                Directory.Delete(Desk.Root,true);
        }
    }
}
