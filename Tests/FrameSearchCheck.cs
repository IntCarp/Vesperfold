using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

// Pure WPF layout and routed-event checks. No windows are shown. All samples
// use relative names and in-memory models, with no desktop input or file writes.
internal static class FrameSearchCheck {
    static int checks;
    internal static void Check(bool ok,string message){
        if(!ok)throw new InvalidOperationException(message);
        Console.WriteLine("PASS "+message);checks++;
    }
    [STAThread] public static int Main(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        try{
            Desk.Testing=true;Desk.Scale=1;
            Desk.Data=new Layout{SearchButton=true,Dbl=true,DblScope=2,Managed=false};
            Frame.VerifyFrameSearch();
            Check(app.Windows.Cast<Window>().All(w=>!w.IsVisible),"no visible window");
            Console.WriteLine("COMPLETE "+checks);return 0;
        }catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}
        finally{app.Shutdown();}
    }
}

internal sealed partial class Frame {
    sealed class KeySource:PresentationSource {
        public override Visual RootVisual {get;set;}
        public override bool IsDisposed {get{return false;}}
        protected override CompositionTarget GetCompositionTargetCore(){return null;}
    }
    bool QueryKey(Key key){
        var e=new KeyEventArgs(Keyboard.PrimaryDevice,new KeySource(),0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};
        RaiseEvent(e);return e.Handled;
    }
    void LayoutForSearch(){
        for(int i=0;i<3;i++){
            root.Measure(new Size(Width,Height));
            root.Arrange(new Rect(0,0,Width,Height));root.UpdateLayout();
            Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
        }
    }
    static void SearchClick(Button b){b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    internal static void VerifyFrameSearch(){
        Action<bool,string> check=FrameSearchCheck.Check;
        var box=new Box{Name="常用资料",H=190,W=388};
        var map=new Box{Name="映射",Kind="map",List=true,Sort=1,W=265,Source="父目录"};
        map.Live.AddRange(new[]{"父目录/夏荷.png","父目录/寒汀.jpg","父目录/墨色.txt"});
        for(int i=0;i<210;i++)box.Items.Add((i%2==0?"汀舟":"荷叶")+i.ToString("000")+".PDF");
        var snapshot=box.Items.ToArray();
        Desk.Data.Boxes.Add(box);Desk.Data.Boxes.Add(map);
        var a=new Frame(box);var b=new Frame(map);var loose=new Frame(null);
        a.page=1;a.Build();b.Build();loose.Build();
        a.LayoutForSearch();
        check(a.tiles.Children.Count==96&&a.page==1&&a.pager.Visibility==Visibility.Visible,"full view starts on page two");
        a.viewer.ScrollToVerticalOffset(133);a.LayoutForSearch();
        double before=a.viewer.VerticalOffset;
        check(before>0,"nonzero scroll fixture");
        SearchClick(a.search);a.LayoutForSearch();
        check(a.FrameSearching&&a.title.Visibility==Visibility.Collapsed&&a.frameQuery.ActualWidth>100&&
            InputMethod.GetIsInputMethodEnabled(a.frameQuery)&&Application.Current.Windows.Count==3,"inline input with IME, no new page");
        check(!a.QueryKey(Key.ImeProcessed)&&!a.QueryKey(Key.Enter)&&a.FrameSearching,"composition and enter pass through");
        a.frameQuery.Text=" 汀舟 ";a.LayoutForSearch();
        check(a.visible.Count==105&&a.page==0&&a.viewer.VerticalOffset==0&&a.tiles.Children.Count==96&&a.badge.Text=="105/210","Chinese search ahead of paging");
        check(!b.FrameSearching&&b.visible.Count==3&&loose.search==null&&!loose.FrameSearching,"other frames and loose icons untouched");
        SearchClick((Button)a.pager.Children[2]);a.LayoutForSearch();
        check(a.page==1&&a.tiles.Children.Count==9&&a.visible.All(x=>x.StartsWith("汀舟")),"result pagination");
        a.frameQuery.Text="舟206.pdf";a.LayoutForSearch();
        check(a.page==0&&a.visible.SequenceEqual(new[]{"汀舟206.PDF"})&&a.pager.Visibility==Visibility.Collapsed,"case-insensitive filename and extension");
        a.frameQuery.Clear();a.LayoutForSearch();
        check(a.FrameSearching&&a.visible.Count==210&&a.page==1&&Math.Abs(a.viewer.VerticalOffset-before)<1,"clearing restores page and scroll");
        a.frameQuery.Text="荷叶";a.Select(a.visible[0],ModifierKeys.None);a.Select(a.visible[3],ModifierKeys.Shift);
        check(a.Selection(a.visible[0]).SequenceEqual(a.visible.Take(4)),"selection and drag set use only visible results");
        SearchClick(b.search);b.frameQuery.Text="寒";b.LayoutForSearch();
        check(b.visible.Count==1&&b.counter.Visibility==Visibility.Collapsed&&a.visible.Count==105,"independent map and regular queries");
        map.Live=new List<string>{"父目录/寒汀.jpg","父目录/寒竹.PNG","父目录/寒风.txt"};
        map.Filter="图片";b.Build();
        check(b.visible.Count==2&&b.frameQuery.Text=="寒"&&map.Paths.Count==3,"live refresh intersects category filter");
        b.frameQuery.Text="父目录";
        check(b.visible.Count==0&&b.tiles.Children.OfType<TextBlock>().Single().Text.Contains("清空搜索"),"no parent-path false positives");
        b.ClearFrameQuery();
        check(map.Filter=="图片"&&b.visible.Count==2,"no-result clear preserves category");
        b.frameQuery.Text="寒竹";Art.SetDay(true);b.Restyle();
        check(b.visible.Count==1&&b.frameQuery.Text=="寒竹","theme refresh preserves filter");
        map.W=146;b.Build();b.LayoutForSearch();
        check(b.search.Visibility==Visibility.Visible&&b.frameQuery.ActualWidth>35,"clear remains reachable if narrowed");
        SearchClick(b.search);
        check(!b.FrameSearching&&b.visible.Count==2&&b.search.Visibility==Visibility.Collapsed,"close restores original width rule");
        check(a.QueryKey(Key.Escape)&&!a.FrameSearching&&!a.QueryKey(Key.Escape),"Esc only consumed for open search");
        a.LayoutForSearch();
        check(a.page==1&&Math.Abs(a.viewer.VerticalOffset-before)<1&&a.visible.SequenceEqual(snapshot)&&box.Items.SequenceEqual(snapshot),"Esc restores page, scroll, order and source");
        box.Fold=true;a.Build();SearchClick(a.search);a.frameQuery.Text="206";
        check(a.BodyVisible&&box.Fold&&a.visible.Count==1&&a.hoverPinned,"temporary expansion without changing Fold");
        a.Toggle();
        check(!a.BodyVisible&&box.Fold&&!a.FrameSearching&&!Desk.HasUndo,"folded search exits without settings or undo changes");
        box.Fold=false;a.Build();SearchClick(a.search);a.frameQuery.Text="不存在";
        Desk.Data.SearchButton=false;a.Build();
        check(!a.FrameSearching&&a.visible.Count==210&&a.search.Visibility==Visibility.Collapsed,"disabling button leaves no hidden filter");
    }
}
