using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

internal sealed partial class Frame {
    [DllImport("user32.dll",EntryPoint="GetActiveWindow")]
    static extern IntPtr ActiveThreadWindow();
    [DllImport("user32.dll",EntryPoint="SetActiveWindow")]
    static extern IntPtr ActivateThreadWindow(IntPtr window);
    // A query belongs to this window only. Folder refreshes replace Model.Live,
    // so filter its current contents before the regular sort and pagination.
    TextBox frameQuery;
    TextBlock queryHint;
    string frameTerm="";
    int pageBeforeQuery;
    double scrollBeforeQuery;
    bool FrameSearching {get{return frameQuery!=null;}}
    bool HasFrameQuery {get{return frameTerm.Length>0;}}
    IEnumerable<string> FramePaths(){
        if(!HasFrameQuery)return Model.Paths;
        return Model.Paths.Where(p=>Desk.Label(p).IndexOf(frameTerm,StringComparison.OrdinalIgnoreCase)>=0);
    }
    void PrepareFrameSearch(){
        if(!FrameSearching)return;
        if(!Desk.Data.SearchButton){EndFrameSearch();return;}
        queryHint.Foreground=Art.Solid(Art.Muted);
        // Keep a folded box open at its original header until the user exits.
        // Neither its saved Fold flag nor the global hover option is changed.
        if(Model.Fold){
            StopHoverTimers();ClearReveal();transient=false;hoverPinned=true;
        }
    }
    void FrameSearchKey(object sender,KeyEventArgs e){
        if(!FrameSearching||e.Handled||e.Key!=Key.Escape)return;
        e.Handled=true;ToggleFrameSearch();
    }
    void SetSearchHint(string text){
        search.ToolTip=text;AutomationProperties.SetName(search,text);
    }
    void FocusFrameQuery(){
        if(!FrameSearching||!IsVisible||Desk.Testing)return;
        // NativeLayer uses WS_EX_NOACTIVATE for desktop clicks. Only explicit
        // text input requests keyboard activation. Keep the window style intact.
        if(!IsActive)Activate();
        // WPF can mark the editor focused even if the thread's Win32 focus
        // stayed on the previous HWND. Only activate our own UI-thread window
        // for an explicit request to type. Never retry in the background.
        var window=Hwnd;
        if(window!=IntPtr.Zero&&ActiveThreadWindow()!=window)ActivateThreadWindow(window);
        if(!FrameSearching||!IsVisible)return;
        frameQuery.Focus();
    }
    void ClearFrameQuery(){
        frameQuery.Clear();FocusFrameQuery();
    }
    void QueryChanged(object sender,TextChangedEventArgs e){
        if(sender!=frameQuery)return;
        queryHint.Visibility=frameQuery.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        var next=frameQuery.Text.Trim();
        if(String.Equals(frameTerm,next,StringComparison.OrdinalIgnoreCase))return;
        if(!HasFrameQuery){pageBeforeQuery=page;scrollBeforeQuery=viewer.VerticalOffset;}
        frameTerm=next;page=HasFrameQuery?0:pageBeforeQuery;
        Build();
        viewer.ScrollToVerticalOffset(HasFrameQuery?0:scrollBeforeQuery);
    }
    void EndFrameSearch(){
        if(HasFrameQuery){page=pageBeforeQuery;viewer.ScrollToVerticalOffset(scrollBeforeQuery);}
        frameTerm="";
        frameQuery.TextChanged-=QueryChanged;
        header.Children.Remove(frameQuery);header.Children.Remove(queryHint);
        frameQuery=null;queryHint=null;
        title.Visibility=Visibility.Visible;SetSearchHint("在此框内搜索");
    }
    void ToggleFrameSearch(){
        CancelGesture();
        if(FrameSearching){EndFrameSearch();Build();return;}
        if(Loose||!Desk.Data.SearchButton)return;
        title.Visibility=Visibility.Collapsed;
        SetSearchHint("清空并退出框内搜索 (Esc)");
        // GestureZone excludes controls with a string tag from the header's
        // drag, delayed fold and double-click-to-hide gestures.
        frameQuery=Art.Put(header,new TextBox{Tag="FrameSearch",FontSize=12.5,Height=26,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(1,0,3,0),
            VerticalContentAlignment=VerticalAlignment.Center,AllowDrop=true},1);
        AutomationProperties.SetName(frameQuery,"在"+Model.Caption+"中搜索");
        InputMethod.SetIsInputMethodEnabled(frameQuery,true);
        queryHint=Art.Put(header,Art.Text("搜索此框",12,Art.Muted),1);
        queryHint.IsHitTestVisible=false;queryHint.Margin=new Thickness(13,0,6,0);
        frameQuery.PreviewMouseLeftButtonDown+=delegate{FocusFrameQuery();};
        frameQuery.MouseLeftButtonDown+=(s,e)=>{e.Handled=true;};
        frameQuery.PreviewDragEnter+=Over;frameQuery.PreviewDragOver+=Over;frameQuery.PreviewDrop+=Dropped;
        frameQuery.TextChanged+=QueryChanged;
        Build();FocusFrameQuery();
    }
}
