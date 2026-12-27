using System;
using System.IO;
using System.Xml;
using System.Text;
using System.Linq;
using System.ComponentModel;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

internal static class Finder
{
    public static string Search(IEnumerable<string> paths)
    {
        return new Session(paths).Show();
    }

    public static Window PreviewWindow(IEnumerable<string> paths){return new Session(paths).TestWindow();}
    const int MaxResults = 5000;
    const FileAttributes Skipped = FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Device;
    static readonly string[] Categories = { "全部", "文件夹", "应用", "文档", "图片", "影音", "压缩包", "其他" };
    static readonly string[] Sorts = { "名称", "大小", "修改时间", "类型" };
    static readonly StringComparer Same = StringComparer.OrdinalIgnoreCase;
    static bool Is(string list, string ext)
    {
        return ext.Length > 1 && list.Contains(" " + ext.Substring(1) + " ");
    }
    static int Category(bool dir, string ext)
    {
        if (dir) return 1;
        if (Is(" exe lnk url appref-ms bat cmd msi com ", ext)) return 2;
        if (Is(" pdf doc docx ppt pptx xls xlsx odt ods odp txt log rtf md csv wps epub et dps ", ext)) return 3;
        if (Is(" jpg jpeg png webp tiff tif heic gif bmp ico psd svg avif ", ext)) return 4;
        if (Is(" mp3 m4a flac wav ogg wma aac ape mp4 m4v mkv mov webm wmv avi flv mpg mpeg ", ext)) return 5;
        if (Is(" zip 7z rar tgz tar gz bz2 xz cab iso ", ext)) return 6;
        return 7;
    }
    static string Size(long bytes)
    {
        if (bytes < 0) return "";
        string[] units = { "B", "KB", "MB", "GB", "TB", "PB" };
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return value.ToString(unit == 0 ? "0" : "0.#") + " " + units[unit];
    }
    // Never ask Explorer for the attributes of a remote or redirected path.
    static bool SafePath(string p)
    {
        if (!Desk.Local(p) || p.IndexOf(':', 2) >= 0) return false;
        try
        {
            string full = Path.GetFullPath(p);
            var type = new DriveInfo(Path.GetPathRoot(full)).DriveType;
            if (type != DriveType.Fixed && type != DriveType.Removable && type != DriveType.Ram) return false;
            string current = Path.GetPathRoot(full);
            foreach (string part in full.Substring(current.Length).Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, part);
                if ((File.GetAttributes(current) & Skipped) != 0) return false;
            }
            return true;
        }
        catch (Exception) { return false; }
    }

    // Revalidate when copying. A result can disappear or become a link after the scan.
    static bool Copyable(string file)
    {
        if (String.IsNullOrEmpty(file) || Desk.Special(file) || file.Length <= 3 || !SafePath(file)) return false;
        return Same.Equals(file, Path.GetFullPath(file)) && (File.Exists(file) || Directory.Exists(file));
    }
    static DataObject FilePayload(string file)
    {
        var data = new DataObject();
        data.SetData(DataFormats.FileDrop, new[] { file });
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes((int)DragDropEffects.Copy)));
        return data;
    }

    sealed class Row : INotifyPropertyChanged
    {
        public readonly string File, Ext;
        public readonly int Kind;
        public readonly long Bytes;
        public readonly DateTime Date;
        public string Name { get; private set; }
        public string Folder { get; private set; }
        public string Length { get { return Size(Bytes); } }
        public ImageSource Icon { get; private set; }
        public bool Requested;
        public event PropertyChangedEventHandler PropertyChanged;
        public void SetIcon(ImageSource icon)
        {
            Icon = icon;
            var changed = PropertyChanged;
            if (changed != null) changed(this, new PropertyChangedEventArgs("Icon"));
        }
        public Row(string p, FileSystemInfo f)
        {
            File = p;
            Name = Desk.Label(p);
            if (String.IsNullOrEmpty(Name)) Name = p;
            Folder = f == null ? "Windows 桌面" : Path.GetDirectoryName(p);
            Ext = f is FileInfo ? f.Extension.ToLowerInvariant() : "";
            Kind = f == null ? 7 : Category(f is DirectoryInfo, Ext);
            Bytes = f is FileInfo ? ((FileInfo)f).Length : -1;
            Date = f == null ? DateTime.MinValue : f.LastWriteTime;
        }
    }

    static bool Matches(string name, string[] words)
    {
        return words.All(word => name.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0);
    }
    static string[] Terms(string text)
    {
        return text.Trim().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
    }

    // A cancellable breadth-first search. The worker owns its queue and sends only snapshots.
    sealed class Scan
    {
        public volatile bool Cancelled;
        public int Examined, Skips, Found;
        public bool Truncated;
        public string Error;
        readonly Stopwatch watch = Stopwatch.StartNew();
        List<Row> batch = new List<Row>();
        public Action<List<Row>, bool> Report;
        void Publish(bool done)
        {
            var chunk = batch;
            batch = new List<Row>();
            watch.Restart();
            if (!Cancelled) Report(chunk, done);
        }
        public void Run(string folder, string[] words, string[] desktop)
        {
            try
            {
                if (desktop != null)
                {
                    foreach (var p in desktop)
                    {
                        if (Cancelled) return;
                        try
                        {
                            if (Desk.Special(p)) batch.Add(new Row(p, null));
                            else if (SafePath(p))
                            {
                                FileSystemInfo f = Directory.Exists(p) ? (FileSystemInfo)new DirectoryInfo(p) : new FileInfo(p);
                                batch.Add(new Row(p, f));
                            }
                            else Skips++;
                        }
                        catch (Exception) { Skips++; }
                    }
                    return;
                }
                var pending = new Queue<DirectoryInfo>();
                if (folder == null)
                {
                    foreach (DriveInfo d in DriveInfo.GetDrives())
                        if (d.DriveType == DriveType.Fixed && d.IsReady) pending.Enqueue(d.RootDirectory);
                }
                else if (SafePath(folder) && Directory.Exists(folder)) pending.Enqueue(new DirectoryInfo(folder));
                if (pending.Count == 0) { Error = "无法读取范围，请重新选择本地文件夹"; return; }
                while (pending.Count > 0 && !Cancelled)
                {
                    var dir = pending.Dequeue();
                    try
                    {
                        dir.Refresh();
                        if (!dir.Exists || (dir.Attributes & Skipped) != 0) { Skips++; continue; }
                        foreach (var entry in dir.EnumerateFileSystemInfos())
                        {
                            if (Cancelled) return;
                            Examined++;
                            if (watch.ElapsedMilliseconds >= 240 || batch.Count >= 300) Publish(false);
                            if ((entry.Attributes & Skipped) != 0) { Skips++; continue; }
                            if (entry is DirectoryInfo) pending.Enqueue((DirectoryInfo)entry);
                            if (!Matches(entry.Name, words)) continue;
                            try { batch.Add(new Row(entry.FullName, entry)); }
                            catch (Exception) { Skips++; continue; }
                            if (++Found >= MaxResults) { Truncated = true; return; }
                        }
                    }
                    catch (Exception) { Skips++; }
                }
            }
            catch (Exception) { Error = "搜索中断，请更换范围重试"; }
            finally { Publish(true); }
        }
    }

    sealed class Options
    {
        static readonly string Store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Vesperfold", "finder.xml");
        public bool Remember, KeepFolder;
        public string Folder;
        public List<string> Recent = new List<string>();
        public Options()
        {
            if (!File.Exists(Store)) return;
            try
            {
                var xml = new XmlDocument { XmlResolver = null };
                using (var reader = XmlReader.Create(Store, new XmlReaderSettings {
                    XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 65536 }))
                    xml.Load(reader);
                var root = xml.DocumentElement;
                Remember = root.GetAttribute("history") == "yes";
                KeepFolder = root.GetAttribute("saveFolder") == "yes";
                if (KeepFolder && Desk.Local(root.GetAttribute("folder"))) Folder = root.GetAttribute("folder");
                if (Remember)
                    foreach (XmlNode n in root.SelectNodes("query"))
                        if (n.InnerText.Length <= 256 && Recent.Count < 10) Recent.Add(n.InnerText);
            }
            catch (Exception) { }
        }
        public bool Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Store));
                var xml = new XmlDocument();
                var root = xml.CreateElement("finder");
                xml.AppendChild(root);
                root.SetAttribute("history", Remember ? "yes" : "no");
                root.SetAttribute("saveFolder", KeepFolder ? "yes" : "no");
                if (KeepFolder && !String.IsNullOrEmpty(Folder)) root.SetAttribute("folder", Folder);
                if (Remember)
                    foreach (string text in Recent)
                    {
                        var n = xml.CreateElement("query");
                        n.InnerText = text;
                        root.AppendChild(n);
                    }
                xml.Save(Store + ".tmp");
                if (File.Exists(Store)) File.Replace(Store + ".tmp", Store, null);
                else File.Move(Store + ".tmp", Store);
                return true;
            }
            catch (Exception) { return false; }
        }
    }

    const string Markup = @"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Title='本地搜索 · Vesperfold'
    WindowStyle='None' AllowsTransparency='True' Background='Transparent' WindowStartupLocation='CenterScreen'
    ShowInTaskbar='False' ResizeMode='NoResize' FontFamily='Microsoft YaHei UI' FontSize='13'
    TextOptions.TextFormattingMode='Display' UseLayoutRounding='True' Foreground='@Ink@'>
<Window.Resources>
    <Style TargetType='TextBlock'><Setter Property='VerticalAlignment' Value='Center'/></Style>
    <Style TargetType='Button'>
        <Setter Property='Foreground' Value='@Muted@'/><Setter Property='Background' Value='Transparent'/>
        <Setter Property='Height' Value='30'/><Setter Property='Padding' Value='10,0'/><Setter Property='Cursor' Value='Hand'/>
        <Setter Property='BorderThickness' Value='0'/><Setter Property='BorderBrush' Value='Transparent'/>
        <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
            <Border Background='{TemplateBinding Background}' CornerRadius='3'>
                <Grid>
                    <Border Name='Over' Background='@Hover@' CornerRadius='3' Opacity='0'/>
                    <Border BorderThickness='{TemplateBinding BorderThickness}' BorderBrush='{TemplateBinding BorderBrush}' CornerRadius='2'/>
                    <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center' Margin='{TemplateBinding Padding}'/>
                </Grid>
            </Border>
            <ControlTemplate.Triggers>
                <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Over' Property='Opacity' Value='1'/></Trigger>
                <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Over' Property='Opacity' Value='1'/></Trigger>
                <Trigger Property='IsPressed' Value='True'><Setter Property='Opacity' Value='0.72'/></Trigger>
                <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.38'/></Trigger>
            </ControlTemplate.Triggers>
        </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style TargetType='ListBoxItem'>
        <Setter Property='HorizontalContentAlignment' Value='Stretch'/>
        <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'>
            <Border Name='Row' Margin='0,1,4,1' CornerRadius='3' Background='Transparent'>
                <Grid>
                    <Border Name='Line' CornerRadius='1' Width='3' Height='30' HorizontalAlignment='Left' Background='Transparent'/>
                    <ContentPresenter/>
                </Grid>
            </Border>
            <ControlTemplate.Triggers>
                <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Row' Property='Background' Value='@Surface@'/></Trigger>
                <Trigger Property='IsSelected' Value='True'><Setter TargetName='Row' Property='Background' Value='@Selected@'/>
                    <Setter TargetName='Line' Property='Background' Value='@Mint@'/></Trigger>
            </ControlTemplate.Triggers>
        </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style TargetType='ScrollBar'>
        <Setter Property='Width' Value='7'/>
        <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
            <Track Name='PART_Track' IsDirectionReversed='True' Width='7' HorizontalAlignment='Center'>
                <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>
                    <Border Margin='1' CornerRadius='3' Background='@Thumb@'/>
                </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
                <Track.DecreaseRepeatButton><RepeatButton Opacity='0' Command='ScrollBar.PageUpCommand'/></Track.DecreaseRepeatButton>
                <Track.IncreaseRepeatButton><RepeatButton Opacity='0' Command='ScrollBar.PageDownCommand'/></Track.IncreaseRepeatButton>
            </Track>
        </ControlTemplate></Setter.Value></Setter>
    </Style>
</Window.Resources>
<Border CornerRadius='5' Background='@Background@' BorderBrush='@Line@' BorderThickness='1'>
    <Grid Margin='20,0,20,12'>
        <Grid.RowDefinitions>
            <RowDefinition Height='52'/><RowDefinition Height='48'/><RowDefinition Height='42'/>
            <RowDefinition Height='38'/><RowDefinition Height='*'/><RowDefinition Height='38'/>
        </Grid.RowDefinitions>
        <Grid Name='Bar' Background='Transparent'>
            <StackPanel Orientation='Horizontal'>
                <ContentControl Name='BrandMark' Width='25' Height='25' VerticalAlignment='Center'/>
                <TextBlock Text='Vesperfold' FontFamily='Segoe UI' FontWeight='SemiBold' FontSize='16' Margin='8,0,0,1'/>
                <Path Data='M1,15 L7,1 M6,15 L12,1' Stroke='@Mint@' StrokeThickness='1.5' Margin='14,0,12,0' VerticalAlignment='Center'/>
                <TextBlock Text='本地搜索' Foreground='@Ink@' FontSize='14' FontWeight='SemiBold'/>
                <TextBlock Name='SectionCode' Text='FINDER   02' FontFamily='Consolas' Foreground='@Muted@' FontSize='11' Margin='10,2,0,0'/>
            </StackPanel>
            <StackPanel HorizontalAlignment='Right' Orientation='Horizontal'>
                <Button Name='Settings' ToolTip='搜索历史与隐私设置'>
                    <StackPanel Orientation='Horizontal'>
                        <Path Stroke='@Muted@' StrokeThickness='1.4' Data='M1,7 A7,7 0 1 1 2,12 M1,3 V8 H6 M8,4 V8 L11,10' Width='17' Height='17' VerticalAlignment='Center'/>
                        <TextBlock Text='历史与隐私' Margin='6,0,0,0'/>
                    </StackPanel>
                </Button>
                <Button Name='Close' ToolTip='关闭  Esc' Margin='7,0,0,0'>
                    <Path Width='14' Height='14' Stroke='@Ink@' StrokeThickness='1.4' Data='M1,1 L13,13 M1,13 L13,1'/>
                </Button>
            </StackPanel>
        </Grid>
        <Border Grid.Row='1' Background='@Surface@' CornerRadius='3' BorderThickness='1'>
            <Border.Style><Style TargetType='Border'>
                <Setter Property='BorderBrush' Value='@Line@'/>
                <Style.Triggers>
                    <Trigger Property='IsKeyboardFocusWithin' Value='True'><Setter Property='BorderBrush' Value='@Mint@'/></Trigger>
                </Style.Triggers>
            </Style></Border.Style>
            <Grid Margin='13,0,6,0'>
                <Grid.ColumnDefinitions><ColumnDefinition Width='27'/><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
                <Path Stroke='@Mint@' StrokeThickness='1.7' Width='20' Height='20' HorizontalAlignment='Left' VerticalAlignment='Center'
                    Data='M15,8 A7,7 0 1 1 1,8 A7,7 0 1 1 15,8 M13,13 L19,19'/>
                <TextBlock Name='Hint' Grid.Column='1' Foreground='@Muted@' FontSize='14' IsHitTestVisible='False' Margin='3,0,0,0'/>
                <TextBox Name='Query' MaxLength='256' Grid.Column='1' BorderThickness='0' Background='Transparent' FontSize='15'
                    Foreground='@Ink@' CaretBrush='@Mint@' SelectionBrush='@Selection@' VerticalContentAlignment='Center'/>
                <Button Name='Clear' Grid.Column='2' ToolTip='清空' Margin='5,0' Visibility='Collapsed'>
                    <Path Width='11' Height='11' Stroke='@Muted@' StrokeThickness='1.4' Data='M1,1 L10,10 M1,10 L10,1'/>
                </Button>
                <Button Name='Run' Grid.Column='3' Background='@Mint@' Foreground='@OnMint@' FontWeight='SemiBold' Width='94' Height='34'/>
            </Grid>
        </Border>
        <Grid Grid.Row='2'>
            <Grid.ColumnDefinitions><ColumnDefinition Width='Auto'/><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
            <StackPanel Name='Scopes' Orientation='Horizontal'/>
            <TextBlock Name='Location' Grid.Column='1' Foreground='@Muted@' TextTrimming='CharacterEllipsis' Margin='10,0,4,0' FontSize='12'/>
            <Button Name='Choose' Grid.Column='2' Foreground='@Mint@' Content='更改文件夹'/>
        </Grid>
        <Grid Grid.Row='3'>
            <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
            <Border Grid.ColumnSpan='2' Height='1' VerticalAlignment='Bottom' Background='@Line@'/>
            <Viewbox Stretch='Uniform' StretchDirection='DownOnly' HorizontalAlignment='Left' VerticalAlignment='Bottom'>
                <StackPanel Name='Kinds' Orientation='Horizontal'/>
            </Viewbox>
            <StackPanel Grid.Column='1' Orientation='Horizontal' HorizontalAlignment='Right'>
                <Button Name='Sort' ToolTip='更改排序方式' Padding='8,0'/>
                <Button Name='Direction' Foreground='@Mint@' Padding='6,0' FontSize='16'/>
            </StackPanel>
        </Grid>
        <Grid Grid.Row='4' Margin='0,10,0,8'>
            <Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='12'/><ColumnDefinition Width='244'/></Grid.ColumnDefinitions>
            <ListBox Name='Results' HorizontalContentAlignment='Stretch' BorderThickness='0' Padding='0' Background='Transparent' Foreground='@Ink@'
                ScrollViewer.HorizontalScrollBarVisibility='Disabled' VirtualizingStackPanel.VirtualizationMode='Recycling'
                ScrollViewer.VerticalScrollBarVisibility='Auto' IsTextSearchEnabled='False'>
                <ListBox.ItemTemplate>
                    <DataTemplate>
                        <Grid Margin='14,0,11,0' Height='40' VerticalAlignment='Center'>
                            <Grid.ColumnDefinitions><ColumnDefinition Width='39'/><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
                            <Path Data='M1,1 H12 L19,8 V23 H1 Z M12,1 V8 H19' Stroke='@Muted@' StrokeThickness='1.3'
                                  VerticalAlignment='Center' HorizontalAlignment='Left' Margin='4,0,0,0' Width='21' Height='24'>
                                <Path.Style><Style TargetType='Path'>
                                    <Setter Property='Visibility' Value='Collapsed'/>
                                    <Style.Triggers>
                                        <DataTrigger Binding='{Binding Icon}' Value='{x:Null}' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
                                            <Setter Property='Visibility' Value='Visible'/>
                                        </DataTrigger>
                                    </Style.Triggers>
                                </Style></Path.Style>
                            </Path>
                            <Image Source='{Binding Icon}' Width='27' Height='27' RenderOptions.BitmapScalingMode='HighQuality' HorizontalAlignment='Left'/>
                            <StackPanel Grid.Column='1' VerticalAlignment='Center'>
                                <TextBlock Text='{Binding Name}' Foreground='@Ink@' FontSize='14' TextTrimming='CharacterEllipsis'/>
                                <TextBlock Text='{Binding Folder}' Margin='0,2,0,0' Foreground='@Muted@' FontSize='11' TextTrimming='CharacterEllipsis'/>
                            </StackPanel>
                            <TextBlock Grid.Column='2' Margin='9,0,0,0' Text='{Binding Length}' FontFamily='Consolas' Foreground='@Muted@' FontSize='12'/>
                        </Grid>
                    </DataTemplate>
                </ListBox.ItemTemplate>
            </ListBox>
            <TextBlock Name='Empty' Foreground='@Muted@' TextWrapping='Wrap' TextAlignment='Center' HorizontalAlignment='Center' Margin='14'/>
            <Border Grid.Column='2' CornerRadius='4' Background='@Surface@' BorderBrush='@Line@' BorderThickness='1' Padding='12'>
                <Grid>
                    <Grid.RowDefinitions><RowDefinition Height='23'/><RowDefinition Height='*'/></Grid.RowDefinitions>
                    <StackPanel Orientation='Horizontal' VerticalAlignment='Top'>
                        <Path Data='M0,10 L4,0 H7 L3,10 Z M6,10 L10,0 H13 L9,10 Z' Fill='@Orange@' VerticalAlignment='Center'/>
                        <TextBlock Text='项目详情' FontWeight='SemiBold' FontSize='12' Margin='7,0,0,0'/>
                    </StackPanel>
                    <TextBlock Text='INSPECT' Foreground='@Muted@' HorizontalAlignment='Right' FontFamily='Consolas' FontSize='11' VerticalAlignment='Top' Margin='0,2,0,0'/>
                    <TextBlock Grid.Row='1' Name='NoSelection' Foreground='@Muted@' HorizontalAlignment='Center' Text='选择一项查看详情'/>
                    <Grid Name='Detail' Grid.Row='1'>
                        <Grid.RowDefinitions><RowDefinition Height='*'/><RowDefinition Height='Auto'/><RowDefinition Height='Auto'/>
                            <RowDefinition Height='Auto'/><RowDefinition Height='Auto'/><RowDefinition Height='Auto'/></Grid.RowDefinitions>
                        <Grid Margin='0,0,0,8' Background='@Inset@' ClipToBounds='True'>
                            <Grid IsHitTestVisible='False'>
                                <Path Data='M1,9 V1 H9' Stroke='@Muted@' HorizontalAlignment='Left' VerticalAlignment='Top'/>
                                <Path Data='M1,1 H9 V9' Stroke='@Muted@' HorizontalAlignment='Right' VerticalAlignment='Top'/>
                                <Path Data='M1,1 V9 H9' Stroke='@Muted@' HorizontalAlignment='Left' VerticalAlignment='Bottom'/>
                                <Path Data='M1,9 H9 V1' Stroke='@Muted@' HorizontalAlignment='Right' VerticalAlignment='Bottom'/>
                            </Grid>
                            <Image Name='Picture' Source='{Binding Icon}' RenderOptions.BitmapScalingMode='HighQuality' MaxWidth='64' MaxHeight='64' Stretch='Uniform'/>
                            <ScrollViewer Name='Reader' Margin='7,6,4,6' VerticalScrollBarVisibility='Auto' Visibility='Collapsed'>
                                <TextBox Name='TextPreview' IsReadOnly='True' VerticalAlignment='Top' FontSize='12'
                                         TextWrapping='Wrap' Foreground='@Ink@' Background='Transparent'
                                         BorderThickness='0' Padding='0' SelectionBrush='@Selection@'/>
                            </ScrollViewer>
                        </Grid>
                        <TextBlock Grid.Row='1' Text='{Binding Name}' TextTrimming='CharacterEllipsis' FontWeight='SemiBold' FontSize='15' HorizontalAlignment='Center'/>
                        <TextBlock Grid.Row='2' Name='Properties' FontSize='12' TextAlignment='Center' Foreground='@Muted@' Margin='0,5,0,9'/>
                        <Button Grid.Row='3' Name='Preview' Foreground='@Mint@' Background='@Chip@' Margin='0,0,0,6'/>
                        <Grid Grid.Row='4'>
                            <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width='8'/><ColumnDefinition/></Grid.ColumnDefinitions>
                            <Button Name='Accept' Content='打开' Background='@Mint@' FontWeight='SemiBold' Foreground='@OnMint@' Height='34'/>
                            <Button Name='CopyFile' Grid.Column='2' Background='@Chip@' Foreground='@Mint@' Height='34'
                                    FontWeight='SemiBold' ToolTip='选中搜索结果后按 Ctrl + C 复制文件'>
                                <StackPanel Orientation='Horizontal'>
                                    <Path Width='15' Height='16' Stroke='@Mint@' StrokeThickness='1.35' StrokeLineJoin='Round'
                                          Data='M5,5 H14 V15 H5 Z M2,11 H1 V1 H10 V2' VerticalAlignment='Center'/>
                                    <TextBlock Text='复制文件' Margin='6,0,0,0'/>
                                </StackPanel>
                            </Button>
                        </Grid>
                        <UniformGrid Grid.Row='5' Columns='2' Margin='0,4,0,0'>
                            <Button Name='Copy' Content='复制路径' Padding='3,0' ToolTip='Ctrl + Shift + C'/>
                            <Button Name='Reveal' Content='所在位置' Padding='3,0' ToolTip='Ctrl + Enter'/>
                        </UniformGrid>
                    </Grid>
                </Grid>
            </Border>
        </Grid>
        <Grid Grid.Row='5'>
            <Grid.ColumnDefinitions><ColumnDefinition Width='14'/><ColumnDefinition/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
            <Border Grid.ColumnSpan='3' Height='1' VerticalAlignment='Top' Background='@Line@'/>
            <Rectangle Width='6' Height='6' Fill='@Mint@' HorizontalAlignment='Left'/>
            <TextBlock Grid.Column='1' Name='Status' Foreground='@Muted@' TextTrimming='CharacterEllipsis' Margin='0,0,8,0' FontSize='12'/>
            <TextBlock Grid.Column='2' Name='Tips' Foreground='@Muted@' HorizontalAlignment='Right' FontSize='12' Text='↑ ↓ 选择     Enter 打开     Esc 关闭'/>
        </Grid>
        <Popup Name='Menu' Placement='Bottom' PlacementTarget='{Binding ElementName=Sort}' AllowsTransparency='True' StaysOpen='False'>
            <Border Background='@Surface@' BorderBrush='@Line@' BorderThickness='1' Padding='5' CornerRadius='3'>
                <StackPanel Name='Orders' Width='104'/>
            </Border>
        </Popup>
        <Popup Name='Privacy' Placement='Bottom' PlacementTarget='{Binding ElementName=Settings}' AllowsTransparency='True' StaysOpen='False'>
            <Border Background='@Surface@' BorderBrush='@Line@' BorderThickness='1' Padding='16' CornerRadius='3' Width='294'>
                <StackPanel>
                    <TextBlock Text='历史与隐私' FontSize='15' FontWeight='SemiBold' Foreground='@Ink@' Margin='0,0,0,12'/>
                    <CheckBox Name='Remember' Foreground='@Ink@' Content='在本机保存最近 10 个搜索词'/>
                    <CheckBox Name='Keep' Foreground='@Ink@' Margin='0,9,0,12' Content='记住上次选择的文件夹'/>
                    <TextBlock Text='每次打开都从桌面开始。关闭记录会清除已保存的搜索词。' FontSize='12' TextWrapping='Wrap' Foreground='@Muted@'/>
                    <Separator Margin='0,10,0,6' Background='@Line@'/>
                    <Grid><TextBlock Text='最近搜索' Foreground='@Ink@'/><Button Name='Erase' HorizontalAlignment='Right' Foreground='@Mint@' Content='清空'/></Grid>
                    <ScrollViewer VerticalScrollBarVisibility='Auto' MaxHeight='300'><StackPanel Name='History'/></ScrollViewer>
                </StackPanel>
            </Border>
        </Popup>
    </Grid>
</Border>
</Window>";
    // Resolve only palette tokens in our own static XAML. A search session
    // opens with the current theme and never needs a live resource listener.
    static Window CreateWindow()
    {
        string xaml = Markup.Replace("@Ink@",Art.Ink).Replace("@Muted@",Art.Muted)
            .Replace("@Mint@",Art.Mint).Replace("@OnMint@",Art.OnMint).Replace("@Background@",Art.Bg)
            .Replace("@Line@",Art.Line).Replace("@Surface@",Art.Surface)
            .Replace("@Chip@",Art.Soft).Replace("@Selected@",Art.Selected)
            .Replace("@Inset@",Art.Bg).Replace("@Orange@",Lab.Orange)
            .Replace("@Hover@",Art.Day ? "#1514795F" : "#189CDEC3")
            .Replace("@Thumb@",Art.Day ? "#8CA6A1" : "#536F6C")
            .Replace("@Selection@",Art.Day ? "#399F85" : "#70C1A7");
        return (Window)XamlReader.Parse(xaml);
    }
    sealed class Session
    {
        readonly Window w = CreateWindow();
        readonly Options options = new Options();
        readonly string[] paths;
        readonly TextBox input;
        readonly ListBox list;
        readonly List<Row> rows = new List<Row>();
        readonly BlockingCollection<Row> icons = new BlockingCollection<Row>();
        readonly Button run;
        readonly TextBlock status;
        readonly DispatcherTimer notification = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        int scope, kind, sort;
        bool reverse, searched, userSelect;
        volatile bool closed;
        string selected, info = "";
        Scan job;

        T Find<T>(string name) where T : class { return (T)w.FindName(name); }
        Button Button(string name) { return Find<Button>(name); }
        TextBlock Label(string name) { return Find<TextBlock>(name); }
        void Visible(string name, bool yes) { Find<UIElement>(name).Visibility = yes ? Visibility.Visible : Visibility.Collapsed; }
        Row Current { get { return list.SelectedItem as Row; } }
        void Choices(string section, string[] items, Action<int> change)
        {
            var panel = Find<StackPanel>(section);
            for (int i = 0; i < items.Length; i++)
            {
                int index = i;
                var b = new Button { Content = items[i], Margin = new Thickness(0,0,2,0) };
                if (section == "Kinds")
                {
                    b.Height = 37; b.Padding = new Thickness(11,0,11,2);
                    b.BorderThickness = new Thickness(0,0,0,2);
                }
                b.Click += delegate { change(index); };
                panel.Children.Add(b);
            }
        }
        void Mark(string section, int index)
        {
            var buttons = Find<StackPanel>(section).Children;
            for (int i = 0; i < buttons.Count; i++)
            {
                var b = (Button)buttons[i];
                b.Foreground = Art.Solid(i == index ? Art.Mint : Art.Muted);
                b.Background = i == index && section != "Kinds" ? Art.Solid(Art.Selected) : Brushes.Transparent;
                b.BorderBrush = i == index && section == "Kinds" ? b.Foreground : Brushes.Transparent;
                b.FontWeight = i == index ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }
        public Session(IEnumerable<string> source)
        {
            paths = source.Where(p => !String.IsNullOrEmpty(p)).Distinct(Same).ToArray();
            w.Width = Math.Min(836, SystemParameters.WorkArea.Width);
            w.Height = Math.Min(628, SystemParameters.WorkArea.Height);
            Visible("SectionCode",w.Width >= 560);
            Visible("Tips",w.Width >= 600);
            input = Find<TextBox>("Query");
            list = Find<ListBox>("Results");
            list.SizeChanged += delegate(object sender, SizeChangedEventArgs e) {
                if (!e.HeightChanged || e.NewSize.Height < 44) return;
                // Keep complete, evenly sized virtualized rows on short work areas.
                var host = PresentationSource.FromVisual(list);
                double scale = host == null ? 1 : host.CompositionTarget.TransformToDevice.M22;
                int count = Math.Max(1,(int)Math.Round(e.NewSize.Height / 54));
                double rowHeight = Math.Floor(e.NewSize.Height * scale / count + 0.001) / scale;
                var style = new Style(typeof(ListBoxItem), (Style)w.FindResource(typeof(ListBoxItem)));
                style.Setters.Add(new Setter(FrameworkElement.HeightProperty, rowHeight));
                list.ItemContainerStyle = style;
            };
            status = Label("Status");
            run = Button("Run");
            Find<ContentControl>("BrandMark").Content=Brand.Mark(25,Art.Day);
            var bar = Find<Grid>("Bar");
            bar.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) {
                if (e.LeftButton == MouseButtonState.Pressed) w.DragMove();
            };
            Choices("Scopes", new[]{"桌面", "指定文件夹", "本机磁盘"}, i => {
                if (i == 1 && String.IsNullOrEmpty(options.Folder)) Pick();
                else if (scope != i) Switch(i);
            });
            Choices("Kinds", Categories, i => { kind = i; Mark("Kinds", kind); Refresh(false); });
            Choices("Orders", Sorts, i => {
                Find<Popup>("Menu").IsOpen = false;
                sort = i; reverse = i == 1 || i == 2; Order(); Refresh(false);
            });
            Mark("Kinds", 0);
            Order();
            Button("Direction").Click += delegate { reverse = !reverse; Order(); Refresh(false); };
            Button("Sort").Click += delegate { Find<Popup>("Menu").IsOpen = true; };
            Button("Choose").Click += delegate { Pick(); };
            Button("Close").Click += delegate { w.Close(); };
            Button("Accept").Click += delegate { Open(); };
            Button("Copy").Click += delegate { Copy(false); };
            Button("CopyFile").Click += delegate { Copy(true); };
            Button("Reveal").Click += delegate { Reveal(); };
            Button("Preview").Click += delegate { Preview(); };
            Button("Clear").Click += delegate { input.Clear(); input.Focus(); };
            Button("Settings").Click += delegate { History(); Find<Popup>("Privacy").IsOpen = true; };
            Button("Erase").Click += delegate { options.Recent.Clear(); Save(); History(); };
            var remember = Find<CheckBox>("Remember");
            var folder = Find<CheckBox>("Keep");
            remember.IsChecked = options.Remember;
            folder.IsChecked = options.KeepFolder;
            remember.Click += delegate { options.Remember = remember.IsChecked == true; if (!options.Remember) options.Recent.Clear(); Save(); History(); };
            folder.Click += delegate { options.KeepFolder = folder.IsChecked == true; Save(); };
            notification.Tick += delegate { notification.Stop(); UpdateStatus(); };
            run.Click += delegate { if (scope == 0) Open(); else if (job != null) Stop(true); else Begin(); };
            input.TextChanged += delegate {
                if (scope != 0) { Stop(false); searched = false; rows.Clear(); }
                Refresh(false);
            };
            list.SelectionChanged += delegate { Detail(); };
            list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(delegate { QueueIcons(); }));
            list.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e) {
                if (e.ChangedButton == MouseButton.Left &&
                    ItemsControl.ContainerFromElement(list, e.OriginalSource as DependencyObject) is ListBoxItem) Open();
            };
            w.PreviewKeyDown += Keys;
            w.Loaded += delegate { Switch(0); };
            w.Closed += delegate {
                closed = true; Stop(false); notification.Stop(); icons.CompleteAdding();
            };
        }
        public Window TestWindow()
        {
            w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-16000;w.Top=-16000;w.ShowActivated=false;
            StartIcons();return w;
        }
        public string Show()
        {
            StartIcons();return w.ShowDialog() == true ? selected : null;
        }
        void StartIcons()
        {
            var worker = new Thread(new ThreadStart(delegate {
                foreach (Row r in icons.GetConsumingEnumerable())
                {
                    if (closed) break;
                    try
                    {
                        if (!Desk.Special(r.File) && !SafePath(r.File)) continue;
                        var img = ShellIcons.Get(r.File, 72);
                        Post(delegate { r.SetIcon(img); });
                    }
                    catch (Exception) { }
                }
            }));
            worker.IsBackground = true;
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }
        void Post(Action a)
        {
            if (closed || w.Dispatcher.HasShutdownStarted) return;
            w.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { if (!closed) a(); }));
        }
        void Request(Row row)
        {
            if (closed || row == null || row.Requested) return;
            row.Requested = true;
            icons.Add(row);
        }
        void QueueIcons()
        {
            Request(Current);
            var visible = FindChild<ScrollViewer>(list);
            int first = visible == null ? 0 : Math.Max(0,(int)visible.VerticalOffset);
            for (int i = first; i < list.Items.Count && i < first + 12; i++) Request((Row)list.Items[i]);
        }
        static T FindChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                var found = child as T ?? FindChild<T>(child);
                if (found != null) return found;
            }
            return null;
        }
        void Keys(object sender, KeyEventArgs e)
        {
            if (Find<Popup>("Privacy").IsOpen || Find<Popup>("Menu").IsOpen)
            {
                if (e.Key == Key.Escape) { Find<Popup>("Privacy").IsOpen = Find<Popup>("Menu").IsOpen = false; e.Handled = true; }
                return;
            }
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (job != null && scope != 0) Stop(true); else w.Close();
            }
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            { input.Focus(); input.SelectAll(); e.Handled = true; }
            else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && list.IsKeyboardFocusWithin)
            { Copy(true); e.Handled = true; }
            else if (e.Key == Key.C && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            { Copy(false); e.Handled = true; }
            else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
            { Reveal(); e.Handled = true; }
            else if (e.Key == Key.Enter && (input.IsKeyboardFocused || list.IsKeyboardFocusWithin))
            {
                e.Handled = true;
                if (scope != 0 && !searched) Begin(); else Open();
            }
            else if ((e.Key == Key.Up || e.Key == Key.Down) && !Find<TextBox>("TextPreview").IsKeyboardFocusWithin)
            {
                e.Handled = true;
                if (list.Items.Count == 0) return;
                list.SelectedIndex = Math.Min(list.Items.Count - 1, Math.Max(0, list.SelectedIndex + (e.Key == Key.Up ? -1 : 1)));
                list.ScrollIntoView(list.SelectedItem);
            }
        }
        void Order()
        {
            Button("Sort").Content = "按" + Sorts[sort] + "  ▾";
            Button("Direction").Content = reverse ? "↓" : "↑";
            Button("Direction").ToolTip = reverse ? "降序，点击切换" : "升序，点击切换";
            Mark("Orders", sort);
        }
        void Pick()
        {
            using (var picker = new Forms.FolderBrowserDialog { Description = "选择要搜索的本地文件夹", ShowNewFolderButton = false })
            {
                if (SafePath(options.Folder)) picker.SelectedPath = options.Folder;
                if (picker.ShowDialog() != Forms.DialogResult.OK) return;
                if (!SafePath(picker.SelectedPath)) { Flash("只支持本地文件夹，请避开网络路径和链接"); return; }
                options.Folder = picker.SelectedPath;
                if (options.KeepFolder) Save();
                Switch(1);
            }
        }
        void Switch(int i)
        {
            Stop(false);
            rows.Clear();
            scope = i; searched = false;
            Mark("Scopes", scope);
            var p = Label("Location");
            p.Text = i == 1 ? options.Folder : i == 2 ? "所有本机固定磁盘，按 Enter 后开始搜索" : "整理框及桌面项目";
            p.ToolTip = p.Text;
            Visible("Choose", i == 1);
            Label("Hint").Text = i == 0 ? "搜索桌面文件和应用" : "输入名称或扩展名，空格分隔关键词";
            input.Focus(); input.SelectAll();
            if (scope == 0) Begin(); else Refresh(false);
        }
        void Begin()
        {
            if (job != null || (scope != 0 && String.IsNullOrWhiteSpace(input.Text))) return;
            if (scope != 0) Record();
            searched = true; rows.Clear(); info = "";
            var task = job = new Scan();
            var words = Terms(input.Text);
            var folder = scope == 1 ? options.Folder : null;
            var desktop = scope == 0 ? paths : null;
            task.Report = delegate(List<Row> batch, bool final)
            {
                int tested = task.Examined, skips = task.Skips;
                Post(delegate {
                    if (job != task || task.Cancelled) return;
                    rows.AddRange(batch);
                    if (final) job = null;
                    string total = tested == 0 ? "" : "    已检查 " + tested.ToString("N0") + " 项";
                    info = final && task.Error != null ? task.Error :
                        final && task.Truncated ? "已达 5,000 项上限，请缩小搜索范围" :
                        (final ? "" : "搜索中") + total + (skips == 0 ? "" : "    已跳过 " + skips.ToString("N0") + " 项");
                    if (batch.Count != 0 || final) Refresh(true); else UpdateStatus();
                });
            };
            Refresh(false);
            ThreadPool.QueueUserWorkItem(delegate { task.Run(folder, words, desktop); });
        }
        void Stop(bool show)
        {
            if (job != null) { job.Cancelled = true; job = null; }
            info = show ? "已停止" : "";
            if (show) Refresh(true);
        }
        void Refresh(bool keep)
        {
            Row old = keep ? Current : null;
            var scroll = old == null ? null : FindChild<ScrollViewer>(list);
            double previousOffset = scroll == null ? 0 : scroll.VerticalOffset;
            var words = Terms(input.Text);
            var matches = rows.Where(r => (kind == 0 || r.Kind == kind)
                && (scope != 0 || Matches(r.Name, words) || Matches(Path.GetFileName(r.File), words)));
            IOrderedEnumerable<Row> ordered;
            if (sort == 1) ordered = reverse ? matches.OrderByDescending(r => r.Bytes) : matches.OrderBy(r => r.Bytes);
            else if (sort == 2) ordered = reverse ? matches.OrderByDescending(r => r.Date) : matches.OrderBy(r => r.Date);
            else if (sort == 3) ordered = reverse ? matches.OrderByDescending(r => r.Kind).ThenByDescending(r => r.Ext)
                                                  : matches.OrderBy(r => r.Kind).ThenBy(r => r.Ext);
            else ordered = reverse ? matches.OrderByDescending(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
                                   : matches.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase);
            var data = ordered.ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            userSelect = true;
            list.ItemsSource = data;
            list.SelectedItem = old != null && data.Contains(old) ? old : data.FirstOrDefault();
            userSelect = false;
            if (list.SelectedItem != null && old == null) list.ScrollIntoView(list.SelectedItem);
            else if (scroll != null && previousOffset > 0) scroll.ScrollToVerticalOffset(previousOffset);
            Detail();
            Visible("Hint", input.Text.Length == 0);
            Visible("Clear", input.Text.Length != 0);
            Visible("Empty", data.Count == 0);
            Label("Empty").Text = job != null ? "正在查找…" : scope != 0 && !searched
                ? "输入关键词后按 Enter 开始搜索" : "没有匹配项，试试其他关键词或分类";
            run.Content = scope == 0 ? "打开" : job != null ? "停止" : searched ? "重新搜索" : "开始搜索";
            run.IsEnabled = scope == 0 ? Current != null : words.Length > 0;
            Label("Tips").Text = job != null && scope != 0 ? "Esc 停止搜索" : scope != 0 && !searched ? "Enter 开始搜索" : "↑ ↓ 选择     Enter 打开     Esc 关闭";
            UpdateStatus(); QueueIcons();
        }
        void UpdateStatus()
        {
            if (!notification.IsEnabled) status.Text = list.Items.Count.ToString("N0") + " 项    " + info;
        }
        void Flash(string message)
        {
            status.Text = message; notification.Stop(); notification.Start();
        }
        void Record()
        {
            var text = input.Text.Trim();
            if (text.Length == 0 || !options.Remember) return;
            options.Recent.RemoveAll(s => Same.Equals(s,text));
            options.Recent.Insert(0, text);
            if (options.Recent.Count > 10) options.Recent.RemoveAt(10);
            Save();
        }
        void Save()
        {
            if (!options.Save()) Dialogs.Notice("搜索设置","无法保存搜索设置，请检查本地配置目录。");
        }
        void History()
        {
            var panel = Find<StackPanel>("History");
            panel.Children.Clear();
            foreach (string text in options.Recent)
            {
                var button = new Button { Content = new TextBlock { Text = text, MaxWidth = 220,
                    TextTrimming = TextTrimming.CharacterEllipsis }, ToolTip = text };
                button.Click += delegate {
                    Find<Popup>("Privacy").IsOpen = false;
                    input.Text = text; input.Focus(); input.SelectAll();
                };
                panel.Children.Add(button);
            }
            Button("Erase").IsEnabled = panel.Children.Count > 0;
            if (panel.Children.Count == 0) panel.Children.Add(new TextBlock { Text = "暂无记录", Foreground = Art.Solid(Art.Muted) });
        }
        void Detail()
        {
            if (userSelect) return;
            var row = Current;
            Visible("Detail", row != null);
            Visible("NoSelection", row == null);
            var detail = Find<Grid>("Detail");
            if (detail.DataContext == row) return;
            detail.DataContext = row;
            if (row == null) return;
            Request(row);
            var picture = Find<Image>("Picture");
            picture.SetBinding(Image.SourceProperty, "Icon");
            picture.MaxWidth = picture.MaxHeight = 64;
            Visible("Reader", false); Visible("Picture", true);
            bool local = !Desk.Special(row.File);
            Button("Copy").IsEnabled = local;
            Button("CopyFile").IsEnabled = local;
            Button("Reveal").IsEnabled = local && !String.IsNullOrEmpty(row.Folder);
            detail.ToolTip = local ? row.File : row.Name;
            string type = !local ? "系统项目" : row.Ext.Length > 1 ? row.Ext.Substring(1).ToUpperInvariant() : Categories[row.Kind];
            Label("Properties").Text = type + (row.Bytes < 0 ? "" : "  ·  " + row.Length)
                + (row.Date == DateTime.MinValue ? "" : Environment.NewLine + row.Date.ToString("yyyy-MM-dd  HH:mm"));
            Label("Properties").TextTrimming = TextTrimming.CharacterEllipsis;
            Visible("Preview", row.Bytes > 0 && (Is(" jpg jpeg png bmp gif ", row.Ext) && row.Bytes <= 32*1024*1024
                || Is(" md txt csv log json xml ini ", row.Ext)));
            Button("Preview").Content = row.Kind == 4 ? "预览图片" : "预览文本";
            Button("Preview").IsEnabled = true;
        }
        void Preview()
        {
            var row = Current;
            if (row == null) return;
            Button("Preview").IsEnabled = false;
            ThreadPool.QueueUserWorkItem(delegate {
                try
                {
                    if (!SafePath(row.File)) throw new IOException();
                    using (var file = new FileStream(row.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        if (row.Kind == 4)
                        {
                            if (file.Length > 32*1024*1024) throw new IOException();
                            var decoder = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                            int width = decoder.Frames[0].PixelWidth, height = decoder.Frames[0].PixelHeight;
                            if (width <= 0 || height <= 0 || (long)width * height > 64000000) throw new IOException();
                            file.Seek(0, SeekOrigin.Begin);
                            var image = new BitmapImage();
                            image.BeginInit();
                            image.StreamSource = file;
                            if (width >= height) image.DecodePixelWidth = Math.Min(384, width);
                            else image.DecodePixelHeight = Math.Min(384, height);
                            image.CacheOption = BitmapCacheOption.OnLoad;
                            image.EndInit(); image.Freeze();
                            Post(delegate {
                                if (Current != row) return;
                                var picture = Find<Image>("Picture");
                                picture.Source = image; picture.MaxWidth = 214; picture.MaxHeight = 210;
                                Visible("Preview", false);
                            });
                        }
                        else
                        {
                            using (var text = new StreamReader(file, Encoding.UTF8, true))
                            {
                                char[] buf = new char[4096];
                                string content = new string(buf, 0, text.ReadBlock(buf,0,buf.Length));
                                if (text.Peek() != -1) content += "…";
                                Post(delegate {
                                    if (Current != row) return;
                                    var preview = Find<TextBox>("TextPreview");
                                    preview.Text = content;
                                    preview.Select(0,0);
                                    Find<ScrollViewer>("Reader").ScrollToHome();
                                    Visible("Reader", true); Visible("Picture", false); Visible("Preview", false);
                                });
                            }
                        }
                    }
                }
                catch (Exception) { Post(delegate { if (Current == row) { Button("Preview").IsEnabled = true; Flash("无法预览该文件"); } }); }
            });
        }
        void Open()
        {
            if (Current == null) return;
            Record(); selected = Current.File; w.DialogResult = true;
        }
        void Copy(bool file)
        {
            var row = Current;
            if (row == null) return;
            if (!Copyable(row.File)) { Flash("只能复制可用的本地文件或文件夹"); return; }
            try
            {
                if (file) Clipboard.SetDataObject(FilePayload(row.File), true);
                else Clipboard.SetText(row.File);
                Flash(file ? (row.Kind == 1 ? "已复制文件夹，可前往目标位置粘贴" : "已复制文件，可前往目标位置粘贴") : "已复制完整路径");
            }
            catch (Exception) { Flash("剪贴板正忙，请稍后重试"); }
        }
        void Reveal()
        {
            if (Current == null || Desk.Special(Current.File) || String.IsNullOrEmpty(Current.Folder)) return;
            try { Desk.Open(Current.Folder); }
            catch (Exception) { Flash("无法打开所在位置"); }
        }
    }
}
