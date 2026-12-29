using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

// A ContextMenu owns a separate visual tree. Install the same templates in
// each palette so popups, flyouts and compact choice lists agree.
internal static class MenuDesign {
    public static void Install(ResourceDictionary styles){
        double available=SystemParameters.WorkArea.Height;
        int height=(int)Math.Min(654,available>0?Math.Max(112,available-38):542);
        var xaml=Templates.Replace("@INK",Art.Ink).Replace("@MUTED",Art.Muted)
            .Replace("@MINT",Art.Mint).Replace("@SURFACE",Art.Surface)
            .Replace("@LINE",Art.Line).Replace("@HOVER",Art.Day?"#E5F4EE":"#30433F")
            .Replace("@CHECK",Art.Day?"#CFECE1":"#39584F")
            .Replace("@HEIGHT",height.ToString(CultureInfo.InvariantCulture));
        var palette=(ResourceDictionary)XamlReader.Parse(xaml);
        foreach(var type in new[]{typeof(ContextMenu),typeof(MenuItem),typeof(Separator)})
            styles[type]=palette[type];
    }

    // The caption stays outside the item list so it never takes keyboard
    // focus, doesn't scroll away, and isn't treated as a disabled command.
    public static void Caption(ContextMenu menu,string text,int glyph,int count=-1){
        var row=Art.GridOf(27,-1,0);
        var symbol=Art.Icon(glyph,Art.Mint,17);
        Art.Put(row,new Border{Background=Art.Tint(Art.Mint,Art.Day?23:31),
            CornerRadius=new CornerRadius(8),Width=27,Height=27,Child=symbol},0);
        var title=Art.Put(row,Art.Text(text,13.5,Art.Ink,true),1);
        title.Margin=new Thickness(9,0,6,0);
        title.ToolTip=text;
        if(count>=0){
            var number=Art.Text(count+" 项",11.5,Art.Muted);
            Art.Put(row,new Border{Child=number,VerticalAlignment=VerticalAlignment.Center,
                Background=Art.Solid(Art.Bg),CornerRadius=new CornerRadius(10),Padding=new Thickness(8,2,8,2)},2);
        }
        menu.Tag=new Border{Child=row,Padding=new Thickness(6,4,6,9),Margin=new Thickness(2,0,2,4),
            BorderBrush=Art.Solid(Art.Line),BorderThickness=new Thickness(0,0,0,1)};
    }

    const string Templates=@"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
 <Style TargetType='Separator'>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Separator'>
   <Border Height='1' Margin='9,4' Background='@LINE'/>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='ContextMenu'>
  <Setter Property='HasDropShadow' Value='False'/>
  <Setter Property='Foreground' Value='@INK'/>
  <Setter Property='FontFamily' Value='Microsoft YaHei UI'/>
  <Setter Property='FontSize' Value='13'/>
  <Setter Property='UseLayoutRounding' Value='True'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ContextMenu'>
   <Border Background='@SURFACE' BorderBrush='@LINE' BorderThickness='1' CornerRadius='14'
           MinWidth='215' MaxWidth='276' MaxHeight='@HEIGHT' Padding='6' Grid.IsSharedSizeScope='True'>
    <DockPanel>
     <ContentPresenter DockPanel.Dock='Top' Content='{TemplateBinding Tag}'/>
     <ScrollViewer VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled' Focusable='False'>
      <ItemsPresenter/>
     </ScrollViewer>
    </DockPanel>
   </Border>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='MenuItem'>
  <Setter Property='Foreground' Value='@INK'/>
  <Setter Property='FontFamily' Value='Microsoft YaHei UI'/>
  <Setter Property='FontSize' Value='13'/>
  <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='MenuItem'>
   <Grid Background='Transparent'>
    <Border Name='Row' CornerRadius='8' Background='Transparent' Padding='11,0,9,0' MinHeight='30'>
     <Grid>
      <Grid.ColumnDefinitions>
       <ColumnDefinition Width='Auto' SharedSizeGroup='MenuIcon'/>
       <ColumnDefinition Width='*'/>
       <ColumnDefinition Width='Auto' MinWidth='19'/>
      </Grid.ColumnDefinitions>
      <ContentPresenter Name='Symbol' ContentSource='Icon' VerticalAlignment='Center' Margin='0,0,10,0'/>
      <TextBlock Grid.Column='1' Text='{TemplateBinding Header}' VerticalAlignment='Center' Margin='0,4,8,4' TextTrimming='CharacterEllipsis'/>
      <TextBlock Name='Shortcut' Grid.Column='2' Text='{TemplateBinding InputGestureText}'
                 FontFamily='Segoe UI' FontSize='11.5' Foreground='@MUTED'
                 VerticalAlignment='Center' HorizontalAlignment='Right'/>
      <Path Name='Arrow' Grid.Column='2' Data='M1,1 L5,5 L1,9' Stroke='@MUTED' StrokeThickness='1.4'
            StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round'
            Visibility='Collapsed' VerticalAlignment='Center' HorizontalAlignment='Center'/>
      <Border Grid.Column='2' Name='Mark' Visibility='Collapsed' Background='@CHECK' CornerRadius='9' Width='18' Height='18'>
       <Path Data='M1,5 L4,8 L10,2' Stroke='@MINT' StrokeThickness='1.7' StrokeStartLineCap='Round'
             StrokeEndLineCap='Round' StrokeLineJoin='Round' HorizontalAlignment='Center' VerticalAlignment='Center'/>
      </Border>
     </Grid>
    </Border>
    <Popup Name='PART_Popup' Placement='Right' PlacementTarget='{Binding RelativeSource={RelativeSource TemplatedParent}}'
           HorizontalOffset='0' VerticalOffset='-7' AllowsTransparency='True' Focusable='False'
           IsOpen='{Binding IsSubmenuOpen,RelativeSource={RelativeSource TemplatedParent}}'>
     <Border Background='@SURFACE' BorderBrush='@LINE' BorderThickness='1' CornerRadius='13' Padding='6'
             MinWidth='162' MaxWidth='294' MaxHeight='@HEIGHT' Grid.IsSharedSizeScope='True' UseLayoutRounding='True'>
      <ScrollViewer VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled' Focusable='False'>
       <ItemsPresenter/>
      </ScrollViewer>
     </Border>
    </Popup>
   </Grid>
   <ControlTemplate.Triggers>
    <Trigger Property='Icon' Value='{x:Null}'><Setter TargetName='Symbol' Property='Visibility' Value='Collapsed'/></Trigger>
    <Trigger Property='HasItems' Value='True'>
     <Setter TargetName='Arrow' Property='Visibility' Value='Visible'/>
     <Setter TargetName='Shortcut' Property='Visibility' Value='Collapsed'/>
    </Trigger>
    <Trigger Property='IsChecked' Value='True'>
     <Setter TargetName='Shortcut' Property='Visibility' Value='Collapsed'/>
     <Setter TargetName='Mark' Property='Visibility' Value='Visible'/>
     <Setter Property='Foreground' Value='@MINT'/>
    </Trigger>
    <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='Row' Property='Background' Value='@HOVER'/></Trigger>
    <Trigger Property='IsSubmenuOpen' Value='True'><Setter TargetName='Row' Property='Background' Value='@HOVER'/></Trigger>
    <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='.48'/></Trigger>
   </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
</ResourceDictionary>";
}
