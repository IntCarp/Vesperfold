using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

internal static class Rules
{
    static readonly StringComparer Same = StringComparer.OrdinalIgnoreCase;
    static readonly char[] Separators = { ',', '，', ';', '；', '、', '|', '｜', '\t', '\r', '\n' };
    static readonly char[] ShortSeparators = Separators.Concat(new[]{' ', '　'}).ToArray();
    static readonly char[] Illegal = Path.GetInvalidFileNameChars();
    static readonly ConditionalWeakTable<Box, Pattern> cache = new ConditionalWeakTable<Box, Pattern>();

    static IEnumerable<string> Parts(string text, bool preserveSpaces)
    {
        return (text ?? "").Split(preserveSpaces ? Separators : ShortSeparators, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim()).Where(s => s.Length != 0).Distinct(Same);
    }

    static string Extension(string s)
    {
        if (s.StartsWith("*.",StringComparison.Ordinal)) s=s.Substring(2);
        else if (s.StartsWith(".",StringComparison.Ordinal)) s=s.Substring(1);
        if (s.Length == 0 || s[0]=='.' || s[s.Length-1]=='.' || s.Contains("..") || s.IndexOfAny(Illegal)>=0) return null;
        return s.ToLowerInvariant();
    }

    sealed class Pattern
    {
        public readonly string[] Words, Ends, Categories;
        public readonly bool Invalid;
        readonly string words, ends, types;
        public Pattern(string keywords, string extensions, string names)
        {
            words=keywords; ends=extensions; types=names;
            Words=Parts(keywords,true).ToArray();
            var parsed=Parts(extensions,false).Select(Extension).ToArray();
            Invalid=parsed.Any(s=>s==null);
            Ends=parsed.Where(s=>s!=null).Distinct(Same).ToArray();
            Categories=Catalog.Categories.Intersect(Parts(names,false),Same).ToArray();
        }
        public bool SameAs(Box b){return words==b.Keywords && ends==b.Extensions && types==b.Types;}
        public bool Active { get { return Words.Length+Ends.Length+Categories.Length>0; } }
        public bool Fits(Item item)
        {
            if (Words.Any(s=>item.Name.IndexOf(s,StringComparison.OrdinalIgnoreCase)>=0)) return true;
            if (Ends.Any(s=>item.Name.EndsWith("."+s,StringComparison.OrdinalIgnoreCase)) && !item.Folder) return true;
            return Categories.Length!=0 && Categories.Contains(item.Kind,Same);
        }
    }

    // Resolve metadata lazily. A keyword-only match does not need a filesystem lookup.
    sealed class Item
    {
        public readonly string File, Name;
        bool? folder;
        string kind;
        public Item(string file)
        {
            File=file;
            Name=Path.GetFileName(file.TrimEnd('\\','/'));
            if(file.EndsWith("\\",StringComparison.Ordinal) || file.EndsWith("/",StringComparison.Ordinal)) folder=true;
        }
        public bool Folder { get { if(!folder.HasValue) folder=Directory.Exists(File); return folder.Value; } }
        public string Kind { get { return kind ?? (kind=Catalog.Classify(File)); } }
    }

    static Pattern For(Box b)
    {
        Pattern p;
        if (cache.TryGetValue(b,out p) && p.SameAs(b)) return p;
        cache.Remove(b);
        return cache.GetValue(b,box=>new Pattern(box.Keywords,box.Extensions,box.Types));
    }
    public static bool Has(Box b)
    {
        return b!=null && b.Regular && For(b).Active;
    }
    public static Box Match(string path,IEnumerable<Box> groups)
    {
        if (groups==null || String.IsNullOrWhiteSpace(path) || Desk.Special(path) ||
            path.IndexOfAny(Path.GetInvalidPathChars())>=0 || path.StartsWith(@"\\",StringComparison.Ordinal)) return null;
        Item item=null;
        foreach (var box in groups)
        {
            if (!Has(box)) continue;
            if(item==null)item=new Item(path);
            if(For(box).Fits(item))return box;
        }
        return null;
    }
    public static bool Edit(Box b)
    {
        if(b==null || !b.Regular) return false;
        return new Editor(b,false).Window.ShowDialog()==true;
    }
    public static Window Preview(Box b)
    {
        return new Editor(b,true).Window;
    }

    sealed class Editor
    {
        readonly Box box;
        readonly bool preview;
        public readonly Window Window;
        readonly TextBox words,extensions;
        readonly Button save;
        readonly List<Button> choices=new List<Button>();
        readonly HashSet<string> selected=new HashSet<string>(Same);
        readonly List<Item> sample=new List<Item>();
        readonly HashSet<Item> reserved=new HashSet<Item>();
        readonly TextBlock result=Art.Text("",14,Art.Mint,true);
        readonly TextBlock examples=Art.Text("",12,Art.Ink);
        readonly TextBlock detail=Art.Text("",11.5,Art.Muted);
        readonly TextBlock amount=Lab.Mono("",11,Art.Mint,true);
        Pattern draft;
        bool updating;

        static TextBlock Note(string text)
        {
            var note=Art.Text(text,12,Art.Muted);
            note.TextWrapping=TextWrapping.Wrap;
            note.Margin=new Thickness(0,3,0,0);
            return note;
        }
        static void Heading(StackPanel panel,string code,string text)
        {
            var row=Art.GridOf(28,-1);
            row.Margin=new Thickness(0,14,0,6);
            Art.Put(row,Lab.Mono(code,12,Art.Mint,true),0);
            Art.Put(row,Art.Text(text,13,Art.Ink,true),1);
            panel.Children.Add(row);
        }
        static TextBox Field(StackPanel panel,string label,string value,string example)
        {
            var grid=new Grid();
            var input=new TextBox{Text=value??"",MaxLength=1024};
            AutomationProperties.SetName(input,label);
            grid.Children.Add(input);
            var hint=Art.Text(example,12.5,Art.Muted);
            hint.Margin=new Thickness(12,0,8,0);hint.IsHitTestVisible=false;
            grid.Children.Add(hint);
            Action refresh=()=>hint.Visibility=input.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            input.TextChanged+=delegate{refresh();};
            refresh();
            panel.Children.Add(grid);
            return input;
        }
        public Editor(Box b,bool test)
        {
            box=b;preview=test;
            Window=Art.Dialog("整理规则",526,test);
            var outer=new StackPanel();
            outer.Children.Add(Art.TitleBar(Window,"整理规则",20));
            var content=new StackPanel{Margin=new Thickness(0,0,6,0)};
            outer.Children.Add(new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=Math.Max(70,SystemParameters.WorkArea.Height-180)});
            var priority=Desk.Data==null?new List<Box>():Desk.Data.Regular.TakeWhile(x=>x!=b).ToList();
            var prior=priority.Where(Has).Select(For).ToList();
            if(Desk.Data!=null)
            {
                foreach(var path in Desk.All().Where(p=>Desk.Local(p)&&Desk.IsDesktop(p)).Distinct(Same))
                {
                    var item=new Item(path);
                    sample.Add(item);
                    if(prior.Any(p=>p.Fits(item)))reserved.Add(item);
                }
            }
            var title=Art.GridOf(27,-1,0);
            Art.Put(title,Art.Icon(b.Glyph<0?6:b.Glyph,Art.ColorOf(b),18),0);
            Art.Put(title,Art.Text(b.Caption,15,Art.Ink,true),1).ToolTip=b.Caption;
            Art.Put(title,Lab.Mono("RULE / "+(priority.Count+1).ToString("00"),11.5,Art.Mint,true),2);
            content.Children.Add(title);
            content.Children.Add(Note("满足任一条件即可归入此框。多个框同时匹配时，列表靠前的框优先。"));
            Heading(content,"01","文件名包含");
            words=Field(content,"文件名包含",b.Keywords,"例如  发票、项目周报、After Effects");
            content.Children.Add(Note("多个词用逗号、顿号或分号隔开，英文不区分大小写。"));
            Heading(content,"02","扩展名");
            extensions=Field(content,"扩展名",b.Extensions,"例如  pdf、.docx、*.xlsx");
            Heading(content,"03","文件类型   ·   可多选");
            var types=new WrapPanel();
            selected.UnionWith(For(b).Categories);
            for(int i=0;i<Catalog.Categories.Length;i++)
            {
                string category=Catalog.Categories[i];
                var choice=Art.Button(category,delegate{
                    if(!selected.Add(category))selected.Remove(category);
                    Update();
                });
                choice.Height=30;choice.MinWidth=67;choice.Margin=new Thickness(0,0,6,6);
                choice.Padding=new Thickness(9,3,9,3);choice.BorderThickness=new Thickness(1);
                choices.Add(choice);types.Children.Add(choice);
            }
            content.Children.Add(types);
            var summary=new StackPanel();
            var row=Art.GridOf(-1,0);
            Art.Put(row,result,0);Art.Put(row,amount,1);
            examples.Margin=new Thickness(0,7,0,0);
            detail.Margin=new Thickness(0,5,0,0);
            detail.TextWrapping=TextWrapping.Wrap;
            summary.Children.Add(row);summary.Children.Add(examples);summary.Children.Add(detail);
            var card=Art.Card(summary,13);card.Margin=new Thickness(0,9,0,1);
            card.BorderThickness=new Thickness(2,0,0,0);card.BorderBrush=Art.Solid(Art.Mint);
            card.Background=Art.Solid(Art.Selected);Lab.Bevel(card,8);content.Children.Add(card);
            save=Art.Button("保存规则",Save,true,18);save.IsDefault=true;
            var footer=Art.GridOf(-1,0);
            var clear=Art.Put(footer,Art.Button("清空规则",Clear),0);
            clear.Background=Art.Solid(Art.Surface);clear.Foreground=Art.Solid(Art.Muted);
            clear.HorizontalAlignment=HorizontalAlignment.Left;clear.Margin=new Thickness(0,20,0,0);
            Art.Put(footer,Dialogs.Footer(Window,save),1);
            outer.Children.Add(footer);
            Window.Content=Art.Chrome(outer);
            words.TextChanged+=delegate{Update();};
            extensions.TextChanged+=delegate{Update();};
            Window.Loaded+=delegate{if(!preview)words.Focus();};
            Update();
        }

        void Update()
        {
            if(updating)return;
            draft=new Pattern(words.Text,extensions.Text,String.Join("、",selected));
            save.IsEnabled=!draft.Invalid;
            for(int i=0;i<choices.Count;i++)
            {
                bool yes=selected.Contains(Catalog.Categories[i]);
                var choice=choices[i];
                choice.Background=Art.Solid(yes?Art.Selected:Art.Soft);
                choice.Foreground=Art.Solid(yes?Art.Mint:Art.Muted);
                choice.BorderBrush=Art.Solid(yes?Art.Mint:Art.Outline);
                AutomationProperties.SetName(choice,Catalog.Categories[i]+(yes?" 已选":" 未选"));
            }
            result.Foreground=Art.Solid(draft.Invalid?Lab.Orange:Art.Mint);
            examples.ToolTip=null;
            if(draft.Invalid)
            {
                result.Text="请检查扩展名";amount.Text="";
                examples.Text="可以输入 pdf、.pdf 或 *.pdf 等格式。";
                detail.Text="请勿输入完整路径、单独的星号或问号。";return;
            }
            if(!draft.Active)
            {
                result.Text="尚未设置条件";amount.Text="0 / "+sample.Count;
                examples.Text="填写关键词、扩展名或选择文件类型，可预览归类结果。";
                detail.Text="保存空规则后，此框将停止按自定义条件收录项目。";return;
            }
            var matches=sample.Where(draft.Fits).ToList();
            int skipped=matches.RemoveAll(reserved.Contains);
            result.Text="整理预览  ·  "+matches.Count+" 项";amount.Text=matches.Count+" / "+sample.Count;
            examples.Text=matches.Count==0?"当前桌面没有可归入此框的项目":String.Join("、",matches.Take(3).Select(i=>Desk.Label(i.File)))+(matches.Count>3?"  …":"");
            if(matches.Count>0)examples.ToolTip=String.Join("\n",matches.Take(10).Select(i=>i.Name));
            detail.Text=(skipped>0?"另有 "+skipped+" 项优先归入其他框。":"")+"预览范围为整个桌面，保存只更新规则。";
        }
        void Clear()
        {
            updating=true;words.Clear();extensions.Clear();selected.Clear();updating=false;
            Update();words.Focus();
        }
        void Save()
        {
            if(preview || draft.Invalid)return;
            string names=String.Join("、",draft.Words),exts=String.Join("、",draft.Ends),kinds=String.Join("、",draft.Categories);
            if(box.Keywords!=names || box.Extensions!=exts || box.Types!=kinds)
            {
                Desk.Snapshot();
                box.Keywords=names;box.Extensions=exts;box.Types=kinds;
                Desk.Changed();
            }
            Window.DialogResult=true;
        }
    }
}
