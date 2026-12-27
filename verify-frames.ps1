# 只读检查新版 Vesperfold 窗口。默认以 40 个物理像素为步长，不移动鼠标，不激活窗口。
[CmdletBinding()]
param([ValidateRange(8,200)][int]$Step=40,[ValidateRange(0,2147483647)][int]$ProcessId=0)
$ErrorActionPreference='Stop'
if (-not ('VesperfoldProbe32' -as [type])) {
Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

public static class VesperfoldProbe32 {
    delegate bool Callback(IntPtr h, IntPtr data);
    [StructLayout(LayoutKind.Sequential)]
    struct Point { public int x,y; }
    [StructLayout(LayoutKind.Sequential)]
    struct Rect {
        public int l,t,r,b;
        public bool Contains(Point p){return l<=p.x && p.x<r && t<=p.y && p.y<b;}
        public override string ToString(){return String.Format("({0}, {1}) {2}×{3}",l,t,r-l,b-t);}
    }
    [DllImport("user32")] static extern bool EnumWindows(Callback visit,IntPtr data);
    [DllImport("user32")] static extern bool EnumChildWindows(IntPtr h,Callback visit,IntPtr data);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] static extern int GetWindowLongW(IntPtr h,int index);
    [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr h,out int id);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder name,int n);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder name,int n);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr h,out Rect rect);
    [DllImport("user32")] static extern int GetSystemMetrics(int id);
    [DllImport("user32")] static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr mode);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h,int key,out int value,int n);
    static int Pid(IntPtr h){int pid;GetWindowThreadProcessId(h,out pid);return pid;}
    static string ClassName(IntPtr h){var s=new StringBuilder(128);GetClassName(h,s,s.Capacity);return s.ToString();}
    static bool IsFrame(IntPtr h,out bool loose,out bool meter){
        var s=new StringBuilder(64);
        GetWindowText(h,s,s.Capacity);
        loose=s.ToString()=="VesperfoldIcons";
        meter=s.ToString()=="VesperfoldMonitor";
        return meter || loose || (s.ToString().StartsWith("Vesperfold · ",StringComparison.Ordinal) && s.ToString()!="Vesperfold · 拖放整理");
    }
    static bool Visible(IntPtr h){
        int cloaked;
        return IsWindowVisible(h) && !IsIconic(h) && (DwmGetWindowAttribute(h,14,out cloaked,4)!=0 || cloaked==0);
    }
    static bool IsInside(List<Rect> frames,Point p){
        foreach(Rect r in frames) if(r.Contains(p)) return true;
        return false;
    }
    public static string[] Run(int step,int targetPid){
        var previous=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try {
            var report=new List<string>();
            if(previous==IntPtr.Zero)report.Add("未切换到物理像素坐标，缩放可能影响结果。");
            var app=new HashSet<int>();
            var papers=new HashSet<int>();
            bool tb=false;
            foreach(var process in Process.GetProcesses())using(process){
                try {
                    string name=process.ProcessName.ToLowerInvariant();
                    if(name.StartsWith("vesperfold.runtimecheck.")||name.StartsWith("vesperfold.uicheck.")||name.StartsWith("vesperfold.rendercheck.")||name.StartsWith("vesperfold.themecheck."))continue;
                    if(name.StartsWith("vesperfold")){
                        if(targetPid!=0&&process.Id!=targetPid)continue;
                        app.Add(process.Id);
                    }
                    else if(name.StartsWith("wallpaper"))papers.Add(process.Id);
                    else if(name=="translucenttb")tb=true;
                    else if(name!="desktopmgr")continue;
                    report.Add(name+" PID="+process.Id);
                }catch(InvalidOperationException){}
            }
            if(!tb)report.Add("未检测到 TranslucentTB 进程");
            var frames=new List<Rect>();
            var groups=new List<Rect>();
            var monitors=new Dictionary<IntPtr,Rect>();
            int n=0,expected=0,visiblePaper=0,looseCount=0,looseVisible=0,meters=0,meterVisible=0;
            Callback inspect=(h,_)=>{
                int id=Pid(h);
                if(!papers.Contains(id)||!Visible(h))return true;
                Rect r;
                if(GetWindowRect(h,out r)&&r.r>r.l&&r.b>r.t){
                    report.Add("壁纸进程可见窗口 #"+h+" "+ClassName(h)+" "+r);
                    visiblePaper++;
                }
                return true;
            };
            EnumWindows((h,_)=>{
                inspect(h,IntPtr.Zero);
                if(papers.Count>0)EnumChildWindows(h,inspect,IntPtr.Zero);
                bool loose,meter;
                if(!app.Contains(Pid(h))||!IsFrame(h,out loose,out meter))return true;
                Rect rect;
                bool shown=GetWindowRect(h,out rect)&&Visible(h)&&rect.r>rect.l&&rect.b>rect.t;
                int style=GetWindowLongW(h,-20);
                bool layered=(style&0x80000)!=0,tool=(style&0x80)!=0,top=(style&8)!=0;
                bool noActivate=(style&0x08000000)!=0;
                if(loose)looseCount++;else if(meter)meters++;else n++;
                report.Add(String.Format("{0} #{1} {2}  显示={3}  EXSTYLE=0x{4:X8}  Layered={5}  ToolWindow={6}  Topmost={7}  NoActivate={8}",loose?"左侧桌面图标":meter?"监控":"框",h,rect,shown,style,layered,tool,top,noActivate));
                if(shown){
                    frames.Add(rect);
                    if(meter){
                        meterVisible++;monitors.Add(h,rect);
                        report.Add("监控整窗鼠标穿透="+((style&0x20)!=0));
                    }else{groups.Add(rect);if(loose)looseVisible++;}
                    if(layered&&tool&&!top&&noActivate)expected++;
                }
                return true;
            },IntPtr.Zero);
            if(visiblePaper==0)report.Add("未发现壁纸进程的可见窗口。");
            int w=GetSystemMetrics(0),height=GetSystemMetrics(1);
            report.Add("主屏 "+w+"×"+height+"，整理框可见 "+(frames.Count-looseVisible-meterVisible)+"/"+n+"，左侧图标窗口可见 "+looseVisible+"/"+looseCount+"，系统监控可见 "+meterVisible+"/"+meters+"，具备分层、工具窗口、非置顶和不激活样式 "+expected+"/"+frames.Count+"。");
            if(frames.Count==0){
                report.Add("未发现可见整理框。跳过命中验证，此次不能作为通过结果。");
                return report.ToArray();
            }
            int outside=0,blocked=0,inside=0,seen=0;
            var outsideHits=new Dictionary<IntPtr,int>();
            for(int y=step/4;y<height;y+=step)for(int x=step/4;x<w;x+=step){
                Point p=new Point{x=x,y=y};
                IntPtr h=WindowFromPoint(p);
                bool hit=app.Contains(Pid(h));
                if(IsInside(frames,p)){inside++;if(hit)seen++;}
                else {
                    outside++;
                    if(hit)blocked++;
                    int count;outsideHits.TryGetValue(h,out count);
                    outsideHits[h]=count+1;
                }
            }
            foreach(var hit in outsideHits.Keys){
                if(ClassName(hit)=="LockScreenBackstopFrame"){
                    report.Add("当前锁屏遮挡桌面，跳过壁纸输入判断。框的数量、坐标和窗口样式仍可检查。");
                    return report.ToArray();
                }
            }
            foreach(var region in monitors){
                int checks=0,hits=0;
                Rect b=region.Value;
                for(int x=b.l+19;x<b.r-19;x+=12){
                    Point p=new Point{x=x,y=b.t+17};
                    if(p.x<0||p.y<0||p.x>=w||p.y>=height||IsInside(groups,p))continue;
                    checks++;if(WindowFromPoint(p)==region.Key)hits++;
                }
                report.Add("监控标题独立采样 "+hits+"/"+checks+" 点命中监控本身，遮挡窗口会影响结果。");
            }
            report.Add(String.Format("主屏每 {0} 像素采样，框外命中 Vesperfold {1}/{2}，框内命中 Vesperfold {3}/{4}。",step,blocked,outside,seen,inside));
            if(inside>0&&seen==0)report.Add("未命中任何整理框，桌面可能被遮挡。请在桌面可见时核对。");
            foreach(var pair in outsideHits)report.Add("框外 "+pair.Value+" 点  PID="+Pid(pair.Key)+"  "+ClassName(pair.Key));
            var center=new Point{x=w/2,y=height/2};
            IntPtr owner=WindowFromPoint(center);
            report.Add(String.Format("屏幕中心 ({0},{1}) 位于框{2}，当前命中 PID={3} {4}，属于 Vesperfold={5}",center.x,center.y,IsInside(frames,center)?"内":"外",Pid(owner),ClassName(owner),app.Contains(Pid(owner))));
            report.Add("只检查主屏窗口矩形和采样点归属，左侧桌面图标窗口及圆角按矩形纳入框内。前台应用可能遮住桌面。窗口样式不能证明实际透明度，未测试壁纸点击动画或任务栏视觉。");
            return report.ToArray();
        }finally{
            if(previous!=IntPtr.Zero)SetThreadDpiAwarenessContext(previous);
        }
    }
}
"@
}
[VesperfoldProbe32]::Run($Step,$ProcessId)
