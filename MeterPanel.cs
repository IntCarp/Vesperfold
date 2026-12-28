using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

// All controls edit a detached draft. The host alone owns the sampler and the
// live desktop window. Even a preview with an empty history uses MonitorView.
internal sealed class MeterPanel
{
    static MeterPanel current;
    readonly Window window;
    readonly MonitorOptions initial,draft;
    readonly bool preview;
    bool saving,editedDisplay,editedFold,editedWidth,editedLock,resetPosition;
    readonly StackPanel controls = new StackPanel();
    readonly MonitorView view = new MonitorView();
    readonly ScrollViewer viewport=new ScrollViewer{CanContentScroll=false,Focusable=false,
        Background=Brushes.Transparent,ClipToBounds=true,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    readonly Grid surface = new Grid(), ink = new Grid();
    readonly Border plate = new Border{Margin=new Thickness(2),CornerRadius=new CornerRadius(7)};
    readonly Grid caption = Art.GridOf(24,-1,0,22,22);
    readonly Button[] metrics = new Button[labels.Length];
    readonly WrapPanel disks = new WrapPanel{Margin=new Thickness(-3,0,-3,1)};
    readonly TextBlock diskHint=Art.Text("",11.5,Art.Muted);
    readonly TextBlock thermalHint=Art.Text("",11.5,Art.Muted);
    readonly string diskChoices;
    string renderedDrives;
    readonly TextBlock count = Lab.Mono("",12,Art.Mint,true);
    readonly TextBlock size = Lab.Mono("",11.5,Art.Muted);
    readonly TextBlock status = Art.Text("",12,Art.Muted);
    readonly TextBlock time = Lab.Mono("",11,Art.Muted);
    readonly TextBlock frequency = Lab.Mono("",11,Art.Mint,true);
    readonly TextBlock sampleNote = Art.Text("",12,Art.Muted);
    readonly TextBlock widthText = Lab.Mono("",12.5,Art.Mint,true);
    readonly TextBlock alphaText = Lab.Mono("",12.5,Art.Mint,true);
    readonly TextBlock minimum = Art.Text("至少选择一项",11.5,Art.Muted);
    readonly TextBlock location = Art.Text("",12,Art.Muted);
    readonly TextBlock passNote = Art.Text("",11.5,Art.Muted);
    readonly TextBlock hint = Art.Text("",12,Art.Muted);
    static readonly string[] labels={"CPU","内存","GPU","网络收发","磁盘读写","可用空间","CPU 温度","GPU 温度","EC 热区"};
    CheckBox display,layoutLock;
    Button reset,fold;
    Slider opacity,widthSlider;
    int renderedMask=-1;
    readonly bool narrow;

    public static void Open()
    {
        if(current!=null){
            if(current.window.WindowState==WindowState.Minimized)current.window.WindowState=WindowState.Normal;
            current.RefreshPlacement();
            if(!current.preview)current.window.Activate();
            return;
        }
        var next=new MeterPanel(Desk.Testing,0,0);
        current=next;
        next.window.Closed+=delegate{if(current==next)current=null;};
        // Keep desktop gestures available while the settings window is open.
        try{next.window.Show();}
        catch{if(current==next)current=null;throw;}
    }
    public static Window Preview(){return new MeterPanel(true,0,0).window;}
    public static Window Preview(double width,double height){return new MeterPanel(true,width,height).window;}
    internal static void SyncLock()
    {
        var panel=current;
        if(panel==null||panel.saving)return;
        if(panel.layoutLock.IsEnabled==Desk.Data.Locked||(!panel.editedLock&&panel.draft.Locked!=Desk.Data.Monitor.Locked))
            panel.RefreshPlacement();
    }
    public static void UpdateSample()
    {
        var panel=current;
        if(panel==null)return;
        var ui=panel.window.Dispatcher;
        if(!ui.CheckAccess()){
            if(!ui.HasShutdownStarted)ui.BeginInvoke(new Action(UpdateSample));
            return;
        }
        if(!panel.saving&&panel.window.IsVisible&&panel.window.WindowState!=WindowState.Minimized)panel.UpdateValues();
    }

    MeterPanel(bool test,double width,double height)
    {
        preview=test;
        initial=Desk.Data.Monitor.Copy();
        initial.Normalize();
        draft=initial.Copy();
        diskChoices=test?"CDEF":MeterDisks.Available();
        var work=SystemParameters.WorkArea;
        double w=Math.Min(width>0?width:900,work.Width);
        double h=Math.Min(height>0?height:616,work.Height);
        narrow=w<760 || h<490;
        window=Art.Dialog("Vesperfold  ·  系统监控",(int)w,test);
        window.SizeToContent=SizeToContent.Manual;
        window.Height=h;
        // Dialogs.AccentChoice owns the shared accent listener for this window.
        window.Loaded+=delegate{UpdateValues();};
        var outer=new DockPanel();
        if(w<423){double scale=Math.Max(.25,(w-30)/393);outer.LayoutTransform=new ScaleTransform(scale,scale);}
        var head=Toolbar();DockPanel.SetDock(head,Dock.Top);outer.Children.Add(head);
        var foot=Footer();DockPanel.SetDock(foot,Dock.Bottom);outer.Children.Add(foot);
        var stage=PreviewPane();
        Settings();
        if(narrow)
        {
            stage.Height=Math.Min(380,Math.Max(265,h-155));
            var stack=new StackPanel();
            stack.Children.Add(stage);
            controls.Margin=new Thickness(18,13,18,15);
            stack.Children.Add(controls);outer.Children.Add(Scroll(stack));
        }
        else
        {
            var panes=Art.GridOf(Math.Min(386,Math.Floor((w-30)*.44)),-1);
            Art.Put(panes,stage,0);
            controls.Margin=new Thickness(20,13,17,14);
            Art.Put(panes,Scroll(controls),1);
            outer.Children.Add(panes);
        }
        var chrome=Art.Chrome(outer,0);chrome.CornerRadius=new CornerRadius(3);
        window.Content=chrome;
        Redraw();
        window.Activated+=delegate{if(current==this&&!saving)RefreshPlacement();};
    }

    static ScrollViewer Scroll(UIElement content)
    {
        return new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,CanContentScroll=false};
    }
    static Border Strip(UIElement content,bool bottom)
    {
        return new Border{Child=content,Padding=new Thickness(19,11,16,11),
            BorderBrush=Art.Solid(Art.Line),BorderThickness=bottom?new Thickness(0,1,0,0):new Thickness(0,0,0,1)};
    }
    static CheckBox Switch(string name,bool state,Action<bool> change)
    {
        var toggle=new CheckBox{IsChecked=state,VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(toggle,name);
        toggle.Click+=delegate{change(toggle.IsChecked==true);};
        return toggle;
    }
    Border Toolbar()
    {
        var bar=Art.GridOf(42,-1,0,0,38);
        bar.Background=Brushes.Transparent;
        bar.MouseLeftButtonDown+=(s,e)=>{if(!preview&&e.LeftButton==MouseButtonState.Pressed)window.DragMove();};
        var mark=Art.Put(bar,new Border{Height=34,Width=34,Background=Art.Solid(Art.Selected),
            Child=Art.Icon(32,Art.Mint,23),HorizontalAlignment=HorizontalAlignment.Left},0);
        Lab.Bevel(mark,5);
        var title=Art.Put(bar,new StackPanel(),1);
        title.Children.Add(Lab.Mono("SYSTEM MONITOR",10,Art.Mint,true));
        title.Children.Add(Art.Text("系统监控",17,Art.Ink,true));
        Art.Put(bar,Art.Text("显示系统监控",13,Art.Ink,true),2).Margin=new Thickness(0,0,10,0);
        display=Art.Put(bar,Switch("显示系统监控",draft.Enabled,on=>{editedDisplay=true;draft.Enabled=on;Redraw();}),3);
        Art.Put(bar,Art.Flat(16,"关闭",window.Close,Art.Muted,32),4).HorizontalAlignment=HorizontalAlignment.Right;
        return Strip(bar,false);
    }
    Border Footer()
    {
        var row=Art.GridOf(-1,0);
        var info=Art.Put(row,hint,0);
        info.Margin=new Thickness(0,0,8,0);
        info.TextWrapping=TextWrapping.Wrap;
        var save=Art.Button("保存设置",Save,true,18);save.IsDefault=true;
        AutomationProperties.SetName(save,"保存设置");
        var actions=Art.Put(row,Dialogs.Footer(window,save),1);actions.Margin=new Thickness(0);
        return Strip(row,true);
    }
    void RefreshPlacement()
    {
        var live=Desk.Data.Monitor;
        if(!editedDisplay)display.IsChecked=draft.Enabled=live.Enabled;
        if(!editedFold)draft.Fold=live.Fold;
        if(!editedLock)draft.Locked=live.Locked;
        if(!resetPosition)draft.Positioned=live.Positioned;
        if(!editedWidth)widthSlider.Value=draft.Width=live.Width;
        draft.CustomHeight=live.CustomHeight;
        draft.X=live.X;draft.Y=live.Y;
        Redraw();
    }
    MonitorOptions Merged()
    {
        // The desktop widget, its context menu and layout restore can all
        // change live options while this draft is open. Keep untouched fields.
        var next=Desk.Data.Monitor.Copy();
        if(editedDisplay)next.Enabled=draft.Enabled;
        if(editedFold)next.Fold=draft.Fold;
        if(initial.Compact!=draft.Compact)next.Compact=draft.Compact;
        if(initial.Borderless!=draft.Borderless)next.Borderless=draft.Borderless;
        if(initial.ClearPanel!=draft.ClearPanel)next.ClearPanel=draft.ClearPanel;
        if(initial.UseAccent!=draft.UseAccent)next.UseAccent=draft.UseAccent;
        if(initial.ClickThrough!=draft.ClickThrough)next.ClickThrough=draft.ClickThrough;
        if(editedLock&&!Desk.Data.Locked)next.Locked=draft.Locked;
        if(editedWidth)next.Width=draft.Width;
        if(initial.Alpha!=draft.Alpha)next.Alpha=draft.Alpha;
        if(initial.Period!=draft.Period)next.Period=draft.Period;
        if(initial.Mask!=draft.Mask)next.Mask=draft.Mask;
        if(initial.Drives!=draft.Drives)next.Drives=draft.Drives;
        if(initial.DiskSelection!=draft.DiskSelection)next.DiskSelection=draft.DiskSelection;
        if(resetPosition&&!next.Locked&&!Desk.Data.Locked)next.Positioned=false;
        return next;
    }
    void Save()
    {
        if(current!=this||saving||draft.Mask==0)return;
        saving=true;
        try{Desk.SetMonitor(Merged());window.Close();}
        catch(Exception e){saving=false;Desk.Warn(e.GetBaseException().Message);}
    }

    static Brush DraftGrid()
    {
        var tile=new DrawingGroup();
        using(var dc=tile.Open()){
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,24,24));
            var pen=new Pen(Art.Tint(Art.Muted,28),.65);
            dc.DrawLine(pen,new Point(.5,0),new Point(.5,24));
            dc.DrawLine(pen,new Point(0,.5),new Point(24,.5));
            dc.DrawRectangle(Art.Tint(Art.Muted,64),null,new Rect(0,0,1.5,1.5));
        }
        var brush=new DrawingBrush(tile){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,24,24)};
        brush.Freeze();return brush;
    }
    Border PreviewPane()
    {
        var panel=new DockPanel{Margin=new Thickness(18,15,18,14)};
        var header=Art.GridOf(-1,0);
        Art.Put(header,Lab.Mono("VF   /   PREVIEW",11,Art.Mint,true),0);
        Art.Put(header,time,1);DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
        var meta=Art.GridOf(-1,0);meta.Margin=new Thickness(0,5,0,12);
        Art.Put(meta,Art.Text("桌面预览",15.5,Art.Ink,true),0);Art.Put(meta,size,1);
        DockPanel.SetDock(meta,Dock.Top);panel.Children.Add(meta);

        var footer=new StackPanel();
        var row=Art.GridOf(-1,0);row.Margin=new Thickness(0,10,0,0);
        Art.Put(row,status,0);
        fold=Art.Put(row,Art.Button("",delegate{
            editedFold=true;
            draft.Fold=!draft.Fold;
            if(!draft.Fold){editedDisplay=true;draft.Enabled=true;display.IsChecked=true;}
            Redraw();
        }),1);
        fold.Height=28;fold.Padding=new Thickness(10,0,10,0);fold.FontSize=12;
        footer.Children.Add(row);
        sampleNote.Margin=new Thickness(0,8,0,0);
        sampleNote.TextWrapping=TextWrapping.Wrap;
        footer.Children.Add(sampleNote);
        DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);

        var mat=new Grid{ClipToBounds=true,Background=new LinearGradientBrush(
            Art.ColorAt(Art.Day?"#DDEBE6":"#3C5151",255),Art.ColorAt(Art.Day?"#C6D7D8":"#1C292E",255),48)};
        mat.Children.Add(new Border{Background=DraftGrid()});
        TextOptions.SetTextRenderingMode(surface,TextRenderingMode.Grayscale);
        caption.VerticalAlignment=view.VerticalAlignment=VerticalAlignment.Top;
        caption.Margin=new Thickness(11,2,7,0);
        Art.Put(caption,Art.Icon(32,Art.Mint,16),0).HorizontalAlignment=HorizontalAlignment.Left;
        Art.Put(caption,Art.Text("系统监控",12.5,Art.Ink,true),1);
        Art.Put(caption,frequency,2).Margin=new Thickness(0,0,8,0);
        Art.Put(caption,Art.Icon(23,Art.Ink,16),3);
        surface.Children.Add(plate);surface.Children.Add(ink);
        viewport.Content=view;ink.Children.Add(viewport);ink.Children.Add(caption);
        var fit=new Viewbox{Child=surface,Margin=new Thickness(12,9,12,9),Stretch=Stretch.Uniform,
            StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        mat.Children.Add(fit);
        var frame=new Border{Child=mat,BorderBrush=Art.Solid(Art.Line),BorderThickness=new Thickness(1)};
        Lab.Bevel(frame,10);panel.Children.Add(frame);
        return new Border{Child=panel,Background=Art.Solid(Art.Surface)};
    }
    void Section(string code,string title,FrameworkElement right=null)
    {
        var bar=Art.GridOf(31,-1,0);bar.Margin=new Thickness(0,code=="01"?0:12,0,5);
        Art.Put(bar,Lab.Mono(code,12,Art.Mint,true),0);
        Art.Put(bar,Art.Text(title,14,Art.Ink,true),1);
        if(right!=null)Art.Put(bar,right,2);
        controls.Children.Add(bar);
    }
    CheckBox Pair(string a,bool one,Action<bool> changeA,string b,bool two,Action<bool> changeB)
    {
        var row=Art.GridOf(-1,-1);
        var toggle=Switch(a,one,changeA);
        var left=Art.Put(row,Dialogs.Row(a,toggle),0);
        left.Margin=new Thickness(0,5,13,5);
        var right=Art.Put(row,Dialogs.Row(b,Switch(b,two,changeB)),1);
        right.Margin=new Thickness(12,5,0,5);
        controls.Children.Add(row);
        return toggle;
    }
    Slider Range(string label,int lo,int hi,int start,TextBlock value,Action<int> change)
    {
        var row=Art.GridOf(99,-1,76);row.Margin=new Thickness(0,2,0,2);
        Art.Put(row,Art.Text(label),0);
        var slider=Art.Put(row,new Slider{Minimum=lo,Maximum=hi,Value=start,TickFrequency=1,
            SmallChange=1,LargeChange=5,IsSnapToTickEnabled=true,IsMoveToPointEnabled=true},1);
        slider.ValueChanged+=delegate{change((int)Math.Round(slider.Value));};
        AutomationProperties.SetName(slider,label);
        Art.Put(row,value,2).TextAlignment=TextAlignment.Right;
        controls.Children.Add(row);return slider;
    }
    void Settings()
    {
        var badge=new StackPanel{Orientation=Orientation.Horizontal};
        minimum.Margin=new Thickness(0,0,13,0);badge.Children.Add(minimum);badge.Children.Add(count);
        Section("01","监控项目",badge);
        var grid=new UniformGrid{Columns=3,Margin=new Thickness(-3,0,-3,0)};
        for(int i=0;i<metrics.Length;i++){
            int id=i;
            var button=metrics[i]=Art.Button("",()=>Choose(id));
            if(i==8)button.ToolTip="读取 Windows 的 ECTZ 热区温度，和 CPU 温度分开显示。";
            button.Height=31;button.Margin=new Thickness(3);button.Padding=new Thickness(3,0,3,0);button.BorderThickness=new Thickness(1);
            grid.Children.Add(button);
        }
        controls.Children.Add(grid);
        thermalHint.Margin=new Thickness(0,3,0,4);
        thermalHint.TextWrapping=TextWrapping.Wrap;
        controls.Children.Add(thermalHint);
        controls.Children.Add(new TextBlock{Text="监控磁盘  ·  可多选",FontSize=12.5,FontWeight=FontWeights.SemiBold,
            Foreground=Art.Solid(Art.Ink),Margin=new Thickness(0,6,0,2)});
        controls.Children.Add(disks);
        diskHint.TextWrapping=TextWrapping.Wrap;diskHint.Margin=new Thickness(0,0,0,5);controls.Children.Add(diskHint);
        var periods=new[]{1,2,5};
        controls.Children.Add(Dialogs.Row("刷新间隔",Dialogs.Segment(new[]{"1 秒","2 秒","5 秒"},Array.IndexOf(periods,draft.Period),i=>{draft.Period=periods[i];Redraw();})));
        Section("02","外观",Dialogs.Segment(new[]{"紧凑","详细"},draft.Compact?0:1,i=>{draft.Compact=i==0;Redraw();}));
        widthSlider=Range("面板宽度",MonitorOptions.MinWidth,MonitorOptions.MaxWidth,draft.Width,widthText,n=>{
            if(n!=draft.Width){editedWidth=true;draft.Width=n;Redraw();}
        });
        opacity=Range("背景不透明度",5,90,(int)Math.Round(draft.Alpha*100/255.0),alphaText,
            n=>{draft.Alpha=(int)Math.Round(255.0*n/100.0);Redraw();});
        Pair("无边框",draft.Borderless,on=>{draft.Borderless=on;Redraw();},
            "全透明背景",draft.ClearPanel,on=>{draft.ClearPanel=on;Redraw();});
        controls.Children.Add(Dialogs.AccentChoice(Switch("边框跟随 Windows 强调色",draft.UseAccent,on=>{draft.UseAccent=on;Redraw();})));
        Section("03","桌面交互");
        layoutLock=Pair("锁定布局",draft.Locked,on=>{editedLock=true;draft.Locked=on;Redraw();},
            "鼠标穿透",draft.ClickThrough,on=>{draft.ClickThrough=on;Redraw();});
        passNote.TextWrapping=TextWrapping.Wrap;passNote.Margin=new Thickness(0,1,0,7);controls.Children.Add(passNote);
        var pos=Art.GridOf(-1,0);
        Art.Put(pos,location,0);
        reset=Art.Put(pos,Art.Button("恢复自动位置",()=>{resetPosition=true;draft.Positioned=false;Redraw();},false,29),1);
        AutomationProperties.SetName(reset,"恢复自动位置");
        reset.Height=29;reset.Padding=new Thickness(9,0,9,0);
        controls.Children.Add(pos);
    }
    void Choose(int i)
    {
        int next=draft.Mask^(1<<i);
        if(next==0){minimum.Foreground=Art.Solid(Lab.Orange);return;}
        if((draft.Mask&48)!=0)draft.DiskSelection=draft.Mask&48;
        draft.Mask=next;minimum.Foreground=Art.Solid(Art.Muted);
        Redraw();
    }
    void SelectDisk(string key)
    {
        int diskMask=draft.Mask&48;
        if(key=="off"){
            if(diskMask!=0)draft.DiskSelection=diskMask;
            if((draft.Mask&~48)==0){
                // With only disk metrics remaining, removing them should never
                // quietly subscribe to a different sensor.
                editedDisplay=true;draft.Enabled=false;display.IsChecked=false;
                Redraw();return;
            }
            draft.Mask&=~48;
        }else{
            bool wasOff=diskMask==0;
            if(wasOff)draft.Mask|=draft.DiskSelection;
            if(key=="")draft.Drives="";
            else if(wasOff)draft.Drives=key;
            else if(draft.Drives.Contains(key)){
                if(draft.Drives.Length==1){SelectDisk("off");return;}
                draft.Drives=draft.Drives.Replace(key,"");
            }else draft.Drives=MeterDisks.Normalize(draft.Drives+key);
        }
        minimum.Foreground=Art.Solid(Art.Muted);
        Redraw();
    }
    void DiskButton(string key,string text,bool on,string help)
    {
        var b=Art.Button(text,()=>SelectDisk(key));
        b.Height=28;b.MinWidth=42;b.Padding=new Thickness(8,0,8,0);
        b.Margin=new Thickness(3);b.BorderThickness=new Thickness(1);
        b.Background=Art.Solid(on?Art.Selected:Art.Surface);
        b.Foreground=Art.Solid(on?Art.Mint:Art.Muted);
        b.BorderBrush=Art.Solid(on?(Art.Day?"#67AA96":"#507F71"):Art.Line);
        b.ToolTip=help;
        AutomationProperties.SetName(b,text+(on?" 已选":" 未选"));
        disks.Children.Add(b);
    }
    void DrawDisks()
    {
        bool active=(draft.Mask&48)!=0;
        diskHint.Text=!active?"磁盘采样已关闭。选择盘符可重新开启。":
            !draft.Enabled&&(draft.Mask&~48)==0?"当前只有磁盘项目，已关闭整个组件。重新显示时保留选择。":draft.Drives.Length==0?
            "总览显示合计读写和系统盘空间。选盘后按盘分行显示。":"再点一次取消选择。取消最后一个盘会关闭磁盘监控。";
        string key=(active?"on":"off")+draft.Drives;
        if(renderedDrives==key)return;
        renderedDrives=key;
        disks.Children.Clear();
        DiskButton("","总览",active&&draft.Drives.Length==0,"合计读写速度，显示系统盘可用空间");
        foreach(char c in MeterDisks.Normalize(diskChoices+draft.Drives)){
            bool present=diskChoices.IndexOf(c)>=0;
            DiskButton(c.ToString(),c+":"+(present?"":" 离线"),active&&draft.Drives.IndexOf(c)>=0,
                present?"单独显示 "+c+": 盘的已选指标":"磁盘离线，重新连接后恢复");
        }
        DiskButton("off","关闭磁盘",!active,"停止读取磁盘速度和空间，保留盘符选择");
    }
    void DrawSelections()
    {
        DrawDisks();
        if(renderedMask==draft.Mask)return;
        renderedMask=draft.Mask;
        int selected=0;
        for(int i=0;i<metrics.Length;i++){
            bool on=(draft.Mask&(1<<i))!=0;
            if(on)selected++;
            var button=metrics[i];
            button.Background=Art.Solid(on?Art.Selected:Art.Surface);
            button.BorderBrush=Art.Solid(on?(Art.Day?"#67AA96":"#507F71"):Art.Line);
            var row=new StackPanel{Orientation=Orientation.Horizontal};
            row.Children.Add(Art.Icon(on?18:17,on?Art.Mint:Art.Muted,14));
            var label=Art.Text(labels[i],12.5,on?Art.Ink:Art.Muted,true);label.Margin=new Thickness(6,0,0,0);
            row.Children.Add(label);button.Content=row;
            AutomationProperties.SetName(button,labels[i]+(on?" 已选":" 未选"));
        }
        count.Text=selected.ToString("00")+" / "+metrics.Length.ToString("00");
        thermalHint.Visibility=(draft.Mask&448)==0?Visibility.Collapsed:Visibility.Visible;
        thermalHint.Text=((draft.Mask&64)!=0?"CPU 需要本机提供温度传感器。":"")+
            ((draft.Mask&128)!=0?"GPU 优先读取 NVIDIA 驱动。":"")+
            ((draft.Mask&256)!=0?"EC 热区取自 Windows ECTZ，和 CPU 温度分开显示。":"")+
            "无读数时显示 —。";
    }
    void Redraw()
    {
        DrawSelections();
        widthText.Text=draft.Width+" DIP";
        alphaText.Text=draft.ClearPanel?"0 %":Math.Round(draft.Alpha*100/255.0)+" %";
        opacity.IsEnabled=!draft.ClearPanel;opacity.Opacity=draft.ClearPanel?.38:1;
        bool locked=draft.Locked||Desk.Data.Locked;
        layoutLock.IsEnabled=!Desk.Data.Locked;
        layoutLock.IsChecked=locked;
        layoutLock.ToolTip=Desk.Data.Locked?"已全局锁定位置和大小":"锁定位置和大小，仍可在此处调整宽度";
        widthSlider.ToolTip=locked?"锁定时仍可通过设置调整宽度。":"拖动桌面组件右下角可调整宽高，右键选择“恢复自动尺寸”。";
        passNote.Foreground=Art.Solid(draft.ClickThrough?Lab.Orange:Art.Muted);
        bool overflow=draft.NaturalHeight>Math.Min(draft.ExpandedHeight,SystemParameters.WorkArea.Height);
        string lockHint=Desk.Data.Locked?"已全局锁定位置和大小。":locked?"已锁定位置和大小。":"";
        passNote.Text=lockHint+(draft.ClickThrough?
            (overflow?"请关闭鼠标穿透以滚动查看其余指标。":"鼠标穿透已开启，可从托盘重新打开监控设置。"):
            overflow?"滚轮可查看更多指标。":locked?"仍可在此处调整宽度。":
            "拖动桌面组件右下角调整宽高，右键选择“恢复自动尺寸”。");
        reset.IsEnabled=draft.Positioned&&!locked;
        location.Text=draft.Positioned?"手动定位   "+draft.X+" , "+draft.Y:"自动定位";
        fold.Content=draft.Fold?"展开并恢复采集":"收起并暂停采集";
        fold.Foreground=Art.Solid(draft.Fold?Art.Mint:Art.Ink);
        hint.Text=!draft.Enabled?"保存后隐藏监控，保留所有设置":draft.Fold?"保存后收起监控，暂停采集":Desk.Hidden?"显示整理框后恢复监控和采集":"保存后更新桌面监控";
        // Bound the preview even for a large, manually resized widget.
        // Keep the title fixed and allow scrolling through every metric.
        double height=draft.Fold?draft.Height:Math.Max(draft.MinHeight,draft.Height);
        surface.Width=Math.Min(draft.Width,450);
        surface.Height=Math.Min(height,narrow?240:420);
        size.Text=draft.Width+" × "+height+" DIP";
        size.ToolTip=surface.Width<draft.Width||surface.Height<height?"预览按可用空间显示，标注为桌面设置尺寸。":null;
        caption.Height=draft.Fold?29:draft.Compact?24:33;
        if(caption.Children.Count==5)caption.Children.RemoveAt(4);
        Art.Put(caption,Art.Icon(draft.Fold?12:13,Art.Ink,15),4);
        frequency.Text=draft.Fold?"已暂停":draft.Period+" S";
        bool scroll=!draft.Fold&&surface.Height<draft.NaturalHeight;
        viewport.Visibility=draft.Fold?Visibility.Collapsed:Visibility.Visible;
        viewport.IsHitTestVisible=scroll;
        viewport.VerticalScrollBarVisibility=scroll?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled;
        viewport.Margin=new Thickness(10,draft.Compact?26:35,scroll?3:10,draft.Compact?5:10);
        MonitorView.PaintSurface(draft,plate,ink,caption,view);
        UpdateValues();
        if(!draft.Fold)draft.FitRows(view,surface.Height-(draft.Compact?31:45));
    }
    void UpdateValues()
    {
        var samples=Desk.MeterSamples;
        var last=samples==null||samples.Count==0?null:samples[samples.Count-1];
        if(draft.UseAccent&&!draft.Borderless)MonitorView.PaintEdge(draft,plate);
        status.Text=draft.Fold?"已收起":last==null?"暂无采样":"最近读数";
        time.Text=last==null?"-- : -- : --":last.At.ToString("HH:mm:ss");
        sampleNote.Text=last==null?"关闭或收起监控时停止采集。横线表示暂无读数。":
            "关闭或收起监控时停止采集。新增项目在保存后生效。";
        if(!draft.Fold)view.Render(samples,draft.Mask,draft.Compact,draft.Drives);
    }
}
