using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;

// The host owns sampling and window placement. This body keeps its six rows,
// text elements and plots alive across samples and setting changes.
internal sealed class MonitorView : Grid
{
    static string Blue { get { return Art.Day?"#14658A":"#96D8EC"; } }
    static string Amber { get { return Art.Day?"#964407":"#FFBC7D"; } }
    const int HistoryLength=60;
    static readonly string[] Names={"CPU","内存","GPU","网络","磁盘","系统盘"};
    static readonly string[] Units={"B","KB","MB","GB","TB","PB","EB"};
    static readonly CultureInfo Numbers=CultureInfo.InvariantCulture;
    readonly Meter[] meters=new Meter[6];
    int shown=-1;
    bool dense, borderless;

    // Shared by the floating window and the settings preview. No wallpaper
    // sampling: a short, centered halo follows just the glyphs and plots.
    static DropShadowEffect lightHalo,darkHalo;
    static DropShadowEffect Halo()
    {
        var effect=Art.Day?lightHalo:darkHalo;
        if(effect!=null)return effect;
        effect=new DropShadowEffect{BlurRadius=2.5,Color=Art.Day?Colors.White:Colors.Black,
            ShadowDepth=0,Opacity=1,RenderingBias=RenderingBias.Performance};
        effect.Freeze();
        if(Art.Day)lightHalo=effect;else darkHalo=effect;
        return effect;
    }
    internal static void PaintEdge(MonitorOptions options,Border plate)
    {
        string edge=options.Borderless?null:options.UseAccent?SystemAccent.Current:Art.Mint;
        var brush=options.Borderless?null:Art.Solid(String.IsNullOrEmpty(edge)?Art.Mint:edge);
        if(plate.BorderBrush!=brush)plate.BorderBrush=brush;
    }
    internal static void PaintSurface(MonitorOptions options,Border plate,Grid ink,Grid caption,MonitorView body)
    {
        plate.Background=options.ClearPanel?null:Art.Tint(Art.Day?Art.Surface:Art.Bg,options.Alpha);
        plate.BorderThickness=new Thickness(options.Borderless?0:1);
        PaintEdge(options,plate);
        caption.Effect=options.ClearPanel||options.Alpha<144?Halo():null;
        // Bare text over an arbitrary wallpaper needs a stronger outline.
        // Keep the frame out of the effect so its alpha and accent stay exact.
        ink.Effect=options.ClearPanel||options.Alpha<64?caption.Effect:null;
        if(body!=null){
            body.Borderless=options.Borderless;
            body.Effect=caption.Effect;
        }
    }
    public bool Borderless
    {
        get { return borderless; }
        set
        {
            if(borderless==value)return;
            borderless=value;
            UpdateDividers();
        }
    }
    void UpdateDividers()
    {
        bool first=true;
        for(int i=0;i<meters.Length;i++)
        {
            bool active=(shown&(1<<i))!=0;
            meters[i].ShowDivider(active&&!first&&!borderless);
            if(active)first=false;
        }
    }

    public MonitorView()
    {
        IsHitTestVisible=false;
        ClipToBounds=true;
        TextOptions.SetTextRenderingMode(this,TextRenderingMode.Grayscale);
        for(int i=0;i<meters.Length;i++)
        {
            RowDefinitions.Add(new RowDefinition());
            var m=meters[i]=new Meter(i);
            Grid.SetRow(m,i);
            Children.Add(m);
        }
        Render(null,0,false);
    }
    static double RowHeight(bool compact) { return compact ? 24 : 42; }
    public static double BodyHeight(int mask,bool compact)
    {
        int count=0;
        for(int bits=mask&63;bits!=0;bits&=bits-1)count++;
        return count*RowHeight(compact);
    }
    public void Render(IList<MachineSample> history,int mask,bool compact)
    {
        mask&=63;
        if(shown!=mask || dense!=compact)
        {
            for(int i=0;i<meters.Length;i++)
            {
                bool active=(mask&(1<<i))!=0;
                RowDefinitions[i].Height=new GridLength(active?RowHeight(compact):0);
                meters[i].Visibility=active?Visibility.Visible:Visibility.Collapsed;
                if(!active)continue;
                meters[i].Layout(compact);
            }
            shown=mask; dense=compact;
            UpdateDividers();
        }
        for(int i=0;i<meters.Length;i++)
            if((mask&(1<<i))!=0)meters[i].Update(history,compact);
    }

    static bool Valid(double n) { return n>=0 && !Double.IsInfinity(n); }
    static double Percent(double n) { return Valid(n)&&n<=100?n:Double.NaN; }
    static double Ratio(double a,double b)
    {
        return Valid(a)&&Valid(b)&&b>0&&a<=b ? 100*(a/b) : double.NaN;
    }
    static double Value(MachineSample s,int index,bool second)
    {
        if(s==null)return double.NaN;
        switch(index)
        {
            case 0:return Percent(s.Cpu);
            case 1:return Percent(s.Memory);
            case 2:return Percent(s.Gpu);
            case 3:return second?s.Up:s.Down;
            case 4:return second?s.WriteRate:s.ReadRate;
            default:return Ratio(s.DiskFree,s.DiskTotal);
        }
    }
    static string Pct(double n)
    {
        if(!Valid(n))return "—";
        if(n>0 && n<0.1)return "<0.1%";
        return n.ToString("0.#",Numbers)+"%";
    }
    static int Unit(ref double n)
    {
        int u=0;
        while(n>=1023.5 && u<Units.Length-1){ n/=1024; u++; }
        return u;
    }
    static string Bytes(double n,bool rate)
    {
        if(!Valid(n))return "—";
        int u=Unit(ref n);
        string amount=n>0 && n<0.1 ? "<0.1" : n.ToString(n<10&&u>0?"0.##":n<100?"0.#":"0",Numbers);
        return amount+" "+Units[u]+(rate?"/s":"");
    }
    static string Capacity(MachineSample s)
    {
        if(s==null || !Valid(Ratio(s.MemoryUsed,s.MemoryTotal)))return "";
        double total=s.MemoryTotal,used=s.MemoryUsed;
        int u=Unit(ref total);
        used/=Math.Pow(1024,u);
        string a=used>0 && used<0.1?"<0.1":used.ToString(used<100?"0.#":"0",Numbers);
        return a+"/"+total.ToString(total<100?"0.#":"0",Numbers)+" "+Units[u];
    }
    static string DriveName(MachineSample s)
    {
        string drive=s==null?null:s.Drive;
        if(String.IsNullOrWhiteSpace(drive)||!Char.IsLetter(drive[0]))return "";
        return Char.ToUpperInvariant(drive[0])+":";
    }
    static FrameworkElement Glyph(int index)
    {
        string[] lines={
            "M4,4 H14 V14 H4 Z M7,7 H11 V11 H7 Z M6,2 V4 M12,2 V4 M6,14 V16 M12,14 V16 M2,6 H4 M2,12 H4 M14,6 H16 M14,12 H16",
            "M1,4 H17 V13 H1 Z M4,7 V10 M7.3,7 V10 M10.7,7 V10 M14,7 V10 M4,13 V15 M7,13 V15 M11,13 V15 M14,13 V15",
            "M1,3 V15 M1,5 H16 V13 H1 M4,13 V15 H11 V13 M5,8 H7 M5,10 H7 M14,9 A2,2 0 1 1 10,9 A2,2 0 1 1 14,9",
            "M5,2 V15 M2,12 L5,15 L8,12 M13,16 V3 M10,6 L13,3 L16,6",
            "M2,3 H16 V8 H2 Z M2,11 H16 V16 H2 Z M5,5.5 H6 M5,13.5 H6 M12,5.5 H13 M12,13.5 H13",
            "M2,10 L4,3 H14 L16,10 V15 H2 Z M2,10 H16 M5,12.5 H7 M13,12.5 H13.2"
        };
        var geo=Geometry.Parse(lines[index]);geo.Freeze();
        return new System.Windows.Shapes.Path { Data=geo,Width=18,Height=18,StrokeThickness=1.35,
            Stroke=Art.Solid(Art.Muted),StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            StrokeLineJoin=PenLineJoin.Round,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,5,0) };
    }

    sealed class Meter : Grid
    {
        readonly int index;
        readonly bool pair;
        readonly Border divider;
        readonly FrameworkElement icon;
        readonly TextBlock name,drive,primary,secondary;
        readonly Plot plot;
        readonly UniformGrid rates;
        readonly StackPanel values;
        readonly string color;
        public Meter(int id)
        {
            index=id;
            pair=id==3||id==4;
            color=id==1||id==3||id==5?Blue:Art.Mint;
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star) });
            ColumnDefinitions.Add(new ColumnDefinition());
            divider=Art.Put(this,new Border { Height=0.7,Background=Art.Tint(Art.Muted,47),VerticalAlignment=VerticalAlignment.Top },0);
            Grid.SetColumnSpan(divider,3);
            var title=Art.Put(this,new StackPanel { Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center },0);
            icon=Glyph(id);
            title.Children.Add(icon);
            var caption=new StackPanel { VerticalAlignment=VerticalAlignment.Center };
            name=Art.Text(Names[id],12.5,Art.Ink,true);
            drive=Lab.Mono("",10.5,Art.Muted);
            drive.Visibility=Visibility.Collapsed;
            caption.Children.Add(name);
            caption.Children.Add(drive);
            title.Children.Add(caption);
            plot=Art.Put(this,new Plot(color,id==4?Amber:Art.Mint,pair,id==5),1);
            if(pair)
            {
                rates=Art.Put(this,new UniformGrid { VerticalAlignment=VerticalAlignment.Center },2);
                primary=Rate(id==3?"↓":"读",color);
                secondary=Rate(id==3?"↑":"写",id==4?Amber:Art.Mint);
            }
            else
            {
                values=Art.Put(this,new StackPanel { VerticalAlignment=VerticalAlignment.Center },2);
                primary=Lab.Mono("",16,Art.Ink,true);
                secondary=Lab.Mono("",11,Art.Muted);
                if(id==5)secondary.FontFamily=Art.Face;
                primary.TextAlignment=secondary.TextAlignment=TextAlignment.Right;
                values.Children.Add(primary);values.Children.Add(secondary);
            }
        }
        TextBlock Rate(string label,string tint)
        {
            var panel=Art.GridOf(17,-1);
            panel.Margin=new Thickness(3,0,0,0);panel.Height=17;
            var prefix=Art.Put(panel,Art.Text(label,index==3?14:11,tint,true),0);
            prefix.TextAlignment=TextAlignment.Center;
            var value=Art.Put(panel,Lab.Mono("",12.5,Art.Ink,true),1);
            value.TextAlignment=TextAlignment.Right;
            rates.Children.Add(panel);
            return value;
        }
        public void ShowDivider(bool visible)
        {
            divider.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        }
        public void Layout(bool compact)
        {
            icon.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
            ColumnDefinitions[0].Width=new GridLength(compact?(index==5?58:36):index==5?65:55);
            ColumnDefinitions[2].Width=new GridLength(pair?compact?0:88:index==1||index==5?compact?64:82:58);
            plot.Margin=new Thickness(4,compact?5:8,5,compact?5:8);
            plot.Visibility=compact&&pair?Visibility.Collapsed:Visibility.Visible;
            if(pair)
            {
                Grid.SetColumn(rates,compact?1:2);
                Grid.SetColumnSpan(rates,compact?2:1);
                rates.Rows=compact?1:2;
                rates.Columns=compact?2:1;
                primary.FontSize=secondary.FontSize=compact?11.5:12.5;
            }
            else primary.FontSize=compact?13:index==5?14.5:16;
        }
        public void Update(IList<MachineSample> history,bool compact)
        {
            var s=history==null||history.Count==0?null:history[history.Count-1];
            double n=Value(s,index,false);
            if(!compact||!pair)plot.Update(history,index);
            if(pair)
            {
                primary.Text=Bytes(n,true);
                secondary.Text=Bytes(Value(s,index,true),true);
                return;
            }
            bool storage=index==5;
            if(storage)
            {
                string disk=DriveName(s);
                name.Text=compact?(disk==""?"可用空间":disk+" 可用"):Names[index];
                drive.Text=compact?"":disk;
            }
            primary.Text=storage?Bytes(s==null?double.NaN:s.DiskFree,false):Pct(n);
            primary.Foreground=Art.Solid(primary.Text=="—"?Art.Muted:
                (storage&&n<10)||(!storage&&n>=90)?Amber:Art.Ink);
            secondary.Text=compact?"":storage?(Valid(n)?"可用 "+Pct(n):"可用空间"):index==1?Capacity(s):"";
            secondary.Visibility=String.IsNullOrEmpty(secondary.Text)?Visibility.Collapsed:Visibility.Visible;
            drive.Visibility=String.IsNullOrEmpty(drive.Text)?Visibility.Collapsed:Visibility.Visible;
        }
    }

    sealed class Plot : FrameworkElement
    {
        readonly Pen[] strokes;
        readonly Brush fill;
        readonly bool dual,capacity;
        readonly double[][] samples;
        readonly Pen guide;
        readonly Brush empty;
        int count;
        double ceiling;
        static Pen Line(Brush brush,double width)
        {
            var pen=new Pen(brush,width) { LineJoin=PenLineJoin.Round, StartLineCap=PenLineCap.Round, EndLineCap=PenLineCap.Round };
            pen.Freeze();return pen;
        }
        public Plot(string primary,string secondary,bool pair,bool gauge)
        {
            dual=pair;
            capacity=gauge;
            samples=new[]{new double[HistoryLength],new double[HistoryLength]};
            strokes=new[]{Line(Art.Solid(primary),1.35),Line(Art.Solid(secondary),1.25)};
            guide=Line(Art.Tint(Art.Muted,54),0.7);
            empty=Art.Tint(Art.Muted,63);
            fill=new LinearGradientBrush(Art.ColorAt(primary,82),Art.ColorAt(primary,6),90);
            fill.Freeze();
        }

        public void Update(IList<MachineSample> history,int index)
        {
            int length=history==null?0:history.Count;
            count=Math.Min(HistoryLength,length);
            ceiling=dual?1:100;
            for(int i=0;i<count;i++)
                for(int channel=0;channel<(dual?2:1);channel++)
                {
                    double n=Value(history[length-count+i],index,channel==1);
                    samples[channel][i]=n;
                    if(dual&&Valid(n))ceiling=Math.Max(ceiling,n);
                }
            InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc)
        {
            double w=ActualWidth,h=ActualHeight;
            if(w<9||h<5)return;
            if(capacity)
            {
                double n=count==0?double.NaN:samples[0][count-1];
                if(!Valid(n))return;
                var brush=Art.Solid(n<10?Amber:Blue);
                int cells=Math.Max(5,(int)Math.Floor(w/6));
                double step=w/cells,level=n/100*cells,thickness=Math.Min(8,h*.55);
                for(int i=0;i<cells;i++)
                {
                    var area=new Rect(i*step,(h-thickness)/2,step-1.5,thickness);
                    dc.DrawRectangle(empty,null,area);
                    if(level>i)dc.DrawRectangle(brush,null,new Rect(area.X,area.Y,area.Width*Math.Min(1,level-i),area.Height));
                }
                return;
            }
            double baseline=h-2;
            dc.DrawLine(guide,new Point(1,baseline),new Point(w-1,baseline));
            for(int i=1;i<4;i++)
            {
                double x=w*i/4;
                dc.DrawLine(guide,new Point(x,baseline),new Point(x,baseline-3));
            }
            if(dual)Trace(dc,1,w,h);
            Trace(dc,0,w,h);
        }
        void Trace(DrawingContext dc,int channel,double w,double h)
        {
            if(count==0)return;
            var data=samples[channel];
            var pen=strokes[channel];
            double spacing=(w-4)/(HistoryLength-1);
            int i=0;
            // Each run is independent: unavailable samples leave a real gap.
            while(i<count)
            {
                if(!Valid(data[i])){i++;continue;}
                int start=i;
                while(i<count && Valid(data[i]))i++;
                int end=i-1;
                double left=w-2-(count-1-start)*spacing;
                var first=new Point(left,h-2-data[start]/ceiling*(h-4));
                Point last=first;
                if(end>start)
                {
                    var path=new StreamGeometry();
                    using(var ctx=path.Open())
                    {
                        ctx.BeginFigure(first,!dual,false);
                        for(int k=start+1;k<=end;k++)
                        {
                            last=new Point(left+(k-start)*spacing,h-2-data[k]/ceiling*(h-4));
                            ctx.LineTo(last,true,false);
                        }
                        if(!dual)
                        {
                            ctx.LineTo(new Point(last.X,h-2),false,false);
                            ctx.LineTo(new Point(left,h-2),false,false);
                        }
                    }
                    path.Freeze();
                    dc.DrawGeometry(dual?null:fill,pen,path);
                }
                if(end==count-1 || end==start)
                {
                    double radius=end==count-1?1.85:0.85;
                    dc.DrawEllipse(pen.Brush,null,last,radius,radius);
                }
            }
        }
    }
}
