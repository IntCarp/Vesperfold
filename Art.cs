using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Collections.Generic;

internal static class Art {
    public static bool Day {get;private set;}
    static readonly string[] darkColors={"#A5DFB6","#CBB8FA","#FFB4C7","#F7C392","#A2D7ED","#E7EFDD"};
    static readonly string[] lightColors={"#227A57","#7352AE","#B93E6A","#9B5618","#146C8B","#506A65"};
    public static string[] Colors {get{return Day?lightColors:darkColors;}}
    public static string[] BrightColors {get{return darkColors;}}
    public static void SetDay(bool value){
        if(value==Day)return;
        Day=value;styles=null;
    }
    public static readonly string[] TintNames={"松绿","紫藤","玫瑰","琥珀","晴空","月石"};
    public static readonly string[] Symbols={"办公","游戏","影音","文件夹","云盘","创作","工具","常用","最近","文档","图片","收藏"};
    public static string Ink {get{return Day?"#1B302F":"#F0F6F4";}}
    public static string Muted {get{return Day?"#526A69":"#A2B7B6";}}
    public static string Mint {get{return Day?"#13745B":"#9CDEC3";}}
    public static string Bg {get{return Day?"#F2F6F5":"#151C20";}}
    public static string Surface {get{return Day?"#FFFFFF":"#1D272C";}}
    public static string Soft {get{return Day?"#E8EFED":"#29363B";}}
    public static string Selected {get{return Day?"#D9EFE5":"#29483F";}}
    public static string Line {get{return Day?"#DCE5E3":"#334148";}}
    public static string Outline {get{return Day?"#C4D4D0":"#46585B";}}
    public static string OnMint {get{return Day?"#FFFFFF":"#132F28";}}
    public static string Side {get{return Day?"#FCFDFC":"#192226";}}
    public static string Warning {get{return Day?"#AB4850":"#F5ADB0";}}
    public static string Field {get{return Day?"#F9FBFB":"#152024";}}
    public static FontFamily Face=new FontFamily("Microsoft YaHei UI");
    public static SolidColorBrush Solid(string value){
        SolidColorBrush b;
        if(paints.TryGetValue(value,out b))return b;
        b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));b.Freeze();paints[value]=b;return b;
    }
    static Dictionary<string,SolidColorBrush> paints=new Dictionary<string,SolidColorBrush>();
    public static Color ColorAt(string s,int alpha){var c=Solid(s).Color;c.A=(byte)Math.Max(0,Math.Min(255,alpha));return c;}
    public static Brush Tint(string s,int alpha){var b=new SolidColorBrush(ColorAt(s,alpha));b.Freeze();return b;}
    public static string ColorOf(Box b){return b==null||b.Tint<0||b.Tint>=Colors.Length?Mint:Colors[b.Tint];}
    // All icons use the same 24-unit coordinate grid. No external font or asset is required.
    static readonly string[] shapes={
        "M3,8 Q3,6 5,6 H19 Q21,6 21,8 V18 Q21,20 19,20 H5 Q3,20 3,18 Z M8,6 V4 Q8,3 9,3 H15 Q16,3 16,4 V6 M3,11 L10,13 H14 L21,11 M12,12 V15",
        "M8,5 H16 C20,5 21,10 22,16 C22.6,20 19.4,21 17,18 L15,16 H9 L7,18 C4.6,21 1.4,20 2,16 C3,10 4,5 8,5 Z M6,11 H10 M8,9 V13 M15,12 L15.1,12 M18,10 L18.1,10",
        "M3,10 V14 M7.5,5 V19 M12,2 V22 M16.5,7 V17 M21,10 V14",
        "M3,6 Q3,4 5,4 H9 L12,7 H19 Q21,7 21,9 V18 Q21,20 19,20 H5 Q3,20 3,18 Z M3,10 H21",
        "M6,18 C.5,18 1,10 6,10 C7,3 17,3 18,10 C23.5,10 23.5,18 18,18 H6 Z",
        "M4,20 L6,12 L15,3 Q16,2 17,3 L21,7 Q22,8 21,9 L12,18 Z M6,12 L12,18 M13,5 L19,11 M4,20 L9,15",
        "M4,3 H8 Q10,3 10,5 V8 Q10,10 8,10 H5 Q3,10 3,8 V5 Q3,3 4,3 Z M16,3 H19 Q21,3 21,5 V8 Q21,10 19,10 H16 Q14,10 14,8 V5 Q14,3 16,3 Z M5,14 H8 Q10,14 10,16 V19 Q10,21 8,21 H5 Q3,21 3,19 V16 Q3,14 5,14 Z M14,17.5 H21 M17.5,14 V21",
        "M12,2.5 L15,9 L22,10 L17,15 L18,22 L12,18.5 L6,22 L7,15 L2,10 L9,9 Z",
        "M3,12 A9,9 0 1 0 12,3 Q6,3 3,8 M3,3 V8 H8 M12,7 V12 L15.5,14.5",
        "M5,5 Q5,3 7,3 H14 L20,9 V19 Q20,21 18,21 H7 Q5,21 5,19 Z M14,3 V9 H20 M9,13 H16 M9,17 H14",
        "M3,6 Q3,4 5,4 H19 Q21,4 21,6 V18 Q21,20 19,20 H5 Q3,20 3,18 Z M3,16 L8,11 L13,16 L17,12 L21,16 M15,8 A1.2,1.2 0 1 1 14.99,8",
        "M5,5 Q5,3 7,3 H17 Q19,3 19,5 V21 L12,16 L5,21 Z",
        "M6,9 L12,15 L18,9", "M6,15 L12,9 L18,15",
        "M5,12 L5.2,12 M12,12 L12.2,12 M19,12 L19.2,12",
        "M16,16 L21,21 M18,10.5 A7.5,7.5 0 1 1 3,10.5 A7.5,7.5 0 1 1 18,10.5",
        "M5,5 L19,19 M5,19 L19,5", "M4,12 H20 M12,4 V20",
        "M5,12 L10,17 L20,7", "M5,11 Q5,9 7,9 H17 Q19,9 19,11 V19 Q19,21 17,21 H7 Q5,21 5,19 Z M8,9 V6 A4,4 0 0 1 16,6 V9 M12,14 V16",
        "M4,5 H20 M7,11 H17 M10,17 H14", "M9,5 L16,12 L9,19",
        "M4,8 L12,3 L20,8 L12,13 Z M4,12 L12,17 L20,12 M4,16 L12,21 L20,16",
        "M3,7 H8 M12,7 H21 M3,17 H13 M17,17 H21 M12,7 A2,2 0 1 1 8,7 A2,2 0 1 1 12,7 M17,17 A2,2 0 1 1 13,17 A2,2 0 1 1 17,17",
        "M4,4 H20 V20 H4 Z M4,10 H20 M10,10 V20",
        "M4,7 H20 M4,12 H20 M4,17 H16", "M4,8 H11 V3 M11,8 L4,1 M20,16 H13 V21 M13,16 L20,23",
        "M2,12 Q12,-1 22,12 Q12,25 2,12 Z M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12",
        "M12,3 V15 M7,10 L12,15 L17,10 M4,16 V20 H20 V16",
        "M3,10 A9,9 0 1 1 4,17 M3,4 V10 H9",
        "M6,18 L18,6 M7,6 H18 V17","M6,13 V18 H11 M13,6 H18 V11 M6,18 L18,6",
        "M3,5 H21 V18 H3 Z M6,12 H9 L11,8 L14,15 L16,11 H18 M9,21 H15",
        "M3,12 H7 L10,5 L14,19 L17,12 H21",
        "M12,1 V3 M12,21 V23 M1,12 H3 M21,12 H23 M4.2,4.2 L5.6,5.6 M18.4,18.4 L19.8,19.8 M4.2,19.8 L5.6,18.4 M18.4,5.6 L19.8,4.2 M17.45,12 A5.45,5.45 0 1 1 6.55,12 A5.45,5.45 0 1 1 17.45,12 Z",
        "M20.8,14.3 A9.1,9.1 0 1 1 9.7,3.2 A7.4,7.4 0 0 0 20.8,14.3 Z M17,3 V9 M14,6 H20",
        "M12,3 C6,3 2,7 2,12 C2,17 6,21 11,21 C15,21 12,18 14,16 C16,14 22,17 22,11 C22,6 17,3 12,3 Z M6,13 h.4 M8,8 h.4 M13,7 h.4 M17,10 h.4",
        "M4,16 L4,20 L8,20 L20,8 Q21,7 20,6 L18,4 Q17,3 16,4 Z M13.8,6.2 L17.8,10.2 M13,20 H21",
        "M3,6 Q3,4 5,4 H19 Q21,4 21,6 V18 Q21,20 19,20 H5 Q3,20 3,18 Z M3,9 H21 M9,9 V20",
        "M2,7 Q2,5 4,5 H20 Q22,5 22,7 V17 Q22,19 20,19 H4 Q2,19 2,17 Z M6,9 h.1 M10,9 h.1 M14,9 h.1 M18,9 h.1 M6,12 h.1 M10,12 h.1 M14,12 h.1 M18,12 h.1 M8,15 H16",
        "M12,20 H5 Q3,20 3,18 V6 Q3,4 5,4 H19 Q21,4 21,6 V12 M3,9 H21 M14,18 H22 M18,14 V22",
        "M4,5 H10 M4,12 H14 M4,19 H20 M16,5 H20 M18,3 V7",
        "M6,8 V6 C6,3 9,2 12,2 C15,2 18,4 18,7 V10 M4,10 H20 V21 H4 Z M12,14 V17",
        "M8,10 V7 A5,5 0 0 1 18,7 M5,10 H19 Q21,10 21,12 V19 Q21,21 19,21 H5 Q3,21 3,19 V12 Q3,10 5,10 Z M12,14 V17",
        "M4,8 H20 M9,8 V5 Q9,4 10,4 H14 Q15,4 15,5 V8 M6,8 L7,20 H17 L18,8 M10.5,11.5 V16.5 M13.5,11.5 V16.5",
        "M5,5 H19 Q21,5 21,7 V17 Q21,19 19,19 H5 Q3,19 3,17 V7 Q3,5 5,5 Z M7,14 L10,11 L13,14 L16,11 L19,14 M8,9 L8.2,9",
        "M10.2,4 Q12,1 13.8,4 L21.6,18 Q23,21 20,21 H4 Q1,21 2.4,18 Z M12,9 V13 M12,17 h.2",
        "M21,12 A9,9 0 1 1 3,12 A9,9 0 1 1 21,12 Z M12,11 V16 M12,7.6 h.2"
    };
    public static FrameworkElement Icon(int i,string color,double side){
        var c=new Canvas{Width=24,Height=24,IsHitTestVisible=false};
        var path=new System.Windows.Shapes.Path{
            Data=Geometry.Parse(shapes[Math.Min(shapes.Length-1,Math.Max(0,i))]),
            Stroke=Solid(color),StrokeThickness=i==14?3.1:1.85,StrokeStartLineCap=PenLineCap.Round,
            StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round
        };
        c.Children.Add(path);
        return new Viewbox{Child=c,Width=side,Height=side,VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
    }
    public static TextBlock Text(string label,double size=13,string color=null,bool strong=false){
        return new TextBlock{Text=label,VerticalAlignment=VerticalAlignment.Center,FontFamily=Face,
            TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,
            Foreground=Solid(color??Ink),FontSize=size};
    }
    public static Border Card(UIElement item,int space=12){
        return new Border{CornerRadius=new CornerRadius(14),BorderThickness=new Thickness(.75),BorderBrush=Solid(Line),Background=Solid(Surface),Padding=new Thickness(space),Child=item};
    }
    public static Grid GridOf(params double[] parts){
        var g=new Grid();
        foreach(double n in parts)g.ColumnDefinitions.Add(new ColumnDefinition{Width=n==0?GridLength.Auto:n<0?new GridLength(-n,GridUnitType.Star):new GridLength(n)});
        return g;
    }
    public static T Put<T>(Grid host,T item,int col) where T:FrameworkElement{
        Grid.SetColumn(item,col);host.Children.Add(item);return item;
    }
    public static Button Button(string name,Action run,bool accent=false,int glyph=-1){
        var b=new Button{Content=name,Style=(Style)Theme[typeof(Button)],Cursor=Cursors.Hand};
        if(glyph>=0){
            var row=new StackPanel{Orientation=Orientation.Horizontal};
            row.Children.Add(Icon(glyph,accent?OnMint:Mint,16));
            if(!String.IsNullOrEmpty(name)){
                var label=Text(name,13,accent?OnMint:Ink);label.Margin=new Thickness(7,0,0,0);row.Children.Add(label);
            }
            b.Content=row;
        }
        if(accent){b.Background=Solid(Mint);b.Foreground=Solid(OnMint);b.FontWeight=FontWeights.SemiBold;}
        b.Click+=delegate{run();};return b;
    }
    public static Button Flat(int symbol,string hint,Action run,string color=null,int size=28){
        var b=Button("",run);b.Content=Icon(symbol,color??Ink,16);b.Padding=new Thickness(0);
        b.MinWidth=0;b.Width=b.Height=size;b.ToolTip=hint;b.Background=Brushes.Transparent;
        System.Windows.Automation.AutomationProperties.SetName(b,hint);
        ToolTipService.SetInitialShowDelay(b,550);
        return b;
    }
    static ResourceDictionary styles;
    public static ResourceDictionary Theme{
        get{
            if(styles==null){
                styles=(ResourceDictionary)XamlReader.Parse(Palette());
                MenuDesign.Install(styles);
            }
            return styles;
        }
    }
    public static Window Dialog(string title,int width,bool test=false){
        var w=new Window{Title=title,Background=Brushes.Transparent,AllowsTransparency=true,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            ShowInTaskbar=false,WindowStartupLocation=test?WindowStartupLocation.Manual:WindowStartupLocation.CenterScreen,
            Width=Math.Min(SystemParameters.WorkArea.Width,width),MaxHeight=SystemParameters.WorkArea.Height,SizeToContent=SizeToContent.Height,
            FontFamily=Face,Foreground=Solid(Ink),FontSize=13,ShowActivated=!test,UseLayoutRounding=true};
        if(test){w.Left=-16000;w.Top=-16000;}
        w.Resources.MergedDictionaries.Add(Theme);
        w.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape&&!e.Handled){e.Handled=true;w.Close();}};
        TextOptions.SetTextFormattingMode(w,TextFormattingMode.Display);
        return w;
    }
    public static Border Chrome(UIElement content,int padding=20){
        return new Border{CornerRadius=new CornerRadius(15),BorderThickness=new Thickness(1),BorderBrush=Solid(Outline),Background=Solid(Bg),
            Child=content,Padding=new Thickness(padding),Margin=new Thickness(14),Effect=new DropShadowEffect{BlurRadius=15,Opacity=Day?.14:.28,ShadowDepth=3,Direction=270}};
    }
    public static Grid TitleBar(Window w,string title,int glyph){
        var h=GridOf(28,-1,30);h.Margin=new Thickness(0,0,0,15);h.Background=Brushes.Transparent;
        Put(h,Icon(glyph,Mint,20),0);Put(h,Text(title,17,Ink,true),1);
        Put(h,Flat(16,"关闭",w.Close,Muted),2);
        h.MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed)w.DragMove();};return h;
    }
    public static void AddMenuStyles(ContextMenu m){
        m.Resources.MergedDictionaries.Add(Theme);m.Style=(Style)Theme[typeof(ContextMenu)];
    }
    public static MenuItem Command(ItemsControl parent,string name,Action run,int glyph=-1,bool check=false){
        var mi=new MenuItem{Header=name,IsChecked=check};
        if(glyph>=0)mi.Icon=Icon(glyph,Muted,16);
        if(run!=null)mi.Click+=delegate{run();};
        parent.Items.Add(mi);return mi;
    }
    public static void Rule(ItemsControl parent){parent.Items.Add(new Separator{Style=(Style)Theme[typeof(Separator)]});}
    static string Palette(){
        return Resources.Replace("{INK}",Ink).Replace("{MINT}",Mint).Replace("{ONMINT}",OnMint)
            .Replace("{CONTROL}",Soft).Replace("{OUTLINE}",Outline).Replace("{FIELD}",Field)
            .Replace("{HOVER}",Day?"#140D594A":"#18FFFFFF")
            .Replace("{SELECT}",Day?"#69C5AA":"#49876E").Replace("{TRACK}",Day?"#718D87":"#70888B")
            .Replace("{DOT}",Day?"#FFFFFF":"#EFF7F4").Replace("{THUMB}",Day?"#718D87":"#72898B")
            .Replace("{SCROLL}",Day?"#50786F":"#A3BFB9").Replace("{SLIDER}",Day?"#D4E4DE":"#495F62")
            .Replace("{SURFACE}",Surface).Replace("{LINE}",Line);
    }
    const string Resources=@"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
 <Style TargetType='Button'>
   <Setter Property='Foreground' Value='{INK}'/><Setter Property='Background' Value='{CONTROL}'/>
   <Setter Property='Padding' Value='13,6'/><Setter Property='Height' Value='33'/>
   <Setter Property='BorderThickness' Value='0'/><Setter Property='FontSize' Value='13'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
     <Border CornerRadius='8' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}'>
       <Grid><Border Name='Hover' CornerRadius='8'/><ContentPresenter Margin='{TemplateBinding Padding}' VerticalAlignment='Center' HorizontalAlignment='Center'/></Grid>
     </Border>
     <ControlTemplate.Triggers>
       <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Hover' Property='Background' Value='{HOVER}'/></Trigger>
       <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Hover' Property='BorderThickness' Value='1'/><Setter TargetName='Hover' Property='BorderBrush' Value='{MINT}'/></Trigger>
       <Trigger Property='IsPressed' Value='True'><Setter TargetName='Hover' Property='Background' Value='#35000000'/></Trigger>
       <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='.42'/></Trigger>
     </ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='TextBox'>
   <Setter Property='Foreground' Value='{INK}'/><Setter Property='Background' Value='{FIELD}'/><Setter Property='FontSize' Value='14'/>
   <Setter Property='CaretBrush' Value='{MINT}'/><Setter Property='SelectionBrush' Value='{SELECT}'/>
   <Setter Property='Height' Value='37'/><Setter Property='BorderBrush' Value='{OUTLINE}'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>
    <Border Name='Body' CornerRadius='8' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' Background='{TemplateBinding Background}' Padding='11,0'>
      <ScrollViewer Name='PART_ContentHost' VerticalAlignment='Center' HorizontalScrollBarVisibility='Hidden'/>
    </Border>
    <ControlTemplate.Triggers><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Body' Property='BorderBrush' Value='{MINT}'/></Trigger></ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='CheckBox'>
   <Setter Property='Foreground' Value='{INK}'/><Setter Property='Cursor' Value='Hand'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
    <StackPanel Orientation='Horizontal' Background='Transparent'>
     <Border Name='Track' Width='34' Height='19' Background='{TRACK}' CornerRadius='10'>
       <Ellipse Name='Dot' Width='13' Height='13' Margin='3,0' HorizontalAlignment='Left' Fill='{DOT}'/>
     </Border>
     <ContentPresenter VerticalAlignment='Center' Margin='8,0,0,0'/>
    </StackPanel>
    <ControlTemplate.Triggers>
     <Trigger Property='IsChecked' Value='True'><Setter TargetName='Dot' Property='HorizontalAlignment' Value='Right'/><Setter TargetName='Dot' Property='Fill' Value='{ONMINT}'/><Setter TargetName='Track' Property='Background' Value='{MINT}'/></Trigger>
     <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='.4'/></Trigger>
    </ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='ScrollBar'>
   <Setter Property='Width' Value='8'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
    <Track Name='PART_Track' IsDirectionReversed='True' Width='8'>
     <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>
       <Border Name='Knob' CornerRadius='8' Margin='1' Background='{THUMB}'/>
       <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Knob' Property='Background' Value='{SCROLL}'/></Trigger></ControlTemplate.Triggers>
     </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
     <Track.DecreaseRepeatButton><RepeatButton Opacity='0' Command='ScrollBar.PageUpCommand'/></Track.DecreaseRepeatButton>
     <Track.IncreaseRepeatButton><RepeatButton Opacity='0' Command='ScrollBar.PageDownCommand'/></Track.IncreaseRepeatButton>
    </Track>
   </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='Slider'>
  <Setter Property='Height' Value='27'/><Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Slider'>
   <Grid Background='Transparent'>
     <Border Background='{SLIDER}' Height='4' CornerRadius='2' Margin='5,0'/>
     <Track Name='PART_Track'>
      <Track.DecreaseRepeatButton>
       <RepeatButton Command='Slider.DecreaseLarge'><RepeatButton.Template><ControlTemplate TargetType='RepeatButton'>
        <Border Height='4' Margin='0,0,-7,0' Background='{MINT}' CornerRadius='2'/>
       </ControlTemplate></RepeatButton.Template></RepeatButton>
      </Track.DecreaseRepeatButton>
      <Track.Thumb><Thumb Width='15'><Thumb.Template><ControlTemplate TargetType='Thumb'>
       <Ellipse Fill='{DOT}' Width='14' Height='14' Stroke='{MINT}' StrokeThickness='2'/>
      </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
      <Track.IncreaseRepeatButton><RepeatButton Opacity='0' Command='Slider.IncreaseLarge'/></Track.IncreaseRepeatButton>
     </Track>
   </Grid>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='ToolTip'>
  <Setter Property='Background' Value='{SURFACE}'/><Setter Property='Foreground' Value='{INK}'/>
  <Setter Property='FontFamily' Value='Microsoft YaHei UI'/><Setter Property='FontSize' Value='12'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToolTip'>
   <Border Background='{TemplateBinding Background}' CornerRadius='8' BorderThickness='1' BorderBrush='{OUTLINE}' Padding='10,6' MaxWidth='450'>
    <ContentPresenter/>
   </Border>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
</ResourceDictionary>";
}
