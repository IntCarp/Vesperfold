using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

internal static class Lab {
    public static string Lime {get{return Art.Mint;}}
    public static string Orange {get{return Art.Day?"#B85A26":"#F4AD80";}}
    public static string Paper {get{return Art.Day?"#F8FCFA":"#E4EAE5";}}
    public static string Graphite {get{return Art.Day?"#E9F1EF":"#162124";}}
    static readonly FontFamily Technical=new FontFamily("Consolas");
    public static TextBlock Mono(string label,double size=11,string color=null,bool bold=false){
        var t=Art.Text(label,size,color??Art.Muted,bold);t.FontFamily=Technical;
        if(bold)t.FontWeight=FontWeights.Bold;
        return t;
    }
    public static TextBlock Type(string label,double size,string color,bool bold=false){
        var t=Art.Text(label,size,color,bold);t.FontFamily=new FontFamily("Segoe UI");
        if(bold)t.FontWeight=FontWeights.Bold;return t;
    }
    public static void Bevel(FrameworkElement item,int corner=12){
        item.SizeChanged+=delegate{
            double w=item.ActualWidth,h=item.ActualHeight;
            if(w<corner*2||h<corner*2)return;
            var polygon=new StreamGeometry();
            using(var p=polygon.Open()){
                p.BeginFigure(new Point(0,0),true,true);
                p.PolyLineTo(new[]{new Point(w-corner,0),new Point(w,corner),new Point(w,h),new Point(corner,h),new Point(0,h-corner)},true,false);
            }
            polygon.Freeze();item.Clip=polygon;
        };
    }
    public static Button DropChoice(string[] labels,int index,Action<int> select){
        Button b=null;
        b=Art.Button("",delegate{
            var menu=new ContextMenu{Placement=PlacementMode.Bottom,PlacementTarget=b,HasDropShadow=false};
            Art.AddMenuStyles(menu);
            for(int i=0;i<labels.Length;i++){
                int n=i;Art.Command(menu,labels[n],()=>select(n),-1,index==n);
            }
            menu.IsOpen=true;
        });
        var caption=Art.GridOf(-1,18);
        caption.Width=102;
        Art.Put(caption,Art.Text(labels[index],12.5),0);
        Art.Put(caption,Art.Icon(12,Lime,14),1);
        b.Content=caption;b.Height=29;b.Padding=new Thickness(9,4,8,4);
        return b;
    }
}
