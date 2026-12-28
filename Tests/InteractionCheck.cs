using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Input;
using System.Windows.Automation;
internal static class InteractionCheck {
    static int count;
    static void Test(bool pass,string text){
        if(!pass)throw new InvalidOperationException(text);
        Console.WriteLine("PASS "+text);count++;
    }
    static void Pump(FrameworkElement obj){
        obj.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));obj.UpdateLayout();
    }
    static void Preview(Window w){
        w.Left=-16000;w.Top=-16000;w.ShowActivated=false;w.ShowInTaskbar=false;w.Show();Pump(w);
        Test(w.Left<-10000&&!w.IsActive,w.Title+" offscreen, does not activate");
    }
    static IEnumerable<T> Elements<T>(DependencyObject d) where T:DependencyObject {
        if(d is T)yield return (T)d;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(d);i++){
            foreach(T node in Elements<T>(VisualTreeHelper.GetChild(d,i)))yield return node;
        }
    }
    static Button Tool(Window w,string hint){
        var b=Elements<Button>(w).First(x=>(x.ToolTip??"").ToString().StartsWith(hint));
        return b;
    }
    static void Press(Window w,Button button){
        if(!button.IsEnabled||!button.IsVisible)throw new Exception("disabled button "+button.ToolTip);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));Pump(w);
    }
    static void Menu(Frame window,string path){
        ItemsControl parent=window.MenuFor(null);
        foreach(string part in path.Split('/'))parent=parent.Items.OfType<MenuItem>().First(x=>(string)x.Header==part);
        var mi=(MenuItem)parent;
        if(!mi.IsEnabled)throw new Exception("disabled menu item "+mi.Header);
        mi.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,mi));Pump(window);
    }
    static int VisibleCount(Frame w){return Elements<Border>(w).Count(b=>b.Tag is string);}
    static bool ResizeVisible(Frame frame){
        return Elements<Border>(frame).Any(b=>AutomationProperties.GetName(b)=="调整整理框大小"&&b.IsVisible&&b.IsHitTestVisible);
    }
    static void CheckFrameMenu(Frame frame){
        var menu=frame.MenuFor(null);
        menu.Measure(new Size(360,750));menu.Arrange(new Rect(menu.DesiredSize));menu.UpdateLayout();
        foreach(string name in new[]{"新建整理框…","重命名…","外观设置…"}){
            var item=menu.Items.OfType<MenuItem>().Single(b=>b.Header as string==name);
            Test(item.IsEnabled&&!item.HasItems&&item.ActualHeight>0,"direct frame command "+name);
        }
        Test(menu.Style==Art.Theme[typeof(ContextMenu)]&&menu.ActualHeight<=SystemParameters.WorkArea.Height,
            "frame context menu uses current palette and fits work area");
    }
    static CheckBox AccentSwitch(Window w){
        return Elements<CheckBox>(w).Single(c=>System.Windows.Automation.AutomationProperties.GetName(c)=="边框跟随 Windows 强调色");
    }
    static void ToggleAccent(Window w){
        var toggle=AccentSwitch(w);
        toggle.IsChecked=toggle.IsChecked!=true;
        toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,toggle));Pump(w);
    }
    static readonly string[] gestureScopes={"桌面空白处","整理框","两者都可以"};
    static CheckBox GestureSwitch(Window w){
        return Elements<CheckBox>(w).Single(c=>AutomationProperties.GetName(c)=="双击隐藏图标");
    }
    static void ToggleGesture(Window w){
        var toggle=GestureSwitch(w);
        if(!toggle.IsVisible||!toggle.IsEnabled)throw new InvalidOperationException("gesture switch unavailable");
        // Run the WPF toggle logic, including its checked state transition and routed click.
        typeof(ToggleButton).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(toggle,null);
        Pump(w);
    }
    static Button ScopeButton(Window w,string label){
        return Elements<Button>(w).Single(b=>AutomationProperties.GetName(b).StartsWith("双击范围 "+label,StringComparison.Ordinal));
    }
    // Exercise the real WPF hit path, including control templates and layout transforms.
    // No mouse events, mouse capture or native window moves are needed.
    static void HubHit(Window hub,Point point,bool drag,string name,FrameworkElement expected=null){
        var actual=hub.InputHitTest(point) as DependencyObject;
        bool reached=actual!=null&&(expected==null||actual==expected||expected.IsAncestorOf(actual));
        Test(reached&&Hub.CanDrag(hub,actual)==drag,
            (drag?"drag from ":"preserve input on ")+name+" at "+point+" via "+
            (actual==null?"no hit":actual.GetType().Name));
    }
    static void HubCenter(Window hub,FrameworkElement element,bool drag,string name){
        var center=new Point(element.ActualWidth/2,element.ActualHeight/2);
        HubHit(hub,element.TranslatePoint(center,hub),drag,name,element);
    }
    static void HubDragAreas(Window hub){
        var scroll=Elements<ScrollViewer>(hub).First(s=>s.ScrollableHeight>0);
        scroll.ScrollToTop();Pump(hub);
        var start=new Point(hub.Left,hub.Top);
        Console.WriteLine("Hub drag hit tests "+hub.ActualWidth+" x "+hub.ActualHeight+(Art.Day?" day":" night"));
        HubHit(hub,new Point(430,24),true,"top padding");
        HubHit(hub,new Point(430,85),true,"space below toolbar");
        HubHit(hub,new Point(hub.ActualWidth-19,125),true,"right margin");
        HubHit(hub,new Point(hub.ActualWidth/2,hub.ActualHeight-20),true,"bottom margin");
        HubHit(hub,new Point(19,80),true,"sidebar margin");
        HubHit(hub,new Point(46,54),true,"sidebar logo");
        HubCenter(hub,Elements<Border>(hub).Single(b=>b.ToolTip as string=="按住拖动整理中心"),true,"drag handle");
        HubCenter(hub,Elements<TextBlock>(hub).Single(t=>t.Text=="偏好设置"&&t.FontSize>20),true,"page title");
        HubCenter(hub,Tool(hub,"我的桌面"),false,"navigation");
        HubCenter(hub,Tool(hub,"搜索桌面"),false,"search");
        HubCenter(hub,Tool(hub,"新建整理框"),false,"create");
        HubCenter(hub,Tool(hub,"关闭"),false,"close");
        var heading=Elements<TextBlock>(hub).Single(t=>t.Text=="桌面手势");
        HubHit(hub,heading.TranslatePoint(new Point(-6,8),hub),true,"card padding",(Border)((StackPanel)heading.Parent).Parent);
        HubCenter(hub,Elements<TextBlock>(hub).Single(t=>t.Text.Contains("双击桌面空白处即可恢复")),true,"card description");
        var toggle=GestureSwitch(hub);
        HubCenter(hub,Elements<Border>(toggle).Single(b=>b.Name=="Track"),false,"switch track");
        var state=(TextBlock)toggle.Content;
        HubCenter(hub,state,false,"switch label");
        var gap=state.TranslatePoint(new Point(-4,state.ActualHeight/2),hub);
        HubHit(hub,gap,false,"gap between switch track and label",toggle);
        foreach(var label in gestureScopes)HubCenter(hub,ScopeButton(hub,label),false,"scope "+label);
        var bar=Elements<ScrollBar>(scroll).Single(b=>b.IsVisible&&b.Orientation==Orientation.Vertical);
        var track=Elements<Track>(bar).Single();
        HubCenter(hub,track.Thumb,false,"scroll thumb");
        HubCenter(hub,track.IncreaseRepeatButton,false,"scroll page down");
        var sort=Elements<TextBlock>(hub).Single(t=>t.Text==Catalog.SortNames[Desk.Data.DesktopSort]);
        scroll.ScrollToVerticalOffset(sort.TranslatePoint(new Point(),scroll).Y-scroll.ViewportHeight/2);Pump(hub);
        HubCenter(hub,sort,false,"desktop sort menu button");
        var field=Elements<TextBox>(hub).Single();
        scroll.ScrollToEnd();Pump(hub);
        HubCenter(hub,field,false,"hotkey editing and selection");
        HubCenter(hub,Elements<TextBlock>(hub).Single(t=>t.Text=="全局搜索快捷键"),true,"scrolled card text");
        scroll.ScrollToTop();Pump(hub);
        Test(start==new Point(hub.Left,hub.Top)&&hub.Left< -10000&&!hub.IsActive&&scroll.VerticalOffset==0,
            "drag checks leave preview offscreen, inactive and at the top");
    }
    static bool GestureState(Window w,bool enabled,int scope){
        if(Desk.Data.Dbl!=enabled||Desk.Data.DblScope!=scope||GestureSwitch(w).IsChecked!=enabled)return false;
        if(Desk.AllowsGesture(false)!=(enabled&&scope!=1)||Desk.AllowsGesture(true)!=(enabled&&scope!=0))return false;
        var title=Elements<TextBlock>(w).Single(t=>t.Text=="双击范围");
        double right=title.TransformToAncestor(w).TransformBounds(new Rect(title.RenderSize)).Right;
        for(int i=0;i<gestureScopes.Length;i++){
            var button=ScopeButton(w,gestureScopes[i]);
            var bounds=button.TransformToAncestor(w).TransformBounds(new Rect(button.RenderSize));
            if(!button.IsVisible||!button.IsEnabled||bounds.Width<50||bounds.Left<right-.5||bounds.Right>w.ActualWidth||
                bounds.Top<0||bounds.Bottom>w.ActualHeight)return false;
            right=bounds.Right;
            var label=Elements<TextBlock>(button).Single(t=>t.Text==gestureScopes[i]);
            var text=label.TransformToAncestor(button).TransformBounds(new Rect(label.RenderSize));
            var measure=new TextBlock{Text=label.Text,FontFamily=label.FontFamily,FontSize=label.FontSize,FontWeight=label.FontWeight};
            TextOptions.SetTextFormattingMode(measure,TextOptions.GetTextFormattingMode(label));
            measure.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            if(text.Left<0||text.Right>button.ActualWidth||text.Width+1.5<measure.DesiredSize.Width)return false;
            if(AutomationProperties.GetName(button).EndsWith("，已选",StringComparison.Ordinal)!=(i==scope)||
                (button.Background==Art.Solid(Art.Mint))!=(i==scope))return false;
        }
        return true;
    }
    static void GestureControls(Window hub){
        HubDragAreas(hub);
        var labels=Elements<TextBlock>(hub).Select(t=>t.Text).ToArray();
        Test(Desk.Testing&&Desk.Actions==null&&labels.Contains("桌面手势")&&labels.Contains("双击范围")&&
            labels.Count(t=>t=="双击隐藏图标")==1&&!labels.Contains("双击空白桌面切换只看壁纸")&&
            labels.Any(t=>t.Contains("双击桌面空白处即可恢复"))&&labels.Any(t=>t.Contains("框内空白处")&&t.Contains("双击文件")),
            "gesture settings explain hiding, restoring and file opening without live input");
        int original=Desk.Data.DblScope;
        Test(GestureState(hub,false,original),"gesture off by default with one visible scope");
        Press(hub,ScopeButton(hub,"整理框"));
        Test(GestureState(hub,false,1),"preselecting frames keeps gesture disabled");
        ToggleGesture(hub);
        Test(GestureState(hub,true,1),"enable double click over frames");
        Press(hub,ScopeButton(hub,"两者都可以"));
        Test(GestureState(hub,true,2),"both targets selected in night mode");
        using(var ms=new MemoryStream()){
            var serializer=new System.Xml.Serialization.XmlSerializer(typeof(Layout));
            serializer.Serialize(ms,Desk.Data);ms.Position=0;
            var saved=(Layout)serializer.Deserialize(ms);
            Test(saved.Dbl&&saved.DblScope==2,"gesture and selected scope survive in-memory layout round trip");
        }
        Press(hub,Tool(hub,"切换到白天"));
        Test(Art.Day&&GestureState(hub,true,2),"day mode retains gesture and selected scope");
        HubDragAreas(hub);
        Press(hub,ScopeButton(hub,"桌面空白处"));
        Test(GestureState(hub,true,0),"desktop-only scope selected in day mode");
        Press(hub,ScopeButton(hub,"整理框"));
        ToggleGesture(hub);
        Test(GestureState(hub,false,1),"disabling double click remembers the selected scope");
        Press(hub,ScopeButton(hub,gestureScopes[original]));
        Press(hub,Tool(hub,"切换到黑夜"));
        Test(!Art.Day&&GestureState(hub,false,original)&&Desk.Actions==null,"restore gesture defaults without registering input");
    }
    static void ThemeChanges(Window hub,Frame frame){
        Test(!Desk.Data.Day&&!Art.Day&&!Desk.Data.UseAccent,"night palette and manual border by default");
        ToggleAccent(hub);
        var serializer=new System.Xml.Serialization.XmlSerializer(typeof(Layout));
        foreach(bool day in new[]{true,false,true,false}){
            var previous=Art.Theme;
            Press(hub,Tool(hub,day?"切换到白天":"切换到黑夜"));
            Test(hub.IsVisible&&hub.Left<-10000&&!hub.IsActive&&Desk.Data.Day==day&&Art.Day==day&&
                previous!=Art.Theme&&Tool(hub,day?"切换到黑夜":"切换到白天").IsVisible,
                "switch palette in place to "+(day?"day":"night"));
            Test(Elements<TextBlock>(hub).Any(t=>t.Text=="视觉偏好"&&t.IsVisible)&&
                Desk.Data.UseAccent&&AccentSwitch(hub).IsChecked==true,"settings page and border preference retained");
            using(var ms=new MemoryStream()){
                serializer.Serialize(ms,Desk.Data);ms.Position=0;
                var loaded=(Layout)serializer.Deserialize(ms);
                Test(loaded.Day==day&&loaded.UseAccent,"theme and preference survive in-memory layout round trip");
            }
            CheckFrameMenu(frame);
        }
        ToggleAccent(hub);
        Test(!Desk.Data.UseAccent&&!Desk.Data.Day&&!Art.Day,"original rendering preferences restored");
    }
    static void SubmitName(Window w,string name,bool cancel){
        Preview(w);
        var field=Elements<TextBox>(w).Single();
        var ok=Elements<Button>(w).Single(b=>b.IsDefault);
        field.Text=" 　";Pump(w);
        Test(!ok.IsEnabled,w.Title+" rejects whitespace");
        field.Text="  "+name+"  ";Pump(w);
        Test(ok.IsEnabled,w.Title+" accepts a Chinese name");
        Press(w,cancel?Elements<Button>(w).Single(b=>b.Content as string=="取消"):ok);
        Test(!w.IsVisible,w.Title+(cancel?" cancelled":" confirmed"));
    }
    static void NamingDialogs(){
        var existing=Desk.Data.Boxes.ToArray();
        var original=existing.Select(b=>b.Name).ToArray();
        var start=Desk.SuggestedName();
        var draft=Desk.Make(start);
        SubmitName(Editor.Preview(draft,true),"未提交的草稿",true);
        Test(!draft.Named&&draft.Caption==start&&Desk.Data.Boxes.SequenceEqual(existing),"cancel creation keeps draft and layout intact");
        SubmitName(Editor.Preview(draft,true),"中文文档",false);
        Test(draft.Named&&draft.Name=="中文文档"&&!Desk.Data.Boxes.Contains(draft),"create trims name before adding");
        var sources=new[]{Path.Combine(Desk.Dirs[0],"示例一.txt"),Path.Combine(Desk.Dirs[0],"示例二.pdf")};
        Desk.AddConfirmed(draft,sources);
        Test(Desk.Data.Boxes.Count==existing.Length+1&&Desk.Data.Boxes.Last()==draft&&draft.Items.SequenceEqual(sources),
            "confirmed frame includes both original virtual file paths");
        SubmitName(Editor.RenameDialog(draft,true),"不应应用的框名",true);
        Test(draft.Caption=="中文文档"&&draft.Items.SequenceEqual(sources),"cancel rename leaves frame and files unchanged");
        SubmitName(Editor.RenameDialog(draft,true),"新建格子",false);
        Desk.Normalize();
        Test(draft.Named&&draft.Name=="新建格子"&&draft.Caption==draft.Name&&draft.Items.SequenceEqual(sources),
            "explicit legacy title is not replaced by automatic aliases");

        // No Refresh here. This synthetic mapping exercises naming without enumerating a directory.
        var folder=Path.Combine(Desk.Dirs[0],"模拟映射目录");
        var mapped=new Box{Kind="map",Name="原文件夹",Alias="显示名",Source=folder,Glyph=3,Tint=0,Live=sources.ToList()};
        Desk.Data.Boxes.Add(mapped);
        try{
            SubmitName(Editor.RenameDialog(mapped,true),"工作资料",false);
            Test(mapped.Name=="工作资料"&&mapped.Caption==mapped.Name&&mapped.Source==folder&&mapped.Live.SequenceEqual(sources),
                "rename mapping preserves source directory and live file paths");
        }finally{Desk.Data.Boxes.Remove(mapped);}
        Test(existing.Select(b=>b.Name).SequenceEqual(original),"naming tests preserve previous frame names");
    }
    static void ExpectCapacityWarning(Action action,string label){
        string warning=null;
        try{action();}catch(ApplicationException ex){warning=ex.Message;}
        Test(warning!=null&&warning.Contains(Desk.MaxBoxes.ToString()),label+" warns about the frame limit");
    }
    static void CapacityChecks(){
        // Synthetic references only. Never call Refresh on this layout or create 200 windows.
        var previous=Desk.Data;
        var layout=new Layout{Boxes=Enumerable.Range(1,Desk.MaxBoxes-1).Select(i=>new Box{Name="框 "+i}).ToList()};
        var docs=layout.Boxes[0];docs.Category="文档";
        var custom=layout.Boxes[1];custom.Keywords="优先";
        var manual=layout.Boxes[2];
        Func<string,string> path=name=>Path.Combine(Desk.Dirs[0],name);
        var movie=path("手动分组.mp4");
        manual.Items.Add(movie);
        var image=path("照片一.png");var second=path("照片二.jpg");
        var archive=path("压缩包.zip");var document=path("说明.pdf");var rule=path("优先.mp4");
        string[] loose={Desk.Bin,image,archive,document,Desk.Computer,second,rule};
        layout.Loose.AddRange(loose);
        var undo=(List<byte[]>)typeof(Desk).GetField("undo",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
        var snapshots=undo.ToArray();
        Desk.Data=layout;
        try{
            var original=Desk.All().OrderBy(p=>p).ToArray();
            ExpectCapacityWarning(()=>Desk.Organize(false),"manual grouping with one slot for two new categories");
            ExpectCapacityWarning(()=>Desk.Organize(true),"manual regrouping of entire desktop");
            Test(layout.Boxes.Count==Desk.MaxBoxes-1&&layout.Loose.SequenceEqual(loose)&&manual.Items.SequenceEqual(new[]{movie})&&
                !docs.Items.Any()&&!custom.Items.Any()&&!Directory.Exists(Desk.BackupFolder)&&undo.SequenceEqual(snapshots),
                "failed preflight leaves layout, backups and undo history untouched");

            Desk.Classify(layout.Loose);
            var photos=layout.Boxes.Last();
            Test(layout.Boxes.Count==Desk.MaxBoxes&&photos.Category=="图片"&&photos.Items.SequenceEqual(new[]{image,second}),
                "automatic grouping fills the final slot once per category");
            Test(docs.Items.SequenceEqual(new[]{document})&&custom.Items.SequenceEqual(new[]{rule})&&
                layout.Loose.SequenceEqual(new[]{Desk.Bin,archive,Desk.Computer})&&original.SequenceEqual(Desk.All().OrderBy(p=>p)),
                "existing categories and rules work after overflow while unassigned items stay in place");

            ExpectCapacityWarning(()=>Desk.MapFolder(path("模拟映射")),"folder mapping");
            ExpectCapacityWarning(()=>Desk.ToggleLive(false),"frequent items");
            ExpectCapacityWarning(()=>Desk.ToggleLive(true),"recent documents");
            ExpectCapacityWarning(()=>Desk.AddConfirmed(new Box{Name="待提交"},new[]{document,archive}),"late create confirmation");
            ExpectCapacityWarning(()=>Desk.Organize(false),"manual grouping at the limit");
            Test(Desk.RoomForBoxes(0)&&layout.Boxes.Count==Desk.MaxBoxes&&original.SequenceEqual(Desk.All().OrderBy(p=>p))&&
                docs.Items.SequenceEqual(new[]{document})&&layout.Loose.SequenceEqual(new[]{Desk.Bin,archive,Desk.Computer})&&
                !Directory.Exists(Desk.BackupFolder)&&undo.SequenceEqual(snapshots),"blocked additions do not change files or layout history");

            var incoming=path("未收录的包.rar");var note=path("说明二.txt");var priority=path("优先二.zip");
            Desk.Classify(new[]{movie,incoming,note,priority,incoming});
            Test(layout.Boxes.Count==Desk.MaxBoxes&&manual.Items.SequenceEqual(new[]{movie})&&
                layout.Loose.SequenceEqual(new[]{Desk.Bin,archive,Desk.Computer,incoming})&&
                docs.Items.SequenceEqual(new[]{document,note})&&custom.Items.SequenceEqual(new[]{rule,priority})&&
                Desk.All().OrderBy(p=>p).SequenceEqual(original.Concat(new[]{incoming,note,priority}).OrderBy(p=>p)),
                "at capacity new references are retained exactly once and existing destinations still receive items");
            using(var ms=new MemoryStream()){
                new System.Xml.Serialization.XmlSerializer(typeof(Layout)).Serialize(ms,layout);
                ms.Position=0;
                var reader=typeof(Desk).GetMethod("Read",BindingFlags.NonPublic|BindingFlags.Static,null,new[]{typeof(Stream)},null);
                var saved=(Layout)reader.Invoke(null,new object[]{ms});
                Test(saved.Boxes.Count==Desk.MaxBoxes&&saved.Loose.SequenceEqual(layout.Loose)&&
                    saved.Regular.SelectMany(b=>b.Items).Concat(saved.Loose).SequenceEqual(Desk.All()),
                    "production layout reader accepts the full layout and every original reference");
            }
        }finally{Desk.Data=previous;}
    }
    static void ConfirmationChecks(){
        bool old=Art.Day;
        try{
            foreach(bool day in new[]{true,false}){
                Art.SetDay(day);
                foreach(bool disk in new[]{false,true}){
                    string label=disk?"重命名":"解散";
                    string detail=string.Join("\n",Enumerable.Repeat("示例目录\\示例文件名.txt",44));
                    var view=Dialogs.NoticeWindow(disk?"重命名":"解散整理框",detail,label,disk,true);
                    Preview(view);
                    var cancel=Elements<Button>(view).Single(x=>x.IsDefault);
                    var proceed=Elements<Button>(view).Single(x=>x.Content as string==label);
                    Test(cancel.IsCancel&&cancel.Content as string=="取消"&&!proceed.IsDefault&&!proceed.IsCancel,
                        "confirmation defaults to cancel and requires an explicit action");
                    Test(Elements<TextBlock>(view).Any(t=>t.Text.StartsWith("此操作会更改磁盘"))==disk,
                        "disk warning distinguishes file action from layout change");
                    Test(Elements<ScrollViewer>(view).Any(q=>q.ScrollableHeight>0)&&view.ActualHeight<=SystemParameters.WorkArea.Height&&
                        proceed.TranslatePoint(new Point(0,proceed.ActualHeight),view).Y<view.ActualHeight,"long confirmation scrolls without clipping actions");
                    Press(view,cancel);Test(!view.IsVisible&&view.Tag==null,"cancel never accepts an operation");
                    view=Dialogs.NoticeWindow("试验",detail,label,disk,true);Preview(view);
                    var key=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(view),0,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                    view.RaiseEvent(key);Pump(view);
                    Test(key.Handled&&!view.IsVisible&&view.Tag==null,"Esc dismisses without accepting");
                    view=Dialogs.NoticeWindow("试验",detail,label,disk,true);Preview(view);
                    Press(view,Tool(view,"关闭"));Test(!view.IsVisible&&view.Tag==null,"closing the prompt does not accept");
                    view=Dialogs.NoticeWindow("试验",detail,label,disk,true);Preview(view);
                    Press(view,Elements<Button>(view).Single(x=>x.Content as string==label));
                    Test(!view.IsVisible&&true.Equals(view.Tag),"only an explicit choice returns success");
                }
                var info=Dialogs.NoticeWindow("提示","模拟消息",null,false,true);Preview(info);
                var ok=Elements<Button>(info).Single(x=>x.IsDefault);
                Test(ok.Content as string=="知道了"&&!ok.IsCancel,"single-button information prompt");Press(info,ok);
            }
        }finally{Art.SetDay(old);}
    }
    static void Run(){
        var desktop=Desk.Dirs[0];
        var papers=Enumerable.Range(0,101).Select(i=>Path.Combine(desktop,"sample-"+i.ToString("D3")+".txt")).ToArray();
        var items=papers.Concat(new[]{Path.Combine(desktop,"preview.jpg")}).ToList();
        var box=new Box{Name="测试",Glyph=0,W=418,H=420,Items=items};
        var locked=new Box{Name="固定",Glyph=4,X=770,Y=180,W=380,H=400,Locked=true};
        Desk.Data=new Layout{Boxes=new List<Box>{box,locked},Loose=new List<string>{Desk.Bin,Desk.Computer}};
        Desk.Normalize();Desk.Refresh();
        Desk.SetRendering(Desk.Data.Lightweight);
        Test(Desk.Data.Lightweight&&RenderOptions.ProcessRenderMode==System.Windows.Interop.RenderMode.SoftwareOnly,"lightweight rendering by default");
        Desk.SetRendering(false);
        Test(!Desk.Data.Lightweight&&RenderOptions.ProcessRenderMode==System.Windows.Interop.RenderMode.Default,"system renderer available on demand");
        Desk.SetRendering(true);
        var windows=(List<Frame>)typeof(Desk).GetField("windows",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
        var f=windows.First(x=>x.Model==box);Preview(f);
        Test(VisibleCount(f)==96,"pagination first 96");
        Press(f,Tool(f,"下一页"));Test(VisibleCount(f)==6,"pagination remaining 6");
        Press(f,Tool(f,"上一页"));Test(VisibleCount(f)==96,"back to first 96");
        Menu(f,"筛选文件/图片");Test(VisibleCount(f)==1&&box.Items.Count==102,"filter leaves source untouched");
        Menu(f,"筛选 · 图片/全部");Test(VisibleCount(f)==96&&box.Filter=="","clear filter");
        Menu(f,"切换为列表");Test(box.List,"switch to list");
        Menu(f,"图标大小/大");Test(!box.List&&box.Size==2,"switch to large grid");
        Menu(f,"排序与分组/修改时间");Test(box.Sort==3&&box.Desc,"date sort descending");
        Menu(f,"排序与分组/按时间分组");Test(box.Dates,"date grouping");
        Menu(f,"排序与分组/自由排列");Test(box.Sort==0&&!box.Dates,"free order");
        Menu(f,"锁定位置和大小");Test(box.ActiveLock&&!ResizeVisible(f),"local lock removes the resize handle");
        Menu(f,"解锁位置和大小");Test(!box.ActiveLock&&ResizeVisible(f),"unlock restores the resize handle");
        Press(f,Tool(f,"收起"));Test(box.Fold&&f.ActualHeight<40,"collapse header");
        Press(f,Tool(f,"展开"));Test(!box.Fold&&VisibleCount(f)==96,"expand again");
        var flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var request=typeof(Frame).GetMethod("RequestSize",flags);
        typeof(Frame).GetField("resizing",flags).SetValue(f,true);
        typeof(Frame).GetField("moved",flags).SetValue(f,true);
        for(int i=0;i<60;i++)request.Invoke(f,new object[]{250d+i,270d+i});
        typeof(Frame).GetMethod("ApplySize",flags).Invoke(f,null);
        Console.WriteLine("Resize result {0} x {1}, scale {2}, timer active {3}",f.Width,f.Height,Desk.Scale,((DispatcherTimer)typeof(Frame).GetField("resizeTimer",flags).GetValue(f)).IsEnabled);
        // At fractional scaling a native window rounds each edge to a physical pixel.
        Test(Math.Abs((f.Width-309)*Desk.Scale)<.50001&&Math.Abs((f.Height-329)*Desk.Scale)<.50001&&!((DispatcherTimer)typeof(Frame).GetField("resizeTimer",flags).GetValue(f)).IsEnabled,"coalesced resize applies final position and stops timer");
        typeof(Frame).GetField("resizing",flags).SetValue(f,false);
        Menu(f,"图标大小/中");
        int alpha=box.Alpha, width=box.W, height=box.H, tint=box.Tint;
        var references=box.Items.ToArray();
        Menu(f,"背景与边框/全透明背景");
        Test(box.NoFill&&!box.NoEdge,"independent transparent mode");
        Menu(f,"背景与边框/无边框");
        Test(box.NoFill&&box.NoEdge,"clear and borderless simultaneously");
        Menu(f,"背景与边框/边框跟随 Windows 强调色");
        Test(box.SystemBorder&&box.NoFill&&box.NoEdge&&box.Tint==tint,"accent retained while edge hidden");
        Menu(f,"背景与边框/无边框");
        Test(box.SystemBorder&&!box.NoEdge&&box.NoFill,"visible system rim on clear fill");
        Menu(f,"背景与边框/跟随全局设置");
        Test(!box.NoFill&&!box.NoEdge&&!box.SystemBorder&&box.Alpha==alpha&&box.W==width&&box.H==height&&
            references.SequenceEqual(box.Items),"inherit restores original opacity, dimensions and files");
        Desk.Data.UseAccent=Desk.Data.ClearPanel=Desk.Data.Borderless=true;
        Test(box.SystemBorder&&box.NoFill&&box.NoEdge,"global triple inheritance");
        Menu(f,"背景与边框/全透明背景");
        Test(box.SystemBorder&&!box.NoFill&&box.NoEdge&&locked.NoFill,"one override does not affect other properties or frames");
        Desk.Data.UseAccent=Desk.Data.ClearPanel=Desk.Data.Borderless=false;
        Menu(f,"背景与边框/跟随全局设置");
        Menu(f,"全选当前列表");
        var selected=(HashSet<string>)typeof(Frame).GetField("selected",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f);
        Test(selected.Count==102,"select all pages");
        Press(f,Tool(f,"下一页"));Test(selected.Count==102,"selection persists across pages");
        f.Hide();
        var hub=Hub.Preview(0);Preview(hub);
        Test(!typeof(Hub).Assembly.GetManifestResourceNames().Any(n=>new[]{".png",".jpg",".jpeg",".webp"}.Contains(Path.GetExtension(n),StringComparer.OrdinalIgnoreCase))&&
            !Elements<Image>(hub).Any(i=>i.Source!=null&&i.ActualHeight>100)&&
            !Elements<Border>(hub).Any(b=>b.Background is ImageBrush),"no embedded portrait or image sidebar");
        Test(Tool(hub,"新建整理框").IsEnabled&&Tool(hub,"重命名").IsEnabled,"dashboard create and rename buttons");
        HubCenter(hub,Tool(hub,"重命名"),false,"transparent rename button");
        Press(hub,Tool(hub,"一键整理"));Test(Elements<TextBlock>(hub).Any(t=>t.Text=="整理桌面"),"organizer tab");
        Press(hub,Tool(hub,"布局备份"));Test(Elements<TextBlock>(hub).Any(t=>t.Text=="保存布局"),"backup tab");
        Press(hub,Tool(hub,"偏好设置"));Test(Elements<TextBlock>(hub).Any(t=>t.Text=="视觉偏好"),"settings tab");
        Test(Elements<TextBlock>(hub).Any(t=>t.Text=="边框跟随 Windows 强调色")&&
            Elements<TextBlock>(hub).Any(t=>t.Text==SystemAccent.Current),"system accent and color swatch are visible");
        Preview(f);
        foreach(bool on in new[]{true,false}){
            var layoutLock=Elements<CheckBox>(hub).Single(c=>AutomationProperties.GetName(c)=="锁定所有整理框和组件");
            layoutLock.IsChecked=on;layoutLock.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,layoutLock));
            Pump(hub);Pump(f);
            Test(Desk.Data.Locked==on&&box.ActiveLock==on&&locked.ActiveLock&&!box.Locked&&locked.Locked&&ResizeVisible(f)!=on,
                "global lock refreshes the live handle and preserves individual lock choices");
            if(on)Test(f.MenuFor(null).Items.OfType<MenuItem>().Any(i=>i.Header as string=="已全局锁定"&&!i.IsEnabled),
                "a global lock cannot be bypassed from a frame menu");
        }
        f.Hide();
        GestureControls(hub);
        ThemeChanges(hub,f);
        Press(hub,Tool(hub,"我的桌面"));
        Press(hub,Elements<Button>(hub).Single(b=>b.Content as string=="自动排布"));
        Test(locked.X==770&&locked.Y==180,"auto arrange respects locked frame");
        Press(hub,Elements<Button>(hub).Single(b=>b.Content as string=="全部收起"));
        Test(Desk.Data.Boxes.All(b=>b.Fold),"collapse all");
        Press(hub,Elements<Button>(hub).Single(b=>b.Content as string=="全部展开"));
        Test(!Desk.Data.Boxes.Any(b=>b.Fold),"expand all");
        Press(hub,Tool(hub,"关闭"));Test(!hub.IsVisible,"close hub");
        var narrow=Hub.Preview(3,680,480);Preview(narrow);
        GestureControls(narrow);
        narrow.Close();
        var editing=Editor.Preview(box);Preview(editing);
        var entry=Elements<TextBox>(editing).First();
        entry.Text="";Pump(editing);
        Test(!Elements<Button>(editing).First(x=>x.IsDefault).IsEnabled,"reject blank name");
        entry.Text="试验";Pump(editing);
        Test(Elements<Button>(editing).First(x=>x.IsDefault).IsEnabled,"accept valid name");
        Press(editing,Tool(editing,"游戏"));
        var slider=Elements<Slider>(editing).Single();slider.Value=58;Pump(editing);
        Test(Elements<TextBlock>(editing).Any(x=>x.Text=="58 %"),"opacity updates");
        var clear=Elements<CheckBox>(editing).First(x=>x.Content as string=="全透明");
        var edge=Elements<CheckBox>(editing).First(x=>x.Content as string=="无边框");
        clear.IsChecked=true;clear.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,clear));
        edge.IsChecked=true;edge.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,edge));Pump(editing);
        Test(!slider.IsEnabled&&edge.IsChecked==true&&clear.IsChecked==true,"combined editor mode protects opacity value");
        Press(editing,Elements<Button>(editing).Single(b=>b.Content as string=="跟随全局"));
        Test(slider.IsEnabled&&slider.Value==58&&edge.IsChecked==false&&clear.IsChecked==false,"inherited opacity restored in editor");
        Press(editing,Elements<Button>(editing).Single(b=>b.Content as string=="取消"));
        Test(box.Alpha==72&&box.Name=="测试"&&box.Glyph==0,"cancel leaves frame unchanged");
        var original=Desk.Data.Monitor;
        var panel=MeterPanel.Preview();Preview(panel);
        Test(Elements<TextBlock>(panel).Any(t=>t.Text=="系统监控")&&Elements<TextBlock>(panel).Any(t=>t.Text=="边框跟随 Windows 强调色"),
            "monitor settings and accent option available without sampling");
        Test(Desk.MeterSamples.Count==0&&!original.Enabled,"settings preview never starts sampling");
        Press(panel,Elements<Button>(panel).Single(b=>b.Content as string=="取消"));
        Test(ReferenceEquals(original,Desk.Data.Monitor)&&!Desk.Data.Monitor.Enabled,"cancel does not commit draft");
        var rules=Rules.Preview(box);Preview(rules);
        var ruleFields=Elements<TextBox>(rules).ToArray();
        ruleFields.First().Text="sample";Pump(rules);
        Test(Elements<TextBlock>(rules).Any(x=>x.Text.Contains("101")),"rule preview updates with input");
        rules.Close();Test(!Rules.Has(box),"cancel preserves previous rule");
        NamingDialogs();
        ConfirmationChecks();
        CapacityChecks();
    }
    [STAThread] public static int Main(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Desk.Testing=true;
        using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))Desk.Scale=g.DpiX/96.0;
        string home=Path.Combine(Path.GetTempPath(),"Vesperfold.UI."+Guid.NewGuid().ToString("N"));
        Desk.Home=home;Desk.Dirs=new[]{Path.Combine(home,"Desk"),Path.Combine(home,"Public")};
        try{Run();Console.WriteLine("COMPLETE "+count);return 0;}
        catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}
        finally{app.Shutdown();}
    }
}
