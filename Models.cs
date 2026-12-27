using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Serialization;

[XmlRoot("Layout")]
public class Layout {
    [XmlElement("Box")] public List<Box> Boxes = new List<Box>();
    [XmlArrayItem("Item")] public List<string> Loose = new List<string>();
    [XmlElement("Spot")] public List<DesktopSpot> Spots=new List<DesktopSpot>();
    // Empty indices in the manual left strip. Neither files nor placeholders
    // are duplicated in the saved layout. Older layouts start with no gaps.
    [XmlElement("LeftGap")] public List<int> LeftGaps=new List<int>();
    [XmlIgnore] internal List<string> PreviousLeft;
    [XmlAttribute] public bool Managed=true;
    [XmlAttribute] public bool Locked,Hover,Auto,Dbl,Arrows,SearchButton,Blur;
    [XmlAttribute] public int DblScope; // 0 desktop, 1 frames, 2 both
    [XmlAttribute] public bool Snap=true,ShortLabels=true;
    [XmlAttribute] public int DesktopSize=2,DesktopSort;
    [XmlAttribute] public bool DesktopDesc,PublicFolders;
    [XmlAttribute] public bool SimpleFrames,Compact;
    [XmlAttribute] public bool Day;
    [XmlAttribute] public bool Lightweight=true;
    [XmlAttribute] public bool Borderless,ClearPanel,UseAccent;
    [XmlElement("Monitor")] public MonitorOptions Monitor=new MonitorOptions();
    [XmlAttribute] public bool DropBar=true;
    [XmlAttribute] public string Hotkey="";
    [XmlIgnore] public IEnumerable<Box> Regular {get{return Boxes.Where(b=>b.Regular);}}
}
public class Box {
    [XmlAttribute] public string Name="新分组";
    [XmlAttribute] public bool Named;
    public static bool ValidTitle(string value){
        if(String.IsNullOrWhiteSpace(value)||value.Trim().Length>64)return false;
        try{System.Xml.XmlConvert.VerifyXmlChars(value);}
        catch(System.Xml.XmlException){return false;}
        return !value.Any(Char.IsControl);
    }
    public void SetTitle(string value){
        if(!ValidTitle(value))throw new ArgumentException("请输入 1 到 64 个字符的整理框名称。");
        Name=value.Trim();Alias="";Named=true;
    }
    [XmlAttribute] public int X,Y,W=391,H=379,Alpha=72;
    [XmlAttribute] public bool Fold,List,Locked;
    // Each setting inherits the global value independently. -1 = inherit, 0 = off, 1 = on.
    [XmlAttribute] public int Borderless=-1,ClearPanel=-1,UseAccent=-1;
    [XmlIgnore] public bool NoEdge {get{return Borderless<0?Desk.Data.Borderless:Borderless==1;}}
    [XmlIgnore] public bool SystemBorder {get{return UseAccent<0?Desk.Data.UseAccent:UseAccent==1;}}
    [XmlIgnore] public bool NoFill {get{return ClearPanel<0?Desk.Data.ClearPanel:ClearPanel==1;}}
    [XmlAttribute] public string Kind="",Source="",Alias="",Filter="",Category="";
    [XmlAttribute] public string Keywords="",Extensions="",Types="";
    [XmlAttribute] public int Glyph=-1,Tint=-1,Size=1,Sort;
    [XmlAttribute] public bool Desc,Dates;
    [XmlElement("Item")] public List<string> Items = new List<string>();
    [XmlIgnore] public bool Map {get{return Kind=="map";}}
    [XmlIgnore] public bool Recent {get{return Kind=="recent";}}
    [XmlIgnore] public bool Frequent {get{return Kind=="freq";}}
    [XmlIgnore] public bool Regular {get{return !(Map||Recent||Frequent);}}
    [XmlIgnore] public string Caption {get{return String.IsNullOrWhiteSpace(Alias)?Name:Alias;}}
    [XmlIgnore] public string Mode {get{return Map?"文件夹映射":Recent?"最近文档":Frequent?"常用项目":"整理框";}}
    [XmlIgnore] public List<string> Live=new List<string>();
    [XmlIgnore] public List<string> Paths {get{return Regular?Items:Live;}}
    [XmlIgnore] public string Error="";
    [XmlIgnore] public bool Loading;
    [XmlIgnore] public int Rev;
    [XmlIgnore] public DateTime Reload=DateTime.MaxValue;
    [XmlIgnore] public bool ActiveLock {get{return Locked||Desk.Data.Locked;}}
    public void Normalize(int index){
        if(UseAccent>1||UseAccent< -1)UseAccent=-1;
        if(Borderless>1||Borderless< -1)Borderless=-1;
        if(ClearPanel>1||ClearPanel< -1)ClearPanel=-1;
        if(String.IsNullOrWhiteSpace(Name))Name="新分组";
        if(String.IsNullOrEmpty(Kind))Kind="";
        if(Glyph<0||Glyph>=Art.Symbols.Length){
            Glyph=Design.GlyphFor(this);
            if(Glyph<0)Glyph=index%Art.Symbols.Length;
        }
        if(Tint<0||Tint>=Art.Colors.Length)Tint=Design.ColorFor(Glyph);
        Size=Math.Max(0,Math.Min(Size,2)); Alpha=Math.Max(13,Math.Min(230,Alpha));
        if(Sort<0||Sort>4)Sort=0;
        if(!Named&&Name=="新建格子"&&String.IsNullOrWhiteSpace(Alias)){
            Alias=Design.DefaultTitle(Glyph,index);
        }
        W=Math.Max(120,Math.Min(16000,W)); H=Math.Max(96,Math.Min(16000,H));
    }
}
internal static class Design {
    public static int GlyphFor(Box b){
        if(b.Map)return 3;
        if(b.Frequent)return 7;
        if(b.Recent)return 8;
        string title=b.Name.ToLowerInvariant();
        if(title.Contains("game")||title.Contains("游戏"))return 1;
        if(b.List||title.Contains("文件夹"))return 3;
        if(title.Contains("云盘")||title.Contains("网盘"))return 4;
        if(title.Contains("创作")||title.Contains("设计"))return 5;
        if(title.Contains("办公"))return 0;
        if(title.Contains("应用"))return 6;
        if(title.Contains("文档"))return 9;
        if(title.Contains("图片"))return 10;
        if(title.Contains("常用"))return 7;
        if(title.Contains("影音"))return 2;
        string sample=String.Join(" ",b.Items.Take(12).Select(Desk.Label)).ToLowerInvariant();
        if(sample.Contains("网盘"))return 4;
        if(sample.Contains("adobe")||sample.Contains("photoshop"))return 5;
        if(sample.Contains("wallpaper")||sample.Contains("变声")||sample.Contains("壁纸"))return 2;
        if(sample.Contains("word")||sample.Contains("excel"))return 0;
        if(b.Name=="新建格子")return 6;
        return -1;
    }
    public static string DefaultTitle(int glyph,int index){
        switch(glyph){
        case 0:return "办公与效率";case 1:return "游戏";case 2:return "影音与桌面";
        case 3:return "文件夹";case 4:return "云盘";case 5:return "创作与设计";
        case 6:return "应用与工具";
        default:return "分组 "+(index+1);
        }
    }
    public static int ColorFor(int glyph){
        int[] colors={0,1,2,3,4,1,0,5,4,3,2,0};
        return glyph>=0&&glyph<colors.Length?colors[glyph]:0;
    }
}
