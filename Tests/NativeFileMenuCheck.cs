using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;

// No application startup, real desktop item selection, TrackPopupMenuEx or
// InvokeCommand. The only filesystem fixtures are in a fresh private directory.
internal static class NativeFileMenuCheck
{
    [ComImport,Guid("000214F9-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        void GetPath(); void GetIDList(); void SetIDList(); void GetDescription(); void SetDescription();
        void GetWorkingDirectory(); void SetWorkingDirectory(); void GetArguments(); void SetArguments();
        void GetHotKey(); void SetHotKey(); void GetShowCmd(); void SetShowCmd(); void GetIconLocation();
        void SetIconLocation(); void SetRelativePath(); void Resolve();
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }

    static void WriteLink(string target,string path)
    {
        var link=(IShellLinkW)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"),true));
        try
        {
            link.SetPath(target);
            ((IPersistFile)link).Save(path,true);
        }
        finally { Marshal.ReleaseComObject(link); }
    }

    [STAThread] public static int Main()
    {
        var home=Path.Combine(Path.GetTempPath(),"Vesperfold.MenuCheck."+Guid.NewGuid().ToString("N"));
        var folder=Path.Combine(home,"Folder");
        var first=Path.Combine(home,"临时 & sample.txt");
        var second=Path.Combine(home,"another.txt");
        var nested=Path.Combine(folder,"another.txt");
        var link=Path.Combine(home,"shortcut.lnk");
        try
        {
            Desk.Testing=true;
            if (IntPtr.Size!=8 || System.Windows.Forms.Application.OleRequired()!=ApartmentState.STA)
                throw new InvalidOperationException("Expected x64 STA");
            Directory.CreateDirectory(folder);
            File.WriteAllText(first,"one");
            File.WriteAllText(second,"two");
            File.WriteAllText(nested,"three");
            WriteLink(first,link);
            NativeFileMenu.Verify(first,second,nested,folder,link);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine("FAIL "+error); return 1; }
        finally
        {
            foreach (var path in new[]{link,first,second,nested}) if (File.Exists(path)) File.Delete(path);
            if (Directory.Exists(folder)) Directory.Delete(folder);
            if (Directory.Exists(home)) Directory.Delete(home);
        }
    }
}

internal static partial class NativeFileMenu
{
    [DllImport("user32")] static extern bool IsMenu(IntPtr handle);
    [DllImport("user32")] static extern uint GetMenuItemID(IntPtr menu,int position);
    [DllImport("user32")] static extern uint GetMenuState(IntPtr menu,uint item,uint flags);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetMenuString(
        IntPtr menu,uint id,StringBuilder buffer,int capacity,uint flags);

    static int checks;
    static void Check(bool ok,string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        Console.WriteLine("PASS "+label);
        checks++;
    }

    // Route menu messages to managed doubles only. Do not ask any installed
    // shell extension to display a submenu, draw a control, or execute a verb.
    sealed partial class Session
    {
        sealed class Handler : IContextMenu2,IContextMenu3
        {
            internal int Calls2,Calls3;
            public void QueryContextMenu() { throw new NotSupportedException(); }
            public void InvokeCommand() { throw new NotSupportedException(); }
            public void GetCommandString() { throw new NotSupportedException(); }
            public void HandleMenuMsg() { throw new NotSupportedException(); }
            public int HandleMenuMsg(uint msg,IntPtr w,IntPtr l) { Calls2++; return 0; }
            public int HandleMenuMsg2(uint msg,IntPtr w,IntPtr l,out IntPtr result)
            {
                Calls3++;
                result=(IntPtr)123;
                return 0;
            }
        }
        internal void VerifyRouting()
        {
            var handler=new Handler();
            menu2=handler;menu3=handler;Tracking=true;
            bool handled=false;
            foreach (int msg in new[]{InitPopup,MeasureItem,DrawItem,MenuChar})
            {
                handled=false;
                var result=Message(IntPtr.Zero,msg,IntPtr.Zero,IntPtr.Zero,ref handled);
                Check(handled && result==(IntPtr)123,"IContextMenu3 LRESULT "+msg.ToString("X"));
            }
            handled=false;
            Message(IntPtr.Zero,DrawItem,(IntPtr)7,IntPtr.Zero,ref handled);
            Check(!handled && handler.Calls3==4 && handler.Calls2==0,"skip unrelated controls and duplicate handlers");
            menu3=null;
            Message(IntPtr.Zero,MenuChar,IntPtr.Zero,IntPtr.Zero,ref handled);
            Check(!handled && handler.Calls2==0,"WM_MENUCHAR needs IContextMenu3");
            var answer=Message(IntPtr.Zero,MeasureItem,IntPtr.Zero,IntPtr.Zero,ref handled);
            Check(handled && handler.Calls2==1 && answer==(IntPtr)1,"legacy IContextMenu2 fallback");
            Tracking=false;
        }
    }

    static void VerifyOne(string label,string[] files,bool rename,bool extended=false)
    {
        var session=new Session();
        IntPtr handle;
        using (session)
        {
            var watch=System.Diagnostics.Stopwatch.StartNew();
            bool built=session.Build(IntPtr.Zero,files,true,extended);
            Check(built,label+" Shell binding and QueryContextMenu ("+watch.ElapsedMilliseconds+" ms)");
            handle=session.Menu;
            int rows=GetMenuItemCount(handle);
            Check(IsMenu(handle) && rows>2 && session.Rename==rename,label+" HMENU and rename policy");
            Check(session.ShellId(First) && session.ShellId(First+session.Count-1) &&
                !session.ShellId(First+session.Count) && !session.ShellId(0) &&
                !session.ShellId(Organize) && !session.ShellId(UInt32.MaxValue),label+" command bounds");
            var point=new Point{X=-1840,Y=76};
            var request=session.Command(IntPtr.Zero,First+session.Count-1,point);
            Check(request.Verb==request.VerbW && request.Verb.ToInt64()==session.Count-1 &&
                request.Location.X==point.X && request.Location.Y==point.Y &&
                session.Command(IntPtr.Zero,First,point).Verb==IntPtr.Zero,label+" zero-based verbs and signed screen point");
            uint separator=GetMenuState(handle,(uint)rows-2,0x400);
            var text=new StringBuilder(128);
            Check(separator!=UInt32.MaxValue && (separator&0x800)!=0 &&
                GetMenuItemID(handle,rows-1)==Organize &&
                GetMenuString(handle,Organize,text,text.Capacity,0)>0 && text.ToString()==Extra,
                label+" single trailing organizer entry");
            int extra=0;
            bool foundRename=false,foundCut=false,foundCopy=false;
            for (int i=0;i<rows;i++)
            {
                uint id=GetMenuItemID(handle,i);
                if (id==Organize) extra++;
                if (rename && !foundRename && session.IsRename(id)) foundRename=true;
                if (rename && session.ShellId(id)){
                    string verb=session.CommandVerb(id);
                    foundCut|=verb=="cut";
                    foundCopy|=verb=="copy";
                }
            }
            Check(extra==1 && (!rename || foundRename),label+" canonical rename lookup and unique app ID");
            if (rename)Check(foundCut&&foundCopy,label+" canonical Shell cut and copy commands");
            bool handled=false;
            session.Message(IntPtr.Zero,InitPopup,handle,IntPtr.Zero,ref handled);
            Check(!handled && !session.Tracking,label+" no idle menu dispatch");
        }
        session.Dispose();
        Check(!IsMenu(handle) && session.Menu==IntPtr.Zero,label+" native resources released");
    }

    internal static void Verify(string first,string second,string nested,string folder,string link)
    {
        Check(Marshal.SizeOf(typeof(InvokeInfo))==104,"x64 CMINVOKECOMMANDINFOEX layout");
        Point position;
        Check(MenuLocation(new System.Drawing.Point(-1789,364),out position)&&position.X==-1789&&position.Y==364,
            "keyboard menu uses signed screen coordinates without querying the pointer");
        using (var test=new Session()) test.VerifyRouting();
        VerifyOne("Unicode file",new[]{first},true);
        VerifyOne("folder",new[]{folder},true);
        VerifyOne("shortcut",new[]{link},true);
        VerifyOne("extended shortcut",new[]{link},true,true);
        VerifyOne("same folder selection",new[]{first,second},false);
        VerifyOne("Recycle Bin namespace item",new[]{Desk.Bin},false);
        VerifyOne("Computer namespace item",new[]{Desk.Computer},false);
        using (var mixed=new Session())
            Check(!mixed.Build(IntPtr.Zero,new[]{second,nested},false,false),"different parents, identical names, no partial selection");
        using (var duplicate=new Session())
            Check(!duplicate.Build(IntPtr.Zero,new[]{first,first},true,false),"duplicate item rejected");
        using (var missing=new Session())
            Check(!missing.Build(IntPtr.Zero,new[]{first+".missing"},true,false),"missing file rejected");
        using (var empty=new Session())
            Check(!empty.Build(IntPtr.Zero,new string[0],false,false),"empty selection rejected");
        Check(File.ReadAllText(first)=="one" && File.ReadAllText(second)=="two" &&
            File.ReadAllText(nested)=="three" && File.Exists(link),"all fixture files unchanged");
        Console.WriteLine("COMPLETE "+checks);
    }
}
