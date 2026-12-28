using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Collections.Generic;
using System.Windows.Shapes;

internal static class Dialogs {
    // All application confirmations share the active palette. The operating
    // system still owns its own pickers, permissions and recycle-bin prompts.
    public static bool Notice(string title,string message,string action=null,bool disk=false){
        var app=Application.Current;
        bool ask=action!=null;
        if(!Desk.Closing&&app!=null&&app.Dispatcher.CheckAccess()&&!app.Dispatcher.HasShutdownStarted){
            try{
                var dialog=NoticeWindow(title,message,action,disk,false);
                var owner=app.Windows.OfType<Window>().FirstOrDefault(x=>x.IsActive&&x.IsVisible);
                if(owner!=null&&owner!=dialog){
                    dialog.Owner=owner;dialog.WindowStartupLocation=WindowStartupLocation.CenterOwner;
                    dialog.SizeChanged+=KeepInWorkArea;
                }
                return dialog.ShowDialog()==true;
            }catch(Exception){
                // Leave confirmation opt-in even if the WPF host is already shutting down.
            }
        }
        return MessageBox.Show(message,"Vesperfold · "+title,ask?MessageBoxButton.OKCancel:MessageBoxButton.OK,
            disk?MessageBoxImage.Warning:ask?MessageBoxImage.Question:MessageBoxImage.Information,
            ask?MessageBoxResult.Cancel:MessageBoxResult.OK)==MessageBoxResult.OK;
    }
    internal static void KeepInWorkArea(object sender,SizeChangedEventArgs e){
        var w=(Window)sender;
        if(double.IsNaN(w.Top)||double.IsNaN(w.Left)||Desk.Scale<=0||!w.IsVisible)return;
        var hwnd=new System.Windows.Interop.WindowInteropHelper(w).Handle;
        if(hwnd==IntPtr.Zero)return;
        var bounds=System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
        var area=new Rect(Desk.Dip(bounds.Left),Desk.Dip(bounds.Top),Desk.Dip(bounds.Width),Desk.Dip(bounds.Height));
        double x=Math.Max(area.Left,Math.Min(w.Left,area.Right-e.NewSize.Width));
        double y=VisibleTop(w.Top,e.NewSize.Height,area);
        if(Math.Abs(y-w.Top)>.1)w.Top=y;
        if(Math.Abs(x-w.Left)>.1)w.Left=x;
    }
    internal static double VisibleTop(double current,double height,Rect area){
        return Math.Max(area.Top,Math.Min(current,area.Bottom-height));
    }
    internal static Window NoticeWindow(string heading,string message,string action,bool disk,bool testing){
        var w=Art.Dialog("Vesperfold · "+heading,disk?506:450,testing);
        var container=new StackPanel();
        bool ask=action!=null;
        var head=Art.GridOf(47,-1,32);
        head.Background=Brushes.Transparent;head.Margin=new Thickness(0,0,0,16);
        head.MouseLeftButtonDown+=(s,e)=>{if(!testing&&e.LeftButton==MouseButtonState.Pressed)w.DragMove();};
        var accent=disk?Lab.Orange:Art.Mint;
        var symbol=Art.Put(head,new Border{Width=36,Height=36,CornerRadius=new CornerRadius(11),
            Background=Art.Tint(accent,31),Child=Art.Icon(disk?46:ask?38:47,accent,20)},0);
        symbol.HorizontalAlignment=HorizontalAlignment.Left;
        Art.Put(head,Art.Text(heading,16.5,Art.Ink,true),1);
        Art.Put(head,Art.Flat(16,"关闭",w.Close,Art.Muted,30),2);
        container.Children.Add(head);
        var copy=new StackPanel();
        if(disk&&ask){
            var caption=Art.Text("此操作会更改磁盘上的文件或文件夹",12,Lab.Orange,true);
            caption.TextWrapping=TextWrapping.Wrap;caption.Margin=new Thickness(0,0,0,7);copy.Children.Add(caption);
        }
        var content=Art.Text(message??"",13.3);
        content.TextWrapping=TextWrapping.Wrap;content.TextTrimming=TextTrimming.None;
        content.Margin=new Thickness(0,0,4,0);content.LineHeight=21;copy.Children.Add(content);
        var scroller=new ScrollViewer{Content=copy,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=Math.Max(68,Math.Min(362,w.MaxHeight-213)),Focusable=false};
        container.Children.Add(new Border{Background=Art.Solid(Art.Surface),CornerRadius=new CornerRadius(11),
            BorderBrush=Art.Solid(Art.Line),BorderThickness=new Thickness(.75),Padding=new Thickness(14,11,10,13),Child=scroller});
        var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,18,0,0)};
        var accept=Art.Button(action??"知道了",()=>{
            if(testing){w.Tag=true;w.Close();}else w.DialogResult=true;
        },true);
        accept.MinWidth=90;accept.IsDefault=!ask;
        if(disk&&ask){accept.Background=Art.Solid(Art.Warning);accept.Foreground=Art.Solid(Art.OnMint);}
        Button first=accept;
        if(ask){
            var cancel=Art.Button("取消",w.Close);cancel.IsCancel=true;cancel.IsDefault=true;cancel.MinWidth=75;
            cancel.Margin=new Thickness(0,0,9,0);row.Children.Add(cancel);first=cancel;
        }
        row.Children.Add(accept);container.Children.Add(row);w.Content=Art.Chrome(container,21);
        if(!testing)w.Loaded+=delegate{first.Focus();};
        return w;
    }
    public static string Ask(string title,string initial,int selectLength=-1){
        var w=Art.Dialog(title,430);
        var stack=new StackPanel();
        stack.Children.Add(Art.TitleBar(w,title,5));
        var field=new TextBox{Text=initial??"",MaxLength=255};
        stack.Children.Add(field);
        var ok=Art.Button("确定",()=>w.DialogResult=true,true);
        ok.IsDefault=true;ok.MinWidth=72;
        field.TextChanged+=delegate{ok.IsEnabled=!String.IsNullOrWhiteSpace(field.Text);};
        ok.IsEnabled=!String.IsNullOrWhiteSpace(field.Text);
        stack.Children.Add(Footer(w,ok));
        w.Content=Art.Chrome(stack);
        w.Loaded+=delegate{
            field.Focus();
            if(selectLength>0)field.Select(0,Math.Min(field.Text.Length,selectLength));
            else field.SelectAll();
        };
        return w.ShowDialog()==true?field.Text.Trim():null;
    }
    public static StackPanel Footer(Window w,Button primary){
        var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,20,0,0)};
        var cancel=Art.Button("取消",w.Close);cancel.Margin=new Thickness(0,0,9,0);
        row.Children.Add(cancel);row.Children.Add(primary);return row;
    }
    public static Grid AccentChoice(CheckBox toggle){
        const string title="边框跟随 Windows 强调色";
        System.Windows.Automation.AutomationProperties.SetName(toggle,title);
        var row=Art.GridOf(20,64,0);
        var chip=Art.Put(row,new Border{Width=14,Height=14,CornerRadius=new CornerRadius(2),BorderBrush=Art.Tint(Art.Ink,92),BorderThickness=new Thickness(.7)},0);
        var code=Art.Put(row,Lab.Mono("",11,Art.Muted),1);Art.Put(row,toggle,2);
        Action refresh=()=>{chip.Background=Art.Solid(SystemAccent.Current);code.Text=SystemAccent.Current;};
        bool watching=false;
        row.Loaded+=delegate{
            if(watching)return;
            watching=true;Desk.AccentPreview(true);SystemAccent.Changed+=refresh;refresh();
        };
        row.Unloaded+=delegate{
            if(!watching)return;
            watching=false;SystemAccent.Changed-=refresh;Desk.AccentPreview(false);
        };
        var choice=Row(title,row);
        choice.ToolTip="无边框时保留这个选择，显示边框后生效";
        return choice;
    }
    public static Grid Row(string title,FrameworkElement control,string detail=null){
        var row=Art.GridOf(-1,0);
        row.Margin=new Thickness(0,5,0,5);
        var desc=Art.Put(row,new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0)},0);
        desc.Children.Add(Art.Text(title));
        if(!String.IsNullOrEmpty(detail)){var hint=Art.Text(detail,11.5,Art.Muted);hint.Margin=new Thickness(0,3,0,0);hint.TextWrapping=TextWrapping.Wrap;desc.Children.Add(hint);}
        Art.Put(row,control,1);return row;
    }
    public static StackPanel Segment(string[] options,int initial,Action<int> update){
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        Action<int> refresh=i=>{
            int n=0;
            foreach(Button child in row.Children){
                bool active=n++==i;
                child.Background=Art.Solid(active?Art.Selected:Art.Soft);
                child.Foreground=Art.Solid(active?Art.Mint:Art.Muted);
                child.BorderBrush=active?Art.Tint(Art.Mint,128):Art.Solid(Art.Line);
            }
        };
        for(int i=0;i<options.Length;i++){
            int n=i;var item=Art.Button(options[i],()=>{refresh(n);update(n);});
            item.Margin=new Thickness(5,0,0,0);item.BorderThickness=new Thickness(1);
            item.Height=29;item.Padding=new Thickness(12,4,12,4);item.FontSize=12.5;
            row.Children.Add(item);
        }
        refresh(initial);return row;
    }
}

internal sealed class Editor {
    readonly Box box;
    readonly bool creating,preview;
    readonly string initialName;
    int glyph,tint,size,alpha,borderless,clear,system;
    bool list,locked;
    readonly Window window;
    TextBox field;
    Button submit;
    readonly List<Button> markers=new List<Button>(),swatches=new List<Button>();
    Border emblem;
    TextBlock amount;

    public static bool Show(Box b,bool add=false){
        var ed=new Editor(b,add,false);
        return ed.window.ShowDialog()==true;
    }
    public static Window Preview(Box b,bool add=false,double availableHeight=0){return new Editor(b,add,true,availableHeight).window;}
    public static void Rename(Box b){
        if(b==null||!Desk.Data.Boxes.Contains(b))return;
        RenameDialog(b,false).ShowDialog();
    }
    public static Window RenameDialog(Box b,bool testing){
        var w=Art.Dialog("重命名整理框",426,testing);
        var body=new StackPanel();
        body.Children.Add(Art.TitleBar(w,"重命名整理框",37));
        var row=Art.GridOf(48,-1);
        string color=Art.ColorOf(b);
        Art.Put(row,new Border{Width=38,Height=38,HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new CornerRadius(10),
            Background=Art.Tint(color,26),Child=Art.Icon(b.Glyph,color,21)},0);
        var name=Art.Put(row,new TextBox{Text=b.Caption,MaxLength=64,ToolTip="整理框名称",Height=40},1);
        System.Windows.Automation.AutomationProperties.SetName(name,"整理框名称");
        body.Children.Add(row);
        var help=Art.GridOf(-1,52);help.Margin=new Thickness(0,9,0,0);
        var note=Art.Put(help,Art.Text(b.Map?"只改显示名称，原文件夹名称不变。":"只改框名，里面的文件保持原名。",12,Art.Muted),0);
        var count=Art.Put(help,Lab.Mono("",11.5),1);count.TextAlignment=TextAlignment.Right;
        body.Children.Add(help);
        var submit=Art.Button("确认改名",()=>{
            if(!Box.ValidTitle(name.Text))return;
            if(Desk.Rename(b,name.Text))w.Close();
        },true);submit.IsDefault=true;submit.MinWidth=94;
        Action check=()=>{
            int length=name.Text.Trim().Length;count.Text=length+" / 64";
            submit.IsEnabled=Box.ValidTitle(name.Text);
            count.Foreground=Art.Solid(submit.IsEnabled?Art.Muted:Art.Warning);
            note.Text=!submit.IsEnabled?"请输入 1 到 64 个字符":b.Map?"只改显示名称，原文件夹名称不变。":"只改框名，里面的文件保持原名。";
        };
        name.TextChanged+=delegate{check();};check();
        body.Children.Add(Dialogs.Footer(w,submit));w.Content=Art.Chrome(body,22);
        w.Loaded+=delegate{if(!testing)name.Focus();name.SelectAll();};
        return w;
    }
    Editor(Box b,bool add,bool testing,double availableHeight=0){
        box=b;creating=add;preview=testing;initialName=b.Caption;
        glyph=b.Glyph;tint=b.Tint;size=b.Size;alpha=b.Alpha;list=b.List;locked=b.Locked;
        borderless=b.Borderless;clear=b.ClearPanel;system=b.UseAccent;
        window=Art.Dialog(add?"新建整理框":"编辑整理框",464,testing);
        if(availableHeight>0)window.MaxHeight=Math.Min(window.MaxHeight,availableHeight);
        if(add&&!testing)window.SizeChanged+=Dialogs.KeepInWorkArea;
        var outer=new StackPanel();
        outer.Children.Add(Art.TitleBar(window,window.Title,add?40:36));
        var body=new StackPanel();
        var scroll=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=Math.Max(84,window.MaxHeight-190)};
        outer.Children.Add(scroll);
        var line=Art.GridOf(44,-1);
        body.Children.Add(line);
        emblem=Art.Put(line,new Border{Width=36,Height=36,CornerRadius=new CornerRadius(10),HorizontalAlignment=HorizontalAlignment.Left},0);
        field=Art.Put(line,new TextBox{Text=initialName,MaxLength=64,ToolTip="整理框名称"},1);
        System.Windows.Automation.AutomationProperties.SetName(field,"整理框名称");
        if(!String.IsNullOrEmpty(b.Alias)){
            var note=Art.Text("原名「"+b.Name+"」 · 当前使用自动显示名称",11.5,Art.Muted);
            note.Margin=new Thickness(45,4,0,0);body.Children.Add(note);
        }
        var label=Art.Text("分组图标",12,Art.Muted,true);
        label.Margin=new Thickness(0,16,0,7);body.Children.Add(label);
        var icons=new System.Windows.Controls.Primitives.UniformGrid{Columns=6,Rows=2};
        for(int i=0;i<Art.Symbols.Length;i++){
            int n=i;
            var choice=Art.Button("",()=>{glyph=n;Paint();});choice.Height=36;
            choice.BorderThickness=new Thickness(1);choice.Margin=new Thickness(2);choice.ToolTip=Art.Symbols[n];
            System.Windows.Automation.AutomationProperties.SetName(choice,Art.Symbols[n]);
            icons.Children.Add(choice);markers.Add(choice);
        }
        body.Children.Add(icons);
        var shades=new StackPanel{Orientation=Orientation.Horizontal};
        for(int i=0;i<Art.Colors.Length;i++){
            int n=i;var choice=Art.Button("",()=>{tint=n;Paint();});
            choice.Width=choice.Height=34;choice.Padding=new Thickness(1);choice.Margin=new Thickness(4,0,0,0);
            choice.ToolTip=Art.TintNames[n];choice.BorderThickness=new Thickness(1);
            System.Windows.Automation.AutomationProperties.SetName(choice,Art.TintNames[n]);
            swatches.Add(choice);shades.Children.Add(choice);
        }
        var tone=Dialogs.Row("标记颜色",shades);tone.Margin=new Thickness(0,14,0,8);body.Children.Add(tone);
        var extra=new StackPanel();
        if(creating){
            var options=Art.Button("",()=>{extra.Visibility=extra.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;});
            options.Background=Art.Solid(Art.Soft);options.Height=32;
            Action refresh=()=>{
                bool open=extra.Visibility==Visibility.Visible;
                var labelRow=new StackPanel{Orientation=Orientation.Horizontal};
                labelRow.Children.Add(Art.Text(open?"收起更多设置":"更多外观和排列设置",12.5,Art.Muted));
                var arrow=Art.Icon(open?13:12,Art.Muted,14);arrow.Margin=new Thickness(5,0,0,0);labelRow.Children.Add(arrow);options.Content=labelRow;
            };
            extra.Visibility=Visibility.Collapsed;refresh();
            options.Click+=delegate{
                refresh();
                if(extra.Visibility==Visibility.Visible)
                    scroll.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(()=>{if(window.IsVisible&&extra.IsVisible)scroll.ScrollToEnd();}));
                else scroll.ScrollToTop();
            };
            System.Windows.Automation.AutomationProperties.SetName(options,"更多外观和排列设置");
            body.Children.Add(options);
        }
        body.Children.Add(extra);
        var setting=Art.GridOf(-1,60);
        var slider=Art.Put(setting,new Slider{Minimum=5,Maximum=90,TickFrequency=1,IsSnapToTickEnabled=true,
            Value=Math.Round(alpha/2.55),Width=173,VerticalAlignment=VerticalAlignment.Center,IsMoveToPointEnabled=true},0);
        slider.SelectionStart=5;slider.IsSelectionRangeEnabled=true;
        amount=Art.Put(setting,Art.Text("",12,Art.Mint,true),1);amount.TextAlignment=TextAlignment.Right;
        slider.ValueChanged+=delegate{alpha=(int)Math.Round(2.55*slider.Value);if(slider.Value==28)alpha=72;slider.SelectionEnd=slider.Value;Paint();};
        slider.SelectionEnd=slider.Value;
        var effects=Art.GridOf(-1,-1,0);
        effects.Margin=new Thickness(0,5,0,7);
        var edgeSwitch=Art.Put(effects,new CheckBox{Content="无边框",VerticalAlignment=VerticalAlignment.Center},0);
        var clearSwitch=Art.Put(effects,new CheckBox{Content="全透明",VerticalAlignment=VerticalAlignment.Center},1);
        var accentSwitch=new CheckBox{VerticalAlignment=VerticalAlignment.Center};
        Action sync=null;
        var inherit=Art.Put(effects,Art.Button("跟随全局",()=>{borderless=clear=system=-1;sync();}),2);
        inherit.Height=28;inherit.FontSize=12;
        sync=()=>{
            edgeSwitch.IsChecked=borderless<0?Desk.Data.Borderless:borderless==1;
            clearSwitch.IsChecked=clear<0?Desk.Data.ClearPanel:clear==1;
            accentSwitch.IsChecked=system<0?Desk.Data.UseAccent:system==1;
            inherit.IsEnabled=borderless>=0||clear>=0||system>=0;
            setting.IsEnabled=clearSwitch.IsChecked!=true;
            setting.Opacity=setting.IsEnabled?1:.4;
            setting.ToolTip=setting.IsEnabled?null:"取消全透明后恢复原来的不透明度";
        };
        edgeSwitch.Click+=delegate{borderless=edgeSwitch.IsChecked==true?1:0;sync();};
        clearSwitch.Click+=delegate{clear=clearSwitch.IsChecked==true?1:0;sync();};
        accentSwitch.Click+=delegate{system=accentSwitch.IsChecked==true?1:0;sync();};
        extra.Children.Add(effects);extra.Children.Add(Dialogs.AccentChoice(accentSwitch));sync();
        extra.Children.Add(Dialogs.Row("背景不透明度",setting));
        var sizes=Dialogs.Segment(new[]{"小","中","大"},size,v=>size=v);
        extra.Children.Add(Dialogs.Row("排列方式",Dialogs.Segment(new[]{"图标","列表"},list?1:0,v=>{list=v==1;sizes.IsEnabled=!list;})));
        sizes.IsEnabled=!list;extra.Children.Add(Dialogs.Row("图标大小",sizes));
        var check=new CheckBox{IsChecked=Desk.Data.Locked||locked,IsEnabled=!Desk.Data.Locked,VerticalAlignment=VerticalAlignment.Center};
        check.Click+=delegate{if(!Desk.Data.Locked)locked=check.IsChecked==true;};
        extra.Children.Add(Dialogs.Row(Desk.Data.Locked?"已全局锁定":"锁定这个框的位置和大小",check));
        submit=Art.Button(creating?"创建":"保存",Save,true);submit.MinWidth=88;submit.IsDefault=true;
        Action validate=()=>{
            bool ok=TitleAllowed();
            submit.IsEnabled=ok;
            field.ToolTip=ok?"整理框名称":"请输入 1 到 64 个字符";
            if(ok)field.ClearValue(TextBox.BorderBrushProperty);else field.BorderBrush=Art.Solid(Art.Warning);
        };
        field.TextChanged+=delegate{validate();};validate();
        outer.Children.Add(Dialogs.Footer(window,submit));window.Content=Art.Chrome(outer);
        Paint();window.Loaded+=delegate{if(!testing){field.Focus();field.SelectAll();}};
    }
    void Paint(){
        var col=Art.Colors[tint];
        emblem.Background=Art.Tint(col,39);emblem.Child=Art.Icon(glyph,col,21);
        for(int i=0;i<markers.Count;i++){
            var b=markers[i];b.Background=glyph==i?Art.Tint(col,32):Art.Solid(Art.Surface);
            b.BorderBrush=glyph==i?Art.Tint(col,190):Brushes.Transparent;
            b.Content=Art.Icon(i,glyph==i?col:Art.Muted,19);
        }
        for(int i=0;i<swatches.Count;i++){
            var b=swatches[i];b.Background=tint==i?Art.Tint(col,35):Brushes.Transparent;
            b.BorderBrush=tint==i?Art.Tint(col,135):Brushes.Transparent;
            var g=new Grid();b.Content=g;
            g.Children.Add(new Ellipse{Width=19,Height=19,Fill=Art.Solid(Art.Colors[i])});
            if(tint==i)g.Children.Add(Art.Icon(18,Art.Bg,14));
        }
        amount.Foreground=Art.Solid(col);amount.Text=Math.Round(alpha/2.55)+" %";
    }
    bool TitleAllowed(){return (!creating&&field.Text==initialName)||Box.ValidTitle(field.Text);}
    void Save(){
        if(!TitleAllowed())return;
        if(!creating&&!preview&&!Desk.Data.Boxes.Contains(box)){window.Close();return;}
        bool rename=field.Text!=initialName&&field.Text.Trim()!=initialName;
        if(!creating)Desk.Snapshot();
        if(creating||rename)box.SetTitle(field.Text);
        box.Glyph=glyph;box.Tint=tint;box.List=list;box.Size=size;
        box.Locked=locked;box.Alpha=alpha;box.Borderless=borderless;box.ClearPanel=clear;box.UseAccent=system;
        if(!creating){Desk.Redraw(box);Desk.Changed();Hub.GroupsChanged();}
        if(preview)window.Close();else window.DialogResult=true;
    }
}
