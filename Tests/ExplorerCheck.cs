using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Threading;

// A private in-memory clipboard. No live clipboard writes, input registration,
// on-screen windows or use of the actual user's Desktop directory.
internal static class Clipboard {
    internal static IDataObject Data;
    internal static void SetDataObject(object item,bool copy){Data=(IDataObject)item;}
    internal static IDataObject GetDataObject(){return Data;}
    internal static void SetText(string text){Data=new DataObject(DataFormats.UnicodeText,text);}
}
internal static class ExplorerCheck {
    [STAThread] public static int Main(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        try{Desk.ExplorerTests();return 0;}
        catch(Exception ex){Console.Error.WriteLine("FAIL "+ex);return 1;}
        finally{app.Shutdown();}
    }
}

internal sealed partial class Frame {
    internal bool Marked(string path){
        var tile=tiles.Children.OfType<Border>().First(t=>Desk.Eq((string)t.Tag,path));
        var content=(Grid)tile.Child;
        return tile.Opacity==1&&content.Children[0].Opacity<.9&&content.Children.OfType<TextBlock>().All(t=>t.Opacity==1);
    }
    internal string[] Picked(){return Selection();}
    internal void RecallKey(bool redo){RecallCommand(redo);}
    internal bool MatchingQuery {get{return HasFrameQuery;}}
    internal void RestrictQuery(string text){if(!FrameSearching)ToggleFrameSearch();frameQuery.Text=text;}
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool PostMessageW(IntPtr window,int msg,IntPtr w,IntPtr l);
    internal static bool SimulateForeignCopy(){
        // Deliver the notification to the actual message-only listener,
        // while using the test clipboard and a deliberately different sequence.
        if(!Desk.Testing||pendingCut==null||cutListener!=null)return false;
        Clipboard.SetText("new clipboard owner");
        cutSequence=GetClipboardSequenceNumber()^0x80000000u;
        cutListener=new CutListener();
        if(!PostMessageW(cutListener.Handle,0x31D,IntPtr.Zero,IntPtr.Zero))return false;
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
        return pendingCut==null&&cutListener==null&&
            (string)Clipboard.Data.GetData(DataFormats.UnicodeText)=="new clipboard owner";
    }
    internal void RunAction(FileAction action){ExecuteFileKey(action);}
    internal void EscapeFiles(){CancelFileSelection();}
    internal void SetZoom(int delta){ZoomIcons(delta);}
    internal void CommitText(string text){
        if(!EditingName)throw new InvalidOperationException("name editor expected");
        renameField.Text=text;
        var key=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this),Environment.TickCount,Key.Return){
            RoutedEvent=Keyboard.PreviewKeyDownEvent};
        renameField.RaiseEvent(key);
        if(!key.Handled||EditingName)throw new InvalidOperationException("rename not completed");
    }
    internal void FileMenuOperation(string file,string label){
        var root=MenuFor(file);
        var submenu=root.Items.OfType<MenuItem>().First(x=>x.Header.ToString()=="文件操作");
        var item=submenu.Items.OfType<MenuItem>().Single(x=>x.Header.ToString()==label);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,item));
    }
}

internal static partial class Desk {
    static int explorerAssertions;
    static void Expect(bool condition,string label){
        if(!condition)throw new InvalidOperationException(label);
        Console.WriteLine("PASS "+label);
        explorerAssertions++;
    }
    static void DrawViews(){
        foreach(var f in windows){
            if(f.Left>=-10000||f.Top>=-10000||f.ShowActivated)throw new InvalidOperationException("unsafe preview");
            if(!f.IsVisible)f.Show();
            f.UpdateLayout();
        }
        ui.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
        if(windows.Any(f=>f.IsActive||f.Left>=-10000||f.Top>=-10000))throw new InvalidOperationException("visible preview");
    }
    static void DuplicateFixture(Frame origin,Box target,string original,bool shortcut){
        var drag=new IconDrag(new[]{original},origin.Model,origin);
        var payload=drag.Payload();
        var modes=DragDropEffects.Copy|DragDropEffects.Link|DragDropEffects.Move;
        var expected=shortcut?DragDropEffects.Link:DragDropEffects.Copy;
        drag.SetModifiers(DragDropKeyStates.ControlKey|(shortcut?DragDropKeyStates.ShiftKey:0));
        Expect(drag.Match(payload,modes,target)==expected,"duplicate validates local source and modifiers");
        if(target==null)drag.AcceptDesktop(PX(510),PX(490));
        else drag.AcceptFrame(target,null,false);
        var apply=drag.Finish(expected,null);
        if(apply==null)throw new InvalidOperationException("expected duplicate command");
        apply();apply();
        DateTime end=DateTime.UtcNow.AddSeconds(10);
        while(LocalFiles.Copying&&DateTime.UtcNow<end){
            ui.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
            System.Threading.Thread.Sleep(5);
        }
        if(LocalFiles.Copying)throw new TimeoutException("copy");
        DrawViews();
    }
    static void CutAndHistory(){
        var desk=Dirs[0];
        var external=Path.Combine(Home,"External");
        Directory.CreateDirectory(external);
        var source=Path.Combine(external,"Example.txt");
        var other=Path.Combine(desk,"Untouched.txt");
        File.WriteAllText(source,"source");
        File.WriteAllText(other,"other");
        var first=new Box{Name="First",W=PX(340),H=PX(300),ClearPanel=1};
        var second=new Box{Name="Second",W=PX(340),H=PX(300),ClearPanel=1};
        first.Items.Add(source);second.Items.Add(other);
        Data=new Layout{Managed=true,DesktopSize=1};Data.Boxes.AddRange(new[]{first,second});
        Reconcile();Refresh();DrawViews();
        var a=windows.Single(f=>f.Model==first);var b=windows.Single(f=>f.Model==second);
        var icons=IconFrames().First();
        a.MoveCommandCursor(source,ModifierKeys.None,false);
        a.RunAction(FileAction.Cut);
        Expect(a.Marked(source)&&Frame.CutMarked(source),"cut visibly dims the selected tile");
        Expect(Clipboard.Data.GetDataPresent(LocalFiles.LayoutCut,false),"ordinary cuts include layout intent");
        a.EscapeFiles();
        Expect(!a.Marked(source)&&!Frame.CutMarked(source),"Escape cancels cut appearance");
        b.RunAction(FileAction.Paste);
        Expect(first.Items.Contains(source)&&!second.Items.Contains(source)&&File.Exists(source)&&
            !File.Exists(Path.Combine(desk,"Example.txt")),"stale tagged cut cannot become a disk move");
        a.FileMenuOperation(source,"剪切");
        b.RunAction(FileAction.Paste);DrawViews();
        Expect(first.Items.Count==0&&second.Items.Contains(source)&&File.Exists(source),"menu cut to keyboard paste preserves external path");
        Expect(!Frame.CutMarked(source)&&b.Picked().SequenceEqual(new[]{source}),"target is selected after virtual paste");
        Expect(CanRecall(false)&&!CanRecall(true),"drag or paste enables keyboard undo");
        b.RunAction(FileAction.Rename);
        Expect(b.EditingName,"F2 uses inline editor");
        b.CommitText("Changed.txt");DrawViews();
        string next=Path.Combine(external,"Changed.txt");
        Expect(File.Exists(next)&&!File.Exists(source)&&second.Items.Contains(next),"rename updates disk and layout");
        var undoName=b.MenuFor(null).Items.OfType<MenuItem>().Single(i=>i.InputGestureText=="Ctrl+Z");
        Expect((string)undoName.Header=="撤销重命名","menu explains the next undo action");
        undoName.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,undoName));DrawViews();
        Expect(File.Exists(source)&&!File.Exists(next)&&second.Items.Contains(source),"first Ctrl+Z undoes only the rename");
        undoName.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,undoName));DrawViews();
        Expect(second.Items.Contains(source)&&b.MenuFor(null).Items.OfType<MenuItem>()
            .Any(i=>i.InputGestureText=="Ctrl+Y"&&(string)i.Header=="重做重命名"),
            "stale undo menu command cannot apply to the previous step");
        Expect(b.Picked().SequenceEqual(new[]{source}),"rename undo keeps original selected");
        Data.Monitor.Enabled=true;Data.Locked=true;Data.Dbl=true;
        b.RecallKey(false);DrawViews();
        Expect(first.Items.Contains(source)&&!second.Items.Contains(source)&&File.Exists(source),"second Ctrl+Z undoes layout without moving files");
        Expect(a.Picked().SequenceEqual(new[]{source})&&b.Picked().Length==0,"Ctrl+Z selects the restored item across frames");
        Expect(Data.Monitor.Enabled&&Data.Locked&&Data.Dbl,"file undo leaves independent user preferences alone");
        a.RecallKey(true);DrawViews();
        Expect(second.Items.Contains(source)&&File.Exists(source),"Ctrl+Y restores the move");
        Expect(b.Picked().SequenceEqual(new[]{source}),"Ctrl+Y follows the move");
        b.RecallKey(true);DrawViews();
        Expect(second.Items.Contains(next)&&File.Exists(next),"redo rename follows the selected file");
        File.WriteAllText(source,"collision");
        bool stopped=false;
        try{Recall(false);}catch(IOException){stopped=true;}
        Expect(stopped&&File.ReadAllText(source)=="collision"&&File.ReadAllText(next)=="source"&&CanRecall(false),
            "undo refuses to overwrite a collision and leaves the step available");
        File.Delete(source);
        File.Move(next,next+".retained");
        File.WriteAllText(next,"replacement");
        Recall(false);
        Expect(!CanRecall(false)&&File.ReadAllText(next)=="replacement"&&!File.Exists(source),
            "undo never renames a different object at the old path");
        b.MoveCommandCursor(next,ModifierKeys.None,false);
        b.RunAction(FileAction.Cut);DesktopFileCommand(FileAction.Paste);DrawViews();
        Expect(Data.Loose.Contains(next)&&File.Exists(next)&&!File.Exists(Path.Combine(desk,"Changed.txt")),
            "keyboard cut and desktop menu paste use layout transfer");
        Recall(false);
        Expect(CanRecall(true),"undo can be redone");
        int start=second.Size;
        int count=undo.Count;
        b.SetZoom(45);b.SetZoom(45);
        Expect(second.Size==start&&undo.Count==count,"precision wheel does not zoom on sub-notch movement");
        b.SetZoom(30);DrawViews();
        Expect(second.Size==start+1&&first.Size==start&&!CanRecall(true),"Ctrl+wheel changes only its own view and clears redo");
        b.SetZoom(120);
        Expect(undo.Count==count+1,"at the zoom limit wheel creates no extra undo record");
        Recall(false);Expect(second.Size==start,"undo restores icon size");
        icons.SetZoom(-120);
        Expect(Data.DesktopSize==0&&second.Size==start,"desktop zoom independent of organizer");
        Expect(DesktopActions.WheelDelta(0x400,unchecked((ushort)-120),ModifierKeys.Control)==-120&&
            DesktopActions.WheelDelta(0x400,120,ModifierKeys.Control)==120&&
            DesktopActions.WheelDelta(0x800,120,ModifierKeys.Control)==0&&
            DesktopActions.WheelDelta(0x400,120,ModifierKeys.Shift)==0,
            "blank wheel accepts signed vertical Ctrl packets only");
        ZoomBlankFiles(null,120);DrawViews();
        Expect(Data.DesktopSize==1&&second.Size==start,"Ctrl+wheel over empty desktop reaches only managed desktop icons");
        ZoomBlankFiles(b,120);DrawViews();
        Expect(Data.DesktopSize==1&&second.Size==start+1,"Ctrl+wheel over transparent frame targets its own layout");
        Recall(false);DrawViews();
        Snapshot();Expect(!CanRecall(false)&&!CanRecall(true),"unrelated settings are not keyboard file history");
        b.RunAction(FileAction.NewFolder);DrawViews();
        var folder=Path.Combine(desk,"新建文件夹");
        Expect(Directory.Exists(folder)&&second.Items.Contains(folder)&&b.EditingName,"new folder immediately offers an inline name");
        b.CommitText("Renamed folder");DrawViews();
        Expect(Directory.Exists(Path.Combine(desk,"Renamed folder")),"new folder rename committed");
        Recall(false);
        Expect(Directory.Exists(folder)&&!CanRecall(false),"rename undo stops before the unrelated layout");
        b.RunAction(FileAction.NewFolder);DrawViews();
        Expect(Directory.Exists(folder+" (2)")&&b.EditingName,"default names avoid collisions without overwriting");
        b.CommitText("Another");DrawViews();
        var names=new[]{"A10.txt","A2.txt","A1.txt"}.Select(s=>Path.Combine(desk,s)).ToArray();
        var ordered=Catalog.Ordered(new Box{Sort=1},names);
        Expect(ordered.SequenceEqual(new[]{names[2],names[1],names[0]}),"Windows logical sort puts 2 before 10");
        Expect(Catalog.Ordered(new Box{Sort=0},names).SequenceEqual(names),"free arrangement retains exact order");
        b.MoveCommandCursor(next,ModifierKeys.None,false);
        b.RunAction(FileAction.Cut);
        Expect(Frame.SimulateForeignCopy()&&!b.Marked(next),"Windows clipboard notification retires dimming and releases listener");
        b.RunAction(FileAction.Cut);
        b.RunAction(FileAction.Rename);
        b.CommitText("Moved.txt");DrawViews();
        Expect(!Frame.CutMarked(next),"F2 on a cut item retires its obsolete clipboard entry");
        Recall(false);DrawViews();
        var add=Path.Combine(external,"Drag in.txt");
        File.WriteAllText(add,"reference");
        Place(new[]{add},first,-1,true,null,true);DrawViews();
        Expect(first.Items.Contains(add),"external drag reference created");
        Recall(false);DrawViews();
        Expect(!All().Contains(add)&&File.Exists(add),"undo external drop removes only its reference");
        Recall(true);DrawViews();
        Expect(first.Items.Contains(add)&&File.ReadAllText(add)=="reference","redo external reference does not copy files");
        Recall(false);
        File.Move(add,add+".old");File.WriteAllText(add,"replacement");
        Recall(true);DrawViews();
        Expect(!All().Contains(add)&&!CanRecall(true),"never reattach a replacement file during redo");
        b.MoveCommandCursor(other,ModifierKeys.None,false);
        var clip=Clipboard.Data;
        DuplicateFixture(b,first,other,false);
        var copy=Path.Combine(desk,"Untouched (2).txt");
        Expect(File.ReadAllText(copy)=="other"&&first.Items.Contains(copy)&&a.Picked().Contains(copy)&&
            second.Items.Contains(other)&&!File.Exists(Path.Combine(desk,"Untouched (3).txt")),
            "Ctrl+drag creates one numbered copy in the receiving frame and selects it");
        DuplicateFixture(a,null,copy,true);
        var link=Directory.GetFiles(desk,"*.lnk").Single();
        Expect(Data.Loose.Contains(link)&&Data.Spots.Any(s=>Eq(s.File,link))&&first.Items.Contains(copy)&&
            File.Exists(copy)&&new FileInfo(link).Length>0,"Ctrl+Shift+drag creates a shortcut at the desktop drop position");
        Expect(Clipboard.Data==clip&&!CanRecall(false)&&!CanRecall(true),"modifier drops leave clipboard intact and fence off disk edits");
        var map=new Box{Name="Map",Kind="map",Source=external,W=PX(340),H=PX(300),Filter="图片"};
        Data.Boxes.Add(map);Data.SearchButton=true;
        Refresh();Reload(map);DrawViews();
        var m=windows.Single(f=>f.Model==map);
        m.RestrictQuery("unmatched query");
        m.RunAction(FileAction.NewFolder);DrawViews();
        Expect(m.EditingName&&!m.MatchingQuery&&String.IsNullOrEmpty(map.Filter),
            "new folder in a filtered mapped view is visible and ready to rename");
        m.CommitText("New in map");DrawViews();
        Expect(Directory.Exists(Path.Combine(external,"New in map")),"new folder name stays in the mapped directory");
        Expect(File.ReadAllText(other)=="other"&&File.ReadAllText(next)=="replacement","unrelated files unchanged");
        Expect(!File.Exists(Config)&&Actions==null,"no settings writes or input listener");
    }
    internal static void ExplorerTests(){
        Testing=true;ui=Dispatcher.CurrentDispatcher;
        using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))Scale=g.DpiX/96.0;
        Home=Path.Combine(Path.GetTempPath(),"Vesperfold.ExplorerTest."+Guid.NewGuid().ToString("N"));
        Dirs=new[]{Path.Combine(Home,"Desktop"),Path.Combine(Home,"Public")};
        if(Directory.Exists(Home))throw new IOException("existing fixture");
        Directory.CreateDirectory(Dirs[0]);Directory.CreateDirectory(Dirs[1]);
        try{CutAndHistory();}
        finally{
            Frame.ForgetCut();EndPasteTargets();
            foreach(var frame in windows)frame.Close();
            windows.Clear();
            Directory.Delete(Home,true);
        }
        Console.WriteLine("COMPLETE "+explorerAssertions);
    }
}
