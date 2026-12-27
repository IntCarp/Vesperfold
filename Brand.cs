using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LinePath=System.Windows.Shapes.Path;

[assembly:AssemblyTitle("Vesperfold")]
[assembly:AssemblyProduct("Vesperfold")]
[assembly:AssemblyDescription("Vesperfold · 本地桌面整理")]
[assembly:AssemblyVersion("3.4.1.0")]
[assembly:AssemblyFileVersion("3.4.1.1")]

internal static class Brand {
    public const string Name="Vesperfold";
    static void Facet(Canvas c,string contour,string paint){
        var layer=new LinePath{Data=Geometry.Parse(contour),Fill=(Brush)new BrushConverter().ConvertFromString(paint)};
        c.Children.Add(layer);
    }
    public static Viewbox Mark(double size,bool tile=false){
        var c=new Canvas{Width=64,Height=64};
        if(tile)c.Children.Add(new Border{Width=64,Height=64,CornerRadius=new CornerRadius(15),
            Background=new LinearGradientBrush(Color.FromRgb(42,57,56),Color.FromRgb(16,22,24),62)});
        Facet(c,"M5,14 L23,20 L34,53 L31,56 Z","#92E3BE");
        Facet(c,"M23,20 L38,33 L31,56 Z","#41967C");
        Facet(c,"M31,56 L38,25 L59,12 L39,52 Z","#F2FFFA");
        Facet(c,"M31,56 L44,33 L59,12 L39,52 Z","#B2EBD9");
        Facet(c,"M31,4 L33.9,11.1 L41,14 L33.9,16.9 L31,24 L28.1,16.9 L21,14 L28.1,11.1 Z","#FFB389");
        return new Viewbox{Width=size,Height=size,Child=c};
    }
#if GENERATE_ICON
    static byte[] Render(int side){
        var mark=Mark(side,true);var size=new Size(side,side);
        mark.Measure(size);mark.Arrange(new Rect(size));mark.UpdateLayout();
        var bmp=new RenderTargetBitmap(side,side,96,96,PixelFormats.Pbgra32);bmp.Render(mark);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
        using(var ms=new MemoryStream()){enc.Save(ms);return ms.ToArray();}
    }
    [STAThread] public static void Main(string[] args){
        int[] sizes={16,20,24,32,40,48,64,128,256};
        using(var f=new BinaryWriter(File.Create(args[0]))){
            f.Write((short)0);f.Write((short)1);f.Write((short)sizes.Length);
            int offset=6+16*sizes.Length;
            foreach(int n in sizes){
                var data=Render(n);f.Write((byte)(n%256));f.Write((byte)(n%256));f.Write((short)0);
                f.Write((short)1);f.Write((short)32);f.Write(data.Length);f.Write(offset);
                long resume=f.BaseStream.Position;f.BaseStream.Position=offset;f.Write(data);offset+=data.Length;f.BaseStream.Position=resume;
                if(n==256&&args.Length>1)File.WriteAllBytes(args[1],data);
            }
        }
    }
#endif
}
