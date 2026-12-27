using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

// Observe the user's actual Windows accent. UISettings is loaded by name so
// the portable .NET Framework build needs no Windows SDK projection assembly.
internal static class SystemAccent
{
    [DllImport("dwmapi.dll")]
    static extern int DwmGetColorizationColor(out uint argb,out bool opaqueBlend);

    static volatile Listener active;
    static string cached;
    public static event Action Changed;

    public static string Current
    {
        get
        {
            var value=Volatile.Read(ref cached);
            if(value!=null)return value;
            value=Read(CreateSettings());
            return Interlocked.CompareExchange(ref cached,value,null)??value;
        }
    }

    static object CreateSettings()
    {
        try
        {
            var type=Type.GetType("Windows.UI.ViewManagement.UISettings, Windows, ContentType=WindowsRuntime",false);
            if(type!=null)return Activator.CreateInstance(type);
        }
        catch(Exception) { }
        return null;
    }

    static string Rgb(byte red,byte green,byte blue)
    {
        return String.Format(CultureInfo.InvariantCulture,"#{0:X2}{1:X2}{2:X2}",red,green,blue);
    }
    static string FromAbgr(uint value)
    {
        return Rgb((byte)(value&255),(byte)((value>>8)&255),(byte)((value>>16)&255));
    }
    static string FromArgb(uint value)
    {
        return "#"+(value&0xffffff).ToString("X6",CultureInfo.InvariantCulture);
    }
    static string Read(object settings)
    {
        if(settings!=null)try
        {
            var method=settings.GetType().GetMethod("GetColorValue");
            var accent=Enum.Parse(method.GetParameters()[0].ParameterType,"Accent");
            var color=method.Invoke(settings,new[]{accent});
            var type=color.GetType();
            return Rgb((byte)type.GetField("R").GetValue(color),
                       (byte)type.GetField("G").GetValue(color),
                       (byte)type.GetField("B").GetValue(color));
        }
        catch(Exception) { }
        // Explorer stores the base color in the fourth RGBA palette slot.
        // DWM's window tint can be considerably darker than this color.
        try
        {
            var palette=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent",
                "AccentPalette",null) as byte[];
            if(palette!=null && palette.Length>=16)return Rgb(palette[12],palette[13],palette[14]);
        }
        catch(Exception) { }
        try
        {
            object tint=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM","AccentColor",null);
            if(tint is int)return FromAbgr(unchecked((uint)(int)tint));
        }
        catch(Exception) { }
        try
        {
            uint argb; bool opaque;
            if(DwmGetColorizationColor(out argb,out opaque)==0)return FromArgb(argb);
        }
        catch(Exception) { }
        return Art.Mint;
    }

    public static void Start()
    {
        var app=Application.Current;
        var ui=app==null?Dispatcher.CurrentDispatcher:app.Dispatcher;
        if(active!=null || ui.HasShutdownStarted)return;
        if(!ui.CheckAccess()){ui.Invoke(new Action(Start));return;}
        var watch=new Listener(ui);
        active=watch;
        watch.Begin();
    }
    public static void Stop()
    {
        var watch=active;
        if(watch==null)return;
        if(!watch.UI.CheckAccess() && !watch.UI.HasShutdownStarted)
        {
            watch.UI.Invoke(new Action(Stop));
            return;
        }
        active=null;
        watch.End();
        Interlocked.Exchange(ref cached,null);
    }

    sealed class Listener
    {
        public readonly Dispatcher UI;
        readonly object settings=CreateSettings();
        MethodInfo remove;
        object token;
        Delegate handler;
        bool listeningToPreferences;
        int queued;

        public Listener(Dispatcher dispatcher){UI=dispatcher;}
        public void Begin()
        {
            if(settings!=null)try
            {
                // WinRT removal expects the token returned by add, not the delegate.
                var evt=settings.GetType().GetEvent("ColorValuesChanged");
                remove=evt.GetRemoveMethod();
                handler=Delegate.CreateDelegate(evt.EventHandlerType,this,
                    typeof(Listener).GetMethod("OnChanged",BindingFlags.Instance|BindingFlags.NonPublic));
                token=evt.GetAddMethod().Invoke(settings,new object[]{handler});
            }
            catch(Exception) { }
            if(token==null)try
            {
                // Earlier Windows builds expose accent updates through the
                // existing Windows preference change broadcast.
                SystemEvents.UserPreferenceChanged+=OnChanged;
                listeningToPreferences=true;
            }
            catch(Exception) { } // Initial read still works without notifications.
            Interlocked.Exchange(ref cached,Read(settings));
        }
        void OnChanged(object sender,object args)
        {
            if(active!=this || UI.HasShutdownStarted || Interlocked.Exchange(ref queued,1)!=0)return;
            // Windows raises ColorValuesChanged on a worker thread.
            try { UI.BeginInvoke(DispatcherPriority.Background,new Action(Refresh)); }
            catch(InvalidOperationException){Interlocked.Exchange(ref queued,0);}
        }
        void Refresh()
        {
            Interlocked.Exchange(ref queued,0);
            if(active!=this || UI.HasShutdownStarted)return;
            var next=Read(settings);
            if(Interlocked.Exchange(ref cached,next)==next)return;
            var changed=Changed;
            if(changed!=null)changed();
        }
        public void End()
        {
            if(listeningToPreferences)
            {
                try { SystemEvents.UserPreferenceChanged-=OnChanged; }
                catch(Exception) { }
                listeningToPreferences=false;
            }
            if(token!=null)try { remove.Invoke(settings,new[]{token}); }
            catch(Exception) { }
            token=null;handler=null;
        }
    }
}
