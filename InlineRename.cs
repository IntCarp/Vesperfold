using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

internal sealed partial class Frame {
    TextBox renameField;
    Border renameSurface;
    TextBlock renameLabel;
    string renamePath,renameInitial;
    Desk.FileIdentity renameIdentity;
    bool renameCommitting,renameMenu,renameQueued;
    DispatcherTimer renameDelay;
    internal bool EditingName {get{return renameField!=null;}}

    void SetupInlineRename(){
        PreviewMouseDown+=delegate{
            DisarmRename();
            if(EditingName&&!renameSurface.IsMouseOver)QueueRenameCommit();
        };
        PreviewMouseWheel+=delegate{DisarmRename();};
        PreviewKeyDown+=delegate{DisarmRename();};
        Deactivated+=delegate{DisarmRename();QueueRenameCommit();};
        IsVisibleChanged+=delegate{if(!IsVisible)EndRename(false);};
        Closed+=delegate{EndRename(false);};
    }

    bool CanRenameLabel(string path,ModifierKeys mods,int count){
        return count==1&&mods==ModifierKeys.None&&!EditingName&&!Desk.Special(path)&&
            selected.Contains(path)&&!MultipleSelected;
    }

    void DisarmRename(){
        if(renameDelay==null)return;
        renameDelay.Stop();renameDelay=null;
    }

    // The next click might be the start of a double-click or a drag. Wait
    // for the system double-click interval after a clean label release.
    void DelayRename(string path){
        DisarmRename();
        int selection=selectionVersion;
        renameDelay=new DispatcherTimer(DispatcherPriority.Background){
            Interval=TimeSpan.FromMilliseconds(System.Windows.Forms.SystemInformation.DoubleClickTime+8)};
        renameDelay.Tick+=delegate{
            DisarmRename();
            if(selection==selectionVersion&&FileKeyFocus()&&Desk.Eq(lastFile,path)&&
                CanRenameLabel(path,Keyboard.Modifiers,1))Desk.Guard(()=>BeginInlineRename(path));
        };
        renameDelay.Start();
    }

    Border RenameTile(string file){
        return tiles.Children.OfType<Border>().FirstOrDefault(t=>Desk.Eq(t.Tag as string,file));
    }

    internal bool BeginInlineRename(string path){
        if(Desk.Special(path)||!Desk.Local(path)||!Desk.LiveSourcesAllowed||Desk.Closing)return false;
        var owner=FileViews().FirstOrDefault(f=>f.visible.Any(p=>Desk.Eq(p,path)));
        if(owner==null||!owner.IsVisible||owner.Folded)return false;
        if(owner!=this)return owner.BeginInlineRename(path);
        if(EditingName)return Desk.Eq(path,renamePath);
        int stem;
        string initial=LocalFiles.RenameText(path,out stem);
        if(!Desk.IdentityOf(path,out renameIdentity))
            throw new IOException("无法验证选中的项目，请在资源管理器中重命名。");
        DisarmRename();CancelGesture();lastFile=null;
        if(!Loose){
            int target=visible.FindIndex(p=>Desk.Eq(p,path))/PageSize;
            if(page!=target){page=target;Build();}
        }
        var tile=RenameTile(path);
        if(tile==null)return false;
        if(!selected.Contains(path)||MultipleSelected)Select(path,ModifierKeys.None);
        UpdateLayout();tile.BringIntoView();UpdateLayout();
        if(!Loose)PauseHover();
        renamePath=path;renameInitial=initial;
        var field=renameField=new TextBox{
            Style=null,MaxLength=255,Text=initial,FontFamily=Art.Face,FontSize=ListMode?12.3:12,
            BorderThickness=new Thickness(0),Background=Art.Solid(Art.Surface),
            Foreground=Art.Solid(Art.Ink),CaretBrush=Art.Solid(Art.Ink),
            Padding=new Thickness(2,0,2,0),VerticalContentAlignment=VerticalAlignment.Center,
            TextAlignment=ListMode?TextAlignment.Left:TextAlignment.Center,
            TextWrapping=ListMode?TextWrapping.NoWrap:TextWrapping.Wrap,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,
            AcceptsReturn=false,AcceptsTab=false,AllowDrop=false};
        AutomationProperties.SetName(field,"重命名 "+initial);
        InputMethod.SetIsInputMethodEnabled(field,true);
        renameSurface=new Border{
            Child=field,Tag="InlineRename",Background=Art.Solid(Art.Surface),
            CornerRadius=new CornerRadius(4),BorderThickness=new Thickness(1),
            BorderBrush=Art.Solid(Art.Mint),Padding=new Thickness(1),
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
        field.PreviewKeyDown+=(sender,e)=>{
            if(e.Handled||field!=renameField)return;
            if(e.Key==Key.Tab){
                var mods=Keyboard.Modifiers;
                if((mods&~ModifierKeys.Shift)!=0)return;
                e.Handled=true;
                if(!e.IsRepeat)RenameTab(mods);
                return;
            }
            if(e.Key!=Key.Escape&&e.Key!=Key.Return)return;
            e.Handled=true;
            if(e.Key==Key.Escape)EndRename(true);
            else if(!e.IsRepeat)CommitInlineRename(true);
        };
        field.TextChanged+=delegate{
            if(renameField!=field)return;
            renameSurface.BorderBrush=Art.Solid(Art.Mint);
            field.ToolTip=null;
        };
        field.ContextMenuOpening+=delegate{renameMenu=true;};
        field.ContextMenuClosing+=delegate{renameMenu=false;};
        field.LostKeyboardFocus+=delegate{if(field==renameField)QueueRenameCommit();};
        root.Children.Add(renameSurface);
        root.LayoutUpdated+=PositionRename;
        root.UpdateLayout();
        PositionRename(null,EventArgs.Empty);
        if(!EditingName)return false;
        if(!Desk.Testing){ActivateForInput();Keyboard.Focus(field);}
        field.Select(0,stem);
        return true;
    }

    // A watcher may rebuild the tiles during an edit. The editor lives on
    // the frame so the IME, selection and draft survive a normal refresh.
    void PositionRename(object sender,EventArgs e){
        if(!EditingName||renameCommitting||!root.IsArrangeValid)return;
        var tile=RenameTile(renamePath);
        if(tile==null||Folded||!tile.IsVisible){EndRename(false);return;}
        if(!tile.IsArrangeValid)return;
        var label=((Grid)tile.Child).Children.OfType<TextBlock>().FirstOrDefault();
        if(label==null)return;
        if(renameLabel!=label){
            if(renameLabel!=null)renameLabel.Opacity=1;
            renameLabel=label;label.Opacity=0;
        }
        var at=label.TranslatePoint(new Point(),root);
        var clip=new Rect(viewer.TranslatePoint(new Point(),root),viewer.RenderSize);
        if(!clip.IntersectsWith(new Rect(at,label.RenderSize))){
            // Once its label has scrolled away, do not leave an orphaned
            // editor over the title or the paging controls.
            QueueRenameCommit();return;
        }
        double width=Math.Min(root.ActualWidth-2,Math.Max(48,label.ActualWidth+6));
        double height=ListMode?Math.Min(25,tile.ActualHeight):renameField.LineCount==1?23:36;
        double x=Math.Max(1,Math.Min(root.ActualWidth-width-1,at.X-3));
        double y=Math.Max(clip.Top,Math.Min(clip.Bottom-height,
            ListMode?at.Y+(label.ActualHeight-height)*.5:at.Y-3));
        if(width<=0||height<=0)return;
        renameSurface.Width=width;renameSurface.Height=height;
        renameSurface.Margin=new Thickness(x,y,0,0);
    }

    void QueueRenameCommit(){
        if(!EditingName||renameMenu||renameCommitting||renameQueued)return;
        var field=renameField;
        renameQueued=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
            if(field!=renameField)return;
            renameQueued=false;
            if(!renameMenu&&!renameCommitting)CommitInlineRename(false);
        }));
    }
    bool SameRenameTarget(){
        Desk.FileIdentity current;
        return EditingName&&!Desk.Closing&&Desk.IdentityOf(renamePath,out current)&&renameIdentity.Same(current);
    }
    void EndRename(bool focus){
        DisarmRename();
        if(!EditingName)return;
        var panel=renameSurface;
        renameField=null;renameSurface=null;renamePath=renameInitial=null;renameMenu=renameQueued=false;
        root.LayoutUpdated-=PositionRename;
        if(renameLabel!=null){renameLabel.Opacity=1;renameLabel=null;}
        root.Children.Remove(panel);
        if(!Loose)ResumeHover();
        if(focus)FocusFiles();
    }
    void RenameTab(ModifierKeys mods){
        // A successful rename can reorder a sorted view. Resolve the next
        // path from the order the user saw before committing the edit.
        var order=CommandOrder();
        int at=Array.FindIndex(order,p=>Desk.Eq(p,renamePath));
        int step=(mods&ModifierKeys.Shift)!=0?-1:1;
        if(at<0||!CommitInlineRename(true)||!IsVisible)return;
        for(int i=1;i<order.Length;i++){
            var path=order[(at+order.Length+i*step)%order.Length];
            if(Desk.Special(path))continue;
            // A stale or protected item is not a valid rename destination.
            try{if(BeginInlineRename(path))return;}
            catch(IOException){}
            catch(UnauthorizedAccessException){}
        }
    }
    bool CommitInlineRename(bool explicitAccept){
        if(!EditingName||renameCommitting)return false;
        if(Desk.Closing||!Desk.LiveSourcesAllowed||!IsVisible||Folded){EndRename(false);return false;}
        string path=renamePath;
        renameCommitting=true;
        try{
            bool unchanged=renameField.Text==renameInitial||renameField.Text==Path.GetFileName(path);
            string next;
            try{next=LocalFiles.CommitRename(path,renameField.Text,true,SameRenameTarget);}
            catch(Exception error){
                string reason=error.GetBaseException().Message;
                if(explicitAccept&&EditingName){
                    renameSurface.BorderBrush=Art.Solid(Art.Day?"#B23832":"#FF9B88");
                    renameField.ToolTip=reason;
                    AutomationProperties.SetHelpText(renameField,reason);
                    renameField.SelectAll();
                }else EndRename(false);
                Desk.Notify(reason);return false;
            }
            if(next==null&&!unchanged&&explicitAccept)return false;
            EndRename(explicitAccept);
            if(next==null)return true;
            bool completed=false;
            Desk.Guard(delegate{
                Desk.Renamed(path,next);
                Desk.RecordRename(path,next);
                Desk.AfterFile();
                if(explicitAccept&&IsVisible)SelectResults(new[]{next},true);
                completed=true;
            });
            return completed;
        }finally{renameCommitting=false;}
    }
}
