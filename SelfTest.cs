using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Threading;

internal static class SelfTest {
    static readonly string Home=Path.Combine(Desk.Home,"preview-v3");
    static StreamWriter log;
    static int checks;
    static bool menuRendered,editorRendered;
    static void Check(bool v,string message){
        log.WriteLine((v?"PASS ":"FAIL ")+message);checks++;
        if(!v)throw new InvalidOperationException(message);
    }
    static void Pump(){Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));}
    static RenderTargetBitmap Snap(FrameworkElement obj,string name){
        obj.UpdateLayout();Pump();obj.UpdateLayout();
        int width=Desk.PX(obj.ActualWidth),height=Desk.PX(obj.ActualHeight);
        if(width<1||height<1)throw new InvalidOperationException("empty capture "+name);
        var bitmap=new RenderTargetBitmap(width,height,96*Desk.Scale,96*Desk.Scale,PixelFormats.Pbgra32);
        bitmap.Render(obj);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
        using(var fs=File.Create(Path.Combine(Home,name+".png")))png.Save(fs);
        log.WriteLine(name+" "+width+"x"+height);
        return bitmap;
    }
    static void Screen(Window w,string name){
        w.Left=-16000;w.Top=-16000;w.ShowActivated=false;w.Show();
        Snap(w,name);Check(w.ActualHeight<=SystemParameters.WorkArea.Height+.5 && w.ActualWidth<=SystemParameters.WorkArea.Width+.5,"fits work area "+name);
        w.Close();Pump();
    }
    static void RenderMenus(Frame frame){
        var m=frame.MenuFor(null);
        m.Measure(new Size(360,750));m.Arrange(new Rect(0,0,m.DesiredSize.Width,m.DesiredSize.Height));
        Snap(m,"menu");
        Check(m.Items.OfType<MenuItem>().Any(mi=>mi.Items.Count>=9),"frame filtering commands");
        menuRendered=true;
    }
    static void Visuals(List<Frame> windows){
        var models=Desk.Data.Boxes;
        Check(windows.Count==models.Count+(Desk.Data.Managed?1:0)+windows.Count(x=>x.Placed),"frame count "+windows.Count);
        Check(Desk.All().Distinct(StringComparer.OrdinalIgnoreCase).Count()==Desk.All().Count(),"unique desktop references "+Desk.All().Count());
        int id=0;
        foreach(var f in windows){
            f.ShowActivated=false;f.Left=-16000;f.Top=-16000;f.Show();
            var shot=Snap(f,"frame-"+(++id));
            if(f.Model!=null){
                byte[] data=new byte[4];shot.CopyPixels(new Int32Rect(0,0,1,1),data,4,0);
                Check(data[3]==0,"transparent outer corner "+id);
                shot.CopyPixels(new Int32Rect(shot.PixelWidth/2,Desk.PX(17),1,1),data,4,0);
                Check(data[3]>0,"header rendered "+id);
                bool start=f.Model.Fold;
                f.Toggle();Check(f.Model.Fold!=start,"toggle "+id);
                if(id==1)Snap(f,"opposite");
                f.Toggle();Check(f.Model.Fold==start,"restore "+id);
            }
            f.Hide();
        }
        var regular=windows.FirstOrDefault(x=>x.Model!=null&&x.Model.Regular&&x.Model.Items.Any());
        if(regular!=null){RenderMenus(regular);Screen(Rules.Preview(regular.Model),"rules");}
        if(models.Count>0){Screen(Editor.Preview(models.First()),"editor");editorRendered=true;}
        for(int i=0;i<4;i++)Screen(Hub.Preview(i),"home-"+i);
        Screen(Hub.Preview(0,998,574),"medium");
        Screen(Hub.Preview(0,640,480),"small");
        Screen(RuleList.Preview(),"rule-list");
        if(regular!=null){
            bool plain=Desk.Data.SimpleFrames;
            Desk.Data.SimpleFrames=true;regular.Build();regular.Show();Snap(regular,"minimal");regular.Hide();
            Desk.Data.SimpleFrames=plain;
        }
        // Keep the two system rows in the sample even when the imported groups have
        // more than 120 entries. A user file can also be called 回收站.
        var sample=new[]{Desk.Bin,Desk.Computer}.Concat(Desk.All().Where(p=>!Desk.Special(p)&&
            Desk.Label(p).IndexOf("回收站",StringComparison.CurrentCultureIgnoreCase)<0).Take(118));
        var finder=Finder.PreviewWindow(sample);finder.Show();
        var results=(ListBox)finder.FindName("Results");
        var until=DateTime.UtcNow.AddSeconds(10);
        while(results.Items.Count==0&&DateTime.UtcNow<until){Pump();Thread.Sleep(12);}
        for(int i=0;i<8;i++){Pump();Thread.Sleep(15);}
        Snap(finder,"search");
        Check(results.Items.Count>0,"desktop search populates");
        var field=(TextBox)finder.FindName("Query");field.Text="not-found-vesperfold-"+Guid.NewGuid();Pump();
        Check(results.Items.Count==0,"empty search");
        field.Text="回收站";Pump();Check(results.Items.Count==1,"search recycle bin");
        finder.Close();
    }
    static IEnumerable<T> Children<T>(DependencyObject root) where T:DependencyObject {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var child=VisualTreeHelper.GetChild(root,i);
            if(child is T)yield return (T)child;
            foreach(var sub in Children<T>(child))yield return sub;
        }
    }
    static void Click(Window w,Button action){
        action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();if(w.IsVisible)w.UpdateLayout();
    }
    static void EditorBounds(){
        var small=Editor.Preview(new Box{Name="新建整理框",Glyph=2,Tint=0},true,480);
        small.Show();small.UpdateLayout();Pump();
        var expander=Children<Button>(small).Single(x=>System.Windows.Automation.AutomationProperties.GetName(x)=="更多外观和排列设置");
        var submit=Children<Button>(small).Single(x=>x.IsDefault);
        double collapsed=small.ActualHeight;
        Click(small,expander);
        Snap(small,"expanded-small");
        double bottom=submit.TranslatePoint(new Point(0,submit.ActualHeight),small).Y;
        Check(small.ActualHeight<=480.5&&bottom<small.ActualHeight&&Children<ScrollViewer>(small).Any(x=>x.ScrollableHeight>0),"small screen expansion keeps Create action outside the scrollable area");
        foreach(int height in new[]{480,600,640,680,768}){
            var area=new Rect(0,-200,800,height);
            double start=area.Top+Math.Max(0,(height-collapsed)/2),actual=Math.Min(height,690);
            double y=Dialogs.VisibleTop(start,actual,area);
            Check(y>=area.Top&&y+actual<=area.Bottom,"expanded dialog stays inside "+height+" DIP work area");
        }
        Click(small,expander);
        Check(Math.Abs(small.ActualHeight-collapsed)<2,"collapse advanced section again");small.Close();
        string longName=new string('资',86);
        var mapped=new Box{Kind="map",Name=longName,Glyph=3,Tint=1};
        var edit=Editor.Preview(mapped);edit.Show();edit.UpdateLayout();Pump();
        var save=Children<Button>(edit).Single(x=>x.IsDefault);
        Check(save.IsEnabled,"long legacy folder title permits appearance-only edits");
        var slider=Children<Slider>(edit).First();slider.Value=48;Click(edit,save);
        Check(mapped.Caption==longName&&!mapped.Named&&mapped.Alpha!=72,"retain long source caption exactly on style save");
    }
    static void Themes(){
        var old=Desk.Data;
        bool day=Art.Day;
        try{
            var examples=new Layout();
            string[] titles={"办公与学习","游戏","影音播放","我的文件夹","云盘","创作与设计","常用工具"};
            int[] numbers={9,20,10,9,3,15,23};
            int[] colors={0,1,2,3,4,1,5};
            for(int i=0;i<titles.Length;i++){
                var b=new Box{Name=titles[i],List=i==3,Locked=i==3,Fold=i<3,Glyph=i,Tint=colors[i]};
                for(int n=0;n<numbers[i];n++)b.Items.Add("sample-"+i+"-"+n);
                examples.Boxes.Add(b);
            }
            for(int i=0;i<13;i++)examples.Loose.Add("loose-"+i);
            Desk.Data=examples;
            foreach(bool light in new[]{false,true}){
                string mode=light?"-day":"-night";
                Art.SetDay(light);examples.Day=light;
                Check(Art.Day==light&&Art.Theme[typeof(Button)]!=null,"theme loaded "+mode);
                Screen(Hub.Preview(0),"workspace"+mode);
                if(light)EditorBounds();
                Screen(Hub.Preview(3),"settings"+mode);
                examples.Dbl=true;examples.DblScope=light?2:1;
                Screen(Hub.Preview(3),"gesture"+mode);
                Screen(Hub.Preview(3,680,480),"gesture-small"+mode);
                examples.Dbl=false;examples.DblScope=0;
                var group=examples.Boxes[5];
                var draft=new Box{Name=Desk.SuggestedName(),Glyph=6,Tint=0};
                Screen(Editor.Preview(draft,true),"new"+mode);
                Screen(Editor.RenameDialog(group,true),"rename"+mode);
                Screen(Dialogs.NoticeWindow("解散整理框","确定解散整理框“创作与设计”吗？\n框中的 15 个项目会排到桌面左侧，原文件保留在原位。","解散",false,true),"notice"+mode);
                Screen(Dialogs.NoticeWindow("重命名","原路径\n示例文件夹\\练习.txt\n\n新路径\n示例文件夹\\创作笔记.txt","重命名",true,true),"confirm"+mode);
                Screen(Editor.Preview(group),"style"+mode);
                Screen(MeterPanel.Preview(),"monitor"+mode);
                var frame=new Frame(group);
                var menu=frame.MenuFor(null);
                menu.Measure(new Size(360,750));menu.Arrange(new Rect(0,0,menu.DesiredSize.Width,menu.DesiredSize.Height));
                Snap(menu,"menu"+mode);
                Check(menu.DesiredSize.Width>185&&menu.DesiredSize.Height<=SystemParameters.WorkArea.Height,"menu size "+mode);
                frame.Close();
                var sample=new Box{Name="本机",W=Desk.PX(260),H=Desk.PX(178),Glyph=6,Tint=0,Items=new List<string>{Desk.Bin,Desk.Computer}};
                examples.SearchButton=true;
                var filterBox=new Box{Name="创作资料",List=true,Glyph=3,Tint=1,W=Desk.PX(332),H=Desk.PX(183),
                    Items=new List<string>{"春季企划.docx","展览海报.png","春季插画.psd","参考清单.txt","春季配色.pdf","春季速写.jpg"}};
                var filter=new Frame(filterBox);
                filter.Build();filter.Show();Pump();
                Click(filter,Children<Button>(filter).Single(b=>(b.ToolTip as string)=="在此框内搜索"));
                var query=Children<TextBox>(filter).Single(t=>(t.Tag as string)=="FrameSearch");
                query.Text="春季";
                Snap(filter,"frame-search"+mode);
                Check(Children<TextBlock>(filter).Any(t=>t.Text=="4/6")&&filterBox.Items.Count==6,"inline search count and unchanged model "+mode);
                filter.Close();examples.SearchButton=false;
                var f=new Frame(sample);
                f.Build();f.Show();Snap(f,"group"+mode);
                sample.ClearPanel=sample.Borderless=1;sample.Items.Clear();f.Build();Pump();
                Check(Children<TextBlock>(f).Any(t=>t.Text=="拖到标题栏添加"),"transparent empty frame describes the drop target "+mode);
                var rest=Snap(f,"empty"+mode);
                f.DropFeedback(true);
                var over=Snap(f,"drop"+mode);
                f.DropFeedback(false);
                var again=Snap(f,"empty"+mode);
                int x=Desk.PX(132),y=Desk.PX(9);
                Check(Alpha(rest,x,y)==Alpha(again,x,y)&&Alpha(rest,x,y)<100&&Alpha(over,x,y)>175&&Alpha(over,x,Desk.PX(126))==0,
                    "highlight only header when dragging into transparent, borderless frame "+mode);
                f.Close();
                Screen(Finder.PreviewWindow(new[]{Desk.Bin,Desk.Computer}),"search"+mode);
            }
        }finally{Desk.Data=old;Art.SetDay(day);}
    }
    static int Alpha(RenderTargetBitmap bitmap,int x,int y){
        byte[] pixel=new byte[4];bitmap.CopyPixels(new Int32Rect(x,y,1,1),pixel,4,0);return pixel[3];
    }
    static void MonitorCases(){
        var old=Desk.Data;
        var cfg=new MonitorOptions();
        Check(!cfg.Enabled&&Desk.LiveMask(cfg,true,true)==0,"monitor defaults to no collection");
        cfg.Enabled=true;cfg.Mask=9;
        Check(Desk.LiveMask(cfg,true,true)==9&&Desk.LiveMask(cfg,true,false)==0&&Desk.LiveMask(cfg,false,true)==0,"only required sources while active and visible");
        cfg.Fold=true;Check(Desk.LiveMask(cfg,true,true)==0,"folded monitor stops sampling");
        cfg.Mask=0;cfg.Width=2;cfg.Alpha=-99;cfg.Period=60;cfg.X=Int32.MaxValue;cfg.Positioned=true;cfg.Normalize();
        Check(!cfg.Positioned&&cfg.Mask==3&&cfg.Width==230&&cfg.Alpha==13&&cfg.Period==2,"safe options from an invalid layout");
        var area=new System.Drawing.Rectangle(0,0,2560,1368);
        var boxes=new[]{new System.Drawing.Rectangle(2152,270,391,245),new System.Drawing.Rectangle(644,0,1228,54)};
        var pos=MeterPlacement.Choose(area,392,262,16,4,boxes);
        Check(area.Contains(pos)&&pos.X==2152&&pos.Y==0&&!boxes.Any(pos.IntersectsWith),"default meter fits above folder frame at 150 percent");
        var other=new System.Drawing.Rectangle(-1280,-100,1280,720);
        Check(other.Contains(MeterPlacement.Fit(other,-5,800,390,260))&&
            other.Contains(MeterPlacement.Choose(other,2000,1300,16,4,boxes)),"small and negative-coordinate monitor placement");
        Check(Desk.SessionAvailable(232,1,0,1)&&!Desk.SessionAvailable(232,1,0,0)&&
            !Desk.SessionAvailable(232,1,0,-1)&&!Desk.SessionAvailable(0,0,0,1)&&!Desk.SessionAvailable(232,1,4,1),
            "lock, disconnect, invalid and unknown sessions suppress collection");
        var saved=new MonitorOptions{Enabled=true};saved.PreservePause(new MonitorOptions{Enabled=true,Fold=true});
        Check(saved.Fold&&Desk.LiveMask(saved,true,true)==0,"restoring an expanded layout respects current pause");
        saved=new MonitorOptions{Enabled=true};saved.PreservePause(new MonitorOptions());
        Check(!saved.Enabled,"restoring cannot opt into monitoring");
        saved.Pin(pos);Check(saved.Positioned&&saved.X==pos.Left&&saved.Y==pos.Top,"lock captures coordinates");
        var m=new MonitorOptions{Enabled=true};
        var b=new Box{Name="创作与设计",W=Desk.PX(262),H=Desk.PX(179),Glyph=5,Tint=1,Items=new List<string>{Desk.Bin,Desk.Computer}};
        Desk.Data=new Layout{Boxes=new List<Box>{b},Monitor=m};
        Desk.Normalize();
        Check(Desk.Data.Regular.Count()==1&&Desk.All().Count()==2&&Desk.Searchable().Count()==2&&Desk.MonitorSlot()!=null,"no meter in file groups, assignment or search");
        Screen(MeterPanel.Preview(),"meter-empty");
        try{
            for(int i=0;i<60;i++){
                double wave=Math.Sin(i*.31),pulse=Math.Cos(i*.7);
                Desk.MeterSamples.Add(new MachineSample{At=new DateTime(2026,1,1,14,32,0).AddSeconds(i*2),
                    Cpu=18+wave*8+pulse*7,Memory=44+wave*1.1,MemoryUsed=(14.08+wave*.35)*1073741824d,MemoryTotal=32*1073741824d,
                    Gpu=26+pulse*8+wave*10,Down=(4+wave*2+pulse)*1048576,Up=(320+pulse*150)*1024,
                    ReadRate=(16+8*pulse)*1048576,WriteRate=(7+5*wave)*1048576,DiskFree=223*1073741824d,DiskTotal=512*1073741824d,Drive="C:",
                    CpuTemperature=54+4*wave,GpuTemperature=47+3*pulse,EcTemperature=61+5*wave});
                var data=Desk.MeterSamples[i];
                data.Volumes.Add("C:",new VolumeSample{DiskFree=data.DiskFree,DiskTotal=data.DiskTotal,
                    ReadRate=data.ReadRate*.65,WriteRate=data.WriteRate*.3});
                data.Volumes.Add("F:",new VolumeSample{DiskFree=418*1073741824d,DiskTotal=1024*1073741824d,
                    ReadRate=data.ReadRate*.35,WriteRate=data.WriteRate*.7});
            }
            var mw=new MeterWindow(true);
            mw.Apply(m);mw.Show();var image=Snap(mw,"meter-compact");
            Check(Alpha(image,0,0)==0&&Alpha(image,Desk.PX(5),Desk.PX(42))>0,"monitor uses translucent fill inside its surface");
            m.Borderless=false;m.Compact=false;m.UseAccent=true;mw.Apply(m);
            image=Snap(mw,"meter-detail");
            Check(Math.Abs(mw.ActualHeight-297)<1,"six detailed monitor rows fit");
            m.ClearPanel=true;m.Borderless=true;mw.Apply(m);
            image=Snap(mw,"meter-transparent");
            Check(Alpha(image,Desk.PX(5),Desk.PX(72))==0,"fully clear and borderless monitor at once");
            m.Fold=true;mw.Apply(m);image=Snap(mw,"meter-folded");
            Check(mw.ActualHeight<=34,"collapsed monitor hides rows");mw.Close();
            m.Fold=false;m.Borderless=false;m.ClearPanel=false;m.Compact=true;
            Screen(MeterPanel.Preview(),"meter-settings");Screen(MeterPanel.Preview(424,470),"meter-small");
            bool savedTheme=Art.Day;
            m.Mask=MonitorOptions.AllMetrics;m.Drives="CF";m.Borderless=true;m.UseAccent=false;
            try{
                foreach(bool day in new[]{true,false}){
                    Art.SetDay(day);
                    Screen(MeterPanel.Preview(),day?"meter-disks-day":"meter-disks-night");
                }
            }finally{Art.SetDay(savedTheme);m.Mask=63;m.Drives="";m.Borderless=false;m.UseAccent=true;}
            var f=new Frame(b);f.Build();f.Show();
            foreach(int mode in new[]{0,1,2,3}){
                b.Borderless=mode&1;b.ClearPanel=mode>>1;b.UseAccent=1;f.Build();
                var shot=Snap(f,new[]{"system-accent","borderless","clear-panel","borderless-clear"}[mode]);
                bool filled=Alpha(shot,shot.PixelWidth-Desk.PX(40),shot.PixelHeight-Desk.PX(30))>0;
                Check(filled==!b.NoFill&&Alpha(shot,shot.PixelWidth/2,Desk.PX(17))>0,"body alpha and draggable header mode "+mode);
                bool hasEdge=false;
                for(int x=0;x<Desk.PX(7);x++)if(Alpha(shot,x,shot.PixelHeight/2)>145)hasEdge=true;
                Check(hasEdge!=b.NoEdge,"visible accent border follows independent setting "+mode);
            }
            f.Close();
            var path=Path.Combine(Home,"monitor-roundtrip-"+Guid.NewGuid().ToString("N")+".xml");
            try{
                Desk.Export(path);
                var data=Desk.Read(path);
                Check(data.Monitor.Enabled&&data.Monitor.UseAccent&&data.Boxes[0].UseAccent==1&&
                    data.Boxes[0].Borderless==1&&data.Boxes[0].ClearPanel==1,"combined options round trip");
                Check(!File.ReadAllText(path).Contains("MachineSample"),"readings never serialized");
                File.WriteAllText(path,"<Layout><Box Name='Old' Alpha='41'/></Layout>");
                var legacy=Desk.Read(path);
                Check(!legacy.Monitor.Enabled&&!legacy.UseAccent&&legacy.Boxes[0].UseAccent==-1&&legacy.Boxes[0].Alpha==41,"v3.0 layout safe defaults");
            }finally{if(File.Exists(path))File.Delete(path);}
        }finally{Desk.MeterSamples.Clear();Desk.Data=old;}
    }
    static void Regressions(List<Frame> windows,string one,string two,string mapped){
        string a=Path.Combine(one,"a.txt"),b=Path.Combine(one,"b.pdf"),c=Path.Combine(one,"c.png");
        string renamed=Path.Combine(one,"改名后 A.txt"),folder=Path.Combine(mapped,"映射 测试");
        string pub=Path.Combine(two,"Shared A"),later=Path.Combine(two,"Shared B"),sharedFile=Path.Combine(two,"common.txt");
        Directory.CreateDirectory(folder);
        Check(MapEntry.Parse(new[]{"--map",folder+"\\"})==folder,"map entry normalizes a local folder with Unicode and spaces");
        Check(MapEntry.Parse(new[]{"--map",a})==null&&MapEntry.Parse(new[]{"--map",Path.Combine(mapped,"missing")})==null,"map entry rejects files and missing folders");
        Check(MapEntry.Parse(null)==null&&MapEntry.Parse(new[]{"--map"})==null&&
            MapEntry.Parse(new[]{"--other",folder})==null&&MapEntry.Parse(new[]{"--map",folder,"--extra"})==null,
            "map entry requires one verb and one path");
        Check(MapEntry.Parse(new[]{"--map",@"\\example.invalid\share"})==null&&MapEntry.Parse(new[]{"--map","."})==null,
            "map entry rejects UNC and relative paths");
        Directory.Delete(folder);

        Desk.Data=new Layout{PublicFolders=false};
        Directory.CreateDirectory(pub);
        File.WriteAllText(sharedFile,"public file");
        Desk.Reconcile();
        Check(Desk.Data.Loose.Contains(sharedFile)&&!Desk.All().Contains(pub),"public files independent of public folder opt-in");
        Desk.Data.PublicFolders=true;Desk.Reconcile();Desk.Reconcile();
        Check(Desk.All().Count(p=>p==pub)==1,"enable public folders without duplicates");
        Desk.Data.PublicFolders=false;Directory.CreateDirectory(later);Desk.Reconcile();
        Check(Desk.All().Contains(pub)&&!Desk.All().Contains(later),"disable public folders retains previously collected folders");
        Desk.Data.PublicFolders=true;Desk.Reconcile();
        Check(Desk.All().Count(p=>p==later)==1&&Desk.All().Count(p=>p==pub)==1,"re-enable public folders");
        Directory.Delete(later);Directory.Delete(pub);File.Delete(sharedFile);
        Desk.Reconcile();
        Check(!Desk.All().Any(p=>p==pub||p==later||p==sharedFile),"deleted public fixtures removed from catalog");

        var original=new[]{b,Desk.Bin,c,Desk.Computer,a};
        var systems=new[]{Desk.Bin,Desk.Computer};
        Desk.Data=new Layout{Loose=original.ToList()};
        Check(Catalog.OrderedLoose().SequenceEqual(original),"manual desktop sequence preserved");
        for(int i=1;i<Catalog.SortNames.Length;i++){
            foreach(bool reverse in new[]{false,true}){
                Desk.Data.DesktopSort=i;Desk.Data.DesktopDesc=reverse;
                var view=Catalog.OrderedLoose();
                Check(view.Take(2).SequenceEqual(systems)&&view.Count==5&&view.Distinct().Count()==5,
                    "system items first in left-column sort "+i+" reverse="+reverse);
                if(i==1)Check(view.Skip(2).SequenceEqual(reverse?new[]{c,b,a}:new[]{a,b,c}),"left-column name order "+reverse);
            }
        }
        Check(Desk.Data.Loose.SequenceEqual(original),"desktop sorting does not rewrite manual order");
        Desk.Data.DesktopSort=1;Desk.Data.DesktopDesc=false;
        Desk.DropAt(new[]{c},null,a,true);
        Check(Desk.Data.DesktopSort==0&&Desk.Data.Loose.SequenceEqual(systems.Concat(new[]{a,c,b})),"drop after sorted desktop item");
        Desk.Undo();
        Check(Desk.Data.DesktopSort==1&&Desk.Data.Loose.Take(5).SequenceEqual(original),"one undo restores left-column sort and order");

        var box=new Box{Name="排序之前",Sort=1,Items=new List<string>{b,c,a}};
        Desk.Data=new Layout();Desk.Data.Boxes.Add(box);Desk.Reconcile();Desk.Refresh();
        var frame=windows.Single(w=>w.Model==box);
        if(!menuRendered)RenderMenus(frame);
        if(!editorRendered)Screen(Editor.Preview(box),"editor");
        var localMenu=frame.MenuFor(a);
        Check(localMenu.Items.OfType<MenuItem>().Any(mi=>mi.Items.Count>=4&&Object.Equals(mi.Header,"文件操作")),"local file operation commands");
        var leftMenu=windows.Single(w=>w.Model==null).MenuFor(null);
        Check(leftMenu.Items.OfType<MenuItem>().Any(mi=>mi.Items.Count>=Catalog.SortNames.Length&&Object.Equals(mi.Header,"左侧图标排序")),"left-column sort menu");
        // A distinct preceding state detects accidental duplicate undo snapshots.
        Desk.Snapshot();box.Name="排序测试";
        Desk.DropAt(new[]{c},box,a,true);
        Check(box.Sort==0&&!box.Dates&&box.Items.SequenceEqual(new[]{a,c,b}),"sorted B C A accepts C after visual A");
        Desk.Undo();box=Desk.Data.Regular.Single();
        Check(box.Name=="排序测试"&&box.Sort==1&&box.Items.SequenceEqual(new[]{b,c,a}),"single undo restores original sort and storage order");
        Desk.Undo();box=Desk.Data.Regular.Single();
        Check(box.Name=="排序之前","sorted drop consumed exactly one undo step");
        Desk.DropAt(new[]{a},box,c,false);
        Check(box.Items.SequenceEqual(new[]{b,a,c}),"insert before target when source precedes it");
        Desk.Undo();box=Desk.Data.Regular.Single();

        Desk.Place(new[]{a},null);
        File.Move(a,renamed);
        try{
            Desk.Renamed(a,renamed);
            Check(Desk.Data.Loose.Contains(renamed)&&!Desk.All().Contains(a),"rename updates current references");
            Desk.Undo();box=Desk.Data.Regular.Single();
            Check(box.Items.SequenceEqual(new[]{b,c,renamed})&&Desk.All().Count(p=>p==renamed)==1&&
                !Desk.All().Contains(a)&&File.Exists(renamed)&&!File.Exists(a),"undo layout follows renamed file without undoing disk rename");
        }finally{File.Move(renamed,a);}
    }
    static void Fixtures(List<Frame> windows){
        // All writes go to a new test directory. Do not touch user's files, settings, shell icons or clipboard.
        var sandbox=Path.Combine(Home,"fixture-"+Guid.NewGuid().ToString("N"));
        var one=Path.Combine(sandbox,"Desktop");var two=Path.Combine(sandbox,"Public");
        var mapped=Path.Combine(sandbox,"Mapped");Desk.Home=sandbox;Desk.Dirs=new[]{one,two};
        foreach(var dir in new[]{one,two,mapped})Directory.CreateDirectory(dir);
        string[] names={"a.txt","b.pdf","c.png","d.mp4","e.zip","page.url","game.url","other.dat"};
        foreach(var name in names)File.WriteAllText(Path.Combine(one,name),name=="game.url"?"[InternetShortcut]\nURL=steam://run/001":"test");
        Directory.CreateDirectory(Path.Combine(one,"Folder"));
        string source=Path.Combine(one,"a.txt"),second=Path.Combine(one,"b.pdf");
        File.WriteAllText(Path.Combine(mapped,"local.md"),"local");
        Regressions(windows,one,two,mapped);
        // Check the independent, no-import initialization path on a fabricated desktop only.
        if(!Desk.Testing||Desk.Home!=sandbox||Desk.Dirs[0]!=one)throw new InvalidOperationException("Expected isolated test home");
        Desk.Data=Desk.Initial();Desk.Reconcile();
        Check(Desk.Data.Boxes.Count==8&&Desk.All().Count()==names.Length+3,"fresh start without an imported layout");
        Check(!Desk.Data.Auto&&!Desk.Data.Dbl&&String.IsNullOrEmpty(Desk.Data.Hotkey),"optional input features default off");
        var allFiles=Desk.All().OrderBy(p=>p).ToArray();
        var added=new Box{Glyph=6,Tint=0};
        added.SetTitle(Desk.SuggestedName());
        Desk.AddConfirmed(added,new[]{source,second,second});
        Check(Desk.Data.Boxes.Count==9&&added.Items.SequenceEqual(new[]{source,second})&&Desk.SuggestedName()=="新建整理框 2","create with selection and suggest the next free name");
        Check(!Desk.Rename(added,"  ")&&!Desk.Rename(added,"bad\n")&&!Desk.Rename(added,new string('A',65)),"reject blank, control characters and excessive name length");
        Check(Desk.Rename(added,"  新建格子  ")&&added.Named&&added.Caption=="新建格子","explicit title overrides legacy auto-naming");
        Desk.SetDay(true);Desk.Normalize();
        var savedName=Desk.Read(Desk.Backup("标题与主题"));
        var last=savedName.Boxes.Last();last.Normalize(8);
        Check(savedName.Day&&last.Named&&last.Caption=="新建格子"&&last.Alias=="","save and reload a manually named box in day mode");
        Desk.Undo();
        Check(Desk.Data.Day&&Art.Day&&Desk.Data.Boxes.Last().Caption=="新建整理框"&&Desk.Data.Boxes.Count==9,"undo name only and keep day mode");
        Desk.Undo();
        Check(Desk.Data.Day&&Desk.Data.Boxes.Count==8&&allFiles.SequenceEqual(Desk.All().OrderBy(p=>p))&&File.Exists(source),"undo added group and keep all desktop files");
        Desk.Remove(added);Desk.Place(new[]{source},added);Desk.DropAt(new[]{second},added,null,false);
        Check(Desk.Data.Boxes.Count==8&&allFiles.SequenceEqual(Desk.All().OrderBy(p=>p))&&!Desk.Rename(added,"旧整理框"),"stale frame commands cannot change a restored layout");
        Desk.SetDay(false);
        Desk.SaveCurrent();
        Desk.Data.SearchButton=true;
        bool locked=false;
        using(var exclusive=new FileStream(Desk.Config,FileMode.Open,FileAccess.Read,FileShare.None)){
            try{Desk.SaveCurrent();}catch(IOException){locked=true;}catch(UnauthorizedAccessException){locked=true;}
        }
        Check(locked&&!Desk.Read(Desk.Config).SearchButton,"locked config preserves original file");
        Desk.SaveCurrent();
        Check(Desk.Read(Desk.Config).SearchButton&&!Desk.Read(Desk.Config+".bak").SearchButton,"retry keeps previous complete backup");
        File.Delete(Desk.Config);File.Delete(Desk.Config+".bak");
        var star=new Box{Name="优先框",Keywords="晨星、GAME",Extensions="*.PDF，tar.gz",Types="图片"};
        var standard=new Box{Name="资料",Types="文档,游戏"};
        Desk.Data=new Layout{Boxes=new List<Box>{star,standard}};
        Check(Rules.Has(star)&&!Rules.Has(new Box()),"active and empty matching rules");
        Check(Rules.Match(second,Desk.Data.Regular)==star,"case-insensitive extension and priority");
        Check(Rules.Match(Path.Combine(one,"图像.tar.gz"),Desk.Data.Regular)==star,"compound extension");
        Check(Rules.Match(Path.Combine(one,"game.url"),Desk.Data.Regular)==star,"keyword before file category");
        Check(Rules.Match(source,Desk.Data.Regular)==standard,"category match");
        var originalPosition=standard.X;
        Check(RuleList.Shift(standard,-1)&&Rules.Match(second,Desk.Data.Regular)==standard&&standard.X==originalPosition,"priority change preserves physical positions");
        Check(!RuleList.Shift(standard,-1)&&RuleList.Shift(standard,1)&&Rules.Match(second,Desk.Data.Regular)==star,"priority boundaries and restoring order");
        Check(Rules.Match(Path.Combine(one,"c.png"),Desk.Data.Regular)==star,"image matching");
        Check(Rules.Match(Desk.Bin,Desk.Data.Regular)==null,"rule ignores system entry");
        Desk.Reconcile();
        var planned=Desk.Destinations(Desk.Candidates(false)).ToArray();
        Check(planned.Single(g=>g.Key==star).Count()==3,"custom plan preview");
        Desk.Organize(false);
        Check(star.Items.Count==3&&standard.Items.SequenceEqual(new[]{source})&&Desk.All().Count()==names.Length+3,"custom groups match the plan without duplicates");
        var rulePath=Desk.Backup("规则");
        Check(Desk.Read(rulePath).Boxes[0].Keywords==star.Keywords,"custom rules survive layout export");
        Desk.Undo();
        Check(Desk.Data.Regular.First().Items.Count==0,"undo custom organization");
        Desk.Data=new Layout();Desk.Reconcile();Desk.Refresh();
        Check(Desk.Data.Loose.Count==names.Length+3,"loose projects with system entries");
        Check(Catalog.Classify(Path.Combine(one,"game.url"))=="游戏"&&Catalog.Classify(Path.Combine(one,"page.url"))=="网页","steam and website");
        Desk.Organize(false);
        Check(Desk.Data.Loose.SequenceEqual(new[]{Desk.Bin,Desk.Computer}),"keep system icons");
        Check(Desk.Data.Regular.Count()==8,"category count");
        Check(Desk.All().Count()==names.Length+3,"no loss on organize");
        var docs=Desk.Data.Regular.Single(b=>b.Category=="文档");
        Check(docs.Items.Count==2&&docs.List,"document list");
        string backup=Desk.Backup("测试");
        Desk.Undo();Check(Desk.Data.Boxes.Count==0&&Desk.Data.Loose.Count==11,"undo organize");
        Desk.Restore(backup);Check(Desk.Data.Boxes.Count==8,"restore saved XML");
        docs=Desk.Data.Regular.Single(b=>b.Category=="文档");
        var b2=Desk.Data.Regular.First(b=>b!=docs);
        Desk.Place(new[]{source,second},b2,0);
        Check(b2.Items[0]==source&&b2.Items[1]==second&&!docs.Items.Any(),"batch place");
        Desk.Place(new[]{source},null);Check(Desk.Data.Loose.Contains(source),"return to desktop");
        Desk.Merge(b2,docs);Check(Desk.Data.Boxes.Count==7&&docs.Items.Contains(second),"merge");
        docs.Sort=1;docs.Desc=true;docs.Filter="文档";
        Check(Catalog.Ordered(docs,docs.Paths).SequenceEqual(new[]{second}),"filter and sort");
        Desk.Data.Auto=true;File.WriteAllText(Path.Combine(two,"new.txt"),"new");
        Desk.Reconcile();Check(docs.Items.Any(p=>p.EndsWith("new.txt")),"auto classify incoming");
        Desk.MapFolder(mapped);
        var map=Desk.Data.Boxes.Single(b=>b.Map);
        Check(map.Paths.Count==1&&map.Items.Count==0,"mapping is a view");
        File.WriteAllText(Path.Combine(mapped,"another.md"),"new");
        Desk.Reload(map);Check(map.Paths.Count==2,"mapping refresh");
        Desk.Remove(map);Check(Directory.GetFiles(mapped).Length==2,"unmap preserves files");
        Desk.ToggleLive(false);Desk.ToggleLive(true);
        var freq=Desk.Data.Boxes.Single(b=>b.Frequent);
        var recent=Desk.Data.Boxes.Single(b=>b.Recent);
        Screen(new QuickDrop(new[]{source,second},IconDrag.Format,true,true,true),"quick-drop");
        Activity.Record(second);Desk.RefreshActivity();
        Check(recent.Paths.Contains(second),"recent document");
        Activity.Exclude(recent,second);Desk.RefreshActivity();
        Check(!recent.Paths.Contains(second)&&File.Exists(second),"exclude recent without deleting file");
        Desk.Place(new[]{source},freq);Check(freq.Paths.Contains(source)&&Activity.Pinned(source),"pin new item without launching");
        Activity.Clear(freq);Check(!Activity.Get(freq).Any(),"clear frequent");
        int y=docs.Y;docs.Locked=true;Desk.Tidy();Check(docs.Y==y,"lock preserved while tiling");
        string file=Desk.Backup("最终");
        var restored=Desk.Read(file);
        Check(restored.Boxes.Count==Desk.Data.Boxes.Count&&restored.Loose.SequenceEqual(Desk.Data.Loose),"serialized layout round trip");
        Check(!File.ReadAllText(file).Contains("Live>"),"activity data absent from layout");
        Check(Directory.GetFiles(one).Length==names.Length,"no desktop file moved");
        foreach(var folder in new[]{one,two,mapped,Desk.BackupFolder}){
            foreach(var p in Directory.GetFiles(folder))File.Delete(p);
        }
        Directory.Delete(Path.Combine(one,"Folder"));
        foreach(var dir in new[]{one,two,mapped,Desk.BackupFolder,sandbox})Directory.Delete(dir);
    }
    public static void Run(List<Frame> windows){
        if(!Desk.Testing)throw new InvalidOperationException("Fixtures require --test");
        var originalHome=Desk.Home;var originalDirs=Desk.Dirs;var originalData=Desk.Data;
        Directory.CreateDirectory(Home);
        using(log=new StreamWriter(Path.Combine(Home,"test.log"))){
            log.AutoFlush=true;
            try{
                log.WriteLine("DPI = "+Desk.Scale*96);
                Desk.Refresh();Visuals(windows);Themes();MonitorCases();Fixtures(windows);
                log.WriteLine("COMPLETE "+checks);
            }catch(Exception e){log.WriteLine(e.ToString());Environment.ExitCode=1;}
            finally{Desk.Home=originalHome;Desk.Dirs=originalDirs;Desk.Data=originalData;}
        }
    }
}
