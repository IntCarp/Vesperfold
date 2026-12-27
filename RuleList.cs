using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

internal sealed class RuleList {
    readonly Window window;
    readonly StackPanel list=new StackPanel();
    public static void Open(){new RuleList(false).window.ShowDialog();}
    public static Window Preview(){return new RuleList(true).window;}
    public static bool Shift(Box b,int offset){
        var regular=Desk.Data.Regular.ToList();int old=regular.IndexOf(b),next=old+offset;
        if(old<0||next<0||next>=regular.Count||old==next)return false;
        var all=Desk.Data.Boxes;
        int a=all.IndexOf(b),z=all.IndexOf(regular[next]);
        Desk.Snapshot();all[a]=regular[next];all[z]=b;Desk.Changed();
        return true;
    }
    RuleList(bool preview){
        window=Art.Dialog("归类顺序与规则",542,preview);
        var panel=new StackPanel();
        panel.Children.Add(Art.TitleBar(window,"归类顺序与规则",22));
        var guide=Art.Text("桌面项目从上到下匹配，进入第一个符合条件的框。未命中规则时按文件类型整理。这里的顺序也用于“我的桌面”，不会移动桌面上的框。",12,Art.Muted);
        guide.TextWrapping=TextWrapping.Wrap;guide.Margin=new Thickness(0,0,0,14);panel.Children.Add(guide);
        var viewer=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=Math.Max(145,Math.Min(405,SystemParameters.WorkArea.Height-245)),Content=list};
        panel.Children.Add(viewer);
        var footer=Art.GridOf(-1,0,0);footer.Margin=new Thickness(0,16,0,0);
        Art.Put(footer,Lab.Mono("VF   /   ROUTING",10),0);
        var add=Art.Put(footer,Art.Button("新建整理框",()=>Desk.Guard(()=>{int was=Desk.Data.Boxes.Count;Desk.Add();Update();if(was!=Desk.Data.Boxes.Count)viewer.ScrollToEnd();}),false,17),1);
        add.Margin=new Thickness(0,0,8,0);
        var done=Art.Put(footer,Art.Button("完成",window.Close,true),2);done.MinWidth=70;
        panel.Children.Add(footer);window.Content=Art.Chrome(panel);Update();
    }
    void Update(){
        list.Children.Clear();
        var all=Desk.Data.Regular.ToArray();
        if(all.Length==0){list.Children.Add(Art.Text("新建一个普通整理框后，就可以设置规则。",13,Art.Muted));return;}
        int i=0;
        foreach(var b in all){
            bool active=Rules.Has(b);
            var line=Art.GridOf(28,32,-1,30,30,73);line.Height=56;
            Art.Put(line,Lab.Mono((++i).ToString("00"),12),0);
            Art.Put(line,Art.Icon(b.Glyph,Art.ColorOf(b),19),1).HorizontalAlignment=HorizontalAlignment.Left;
            var names=Art.Put(line,new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,7,0)},2);
            names.Children.Add(Art.Text(b.Caption,13,Art.Ink,true));
            string condition=String.Join("  ·  ",new[]{b.Keywords,b.Extensions,b.Types}.Where(s=>!String.IsNullOrWhiteSpace(s)));
            var note=Art.Text(active?condition:"未设置",11,active?Lab.Lime:Art.Muted);note.Margin=new Thickness(0,2,0,0);
            if(active)note.ToolTip=condition;
            names.Children.Add(note);
            var up=Art.Put(line,Art.Flat(13,"提高优先级",()=>{if(Shift(b,-1))Update();},Art.Muted,26),3);
            var down=Art.Put(line,Art.Flat(12,"降低优先级",()=>{if(Shift(b,1))Update();},Art.Muted,26),4);
            up.IsEnabled=i>1;down.IsEnabled=i<all.Length;
            var edit=Art.Put(line,Art.Button(active?"编辑":"设置",()=>Desk.Guard(()=>{if(Rules.Edit(b))Update();})),5);
            edit.Margin=new Thickness(6,0,0,0);edit.Height=29;edit.Foreground=Art.Solid(active?Lab.Lime:Art.Ink);
            list.Children.Add(new Border{Background=Art.Solid(Art.Surface),Padding=new Thickness(10,0,8,0),Margin=new Thickness(0,0,5,3),Child=line});
        }
    }
}
