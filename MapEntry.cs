using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

// The optional Explorer verb and the local handoff are independent of the
// desktop-background menu. No path is placed in a temporary IPC file.
internal sealed class MapEntry : IDisposable
{
    const string Key = @"Software\Classes\Directory\shell\Vesperfold.MapDirectory";
    const string Caption = "用 Vesperfold 映射到桌面";
    const string OwnerTag = "Vesperfold.MapDirectory.10AD1F7E5E444AE5B065D3D40E46DAC8";
    const int MaxBytes = 32767 * 3;
    static readonly UTF8Encoding Text = new UTF8Encoding(false, true);
    readonly Action<string> receive;
    readonly CancellationTokenSource stopping = new CancellationTokenSource();
    readonly Thread thread;
    volatile bool listening;
    int disposed;
    public bool Listening { get { return listening; } }

    [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientSessionId(SafePipeHandle pipe, out uint session);
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerSessionId(SafePipeHandle pipe, out uint session);
    [DllImport("shell32.dll")] static extern void SHChangeNotify(int code, uint flags, IntPtr first, IntPtr second);

    // Use a local fixed, RAM, or removable drive. Do not follow directory links
    // into network shares or ask the shell to hydrate a cloud-only placeholder.
    static string DirectoryPath(string value)
    {
        if (String.IsNullOrWhiteSpace(value) || value.Length < 3 || value.Length > 32767 ||
            value[1] != ':' || value[2] != '\\' || value.IndexOf(':',2) != -1 ||
            !((value[0] >= 'a' && value[0] <= 'z') || (value[0] >= 'A' && value[0] <= 'Z')) ||
            value.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
        try
        {
            string full = Path.GetFullPath(value);
            string current = Path.GetPathRoot(full);
            var kind = new DriveInfo(current).DriveType;
            if (kind != DriveType.Fixed && kind != DriveType.Removable && kind != DriveType.Ram) return null;
            foreach (string part in full.Substring(current.Length).Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current,part);
                var attrs = File.GetAttributes(current);
                if ((attrs & FileAttributes.Directory) == 0 ||
                    (attrs & (FileAttributes.Offline | FileAttributes.Device | FileAttributes.ReparsePoint)) != 0)
                    return null;
            }
            return Directory.Exists(current) ? current : null;
        }
        catch (Exception) { return null; }
    }
    public static string Parse(string[] args)
    {
        if (args == null || args.Length != 2 ||
            !String.Equals(args[0],"--map",StringComparison.OrdinalIgnoreCase)) return null;
        return DirectoryPath(args[1]);
    }

    sealed class Scope
    {
        public readonly SecurityIdentifier Sid;
        public readonly uint Session;
        public readonly string Name;
        public Scope()
        {
            using (var user = WindowsIdentity.GetCurrent()) Sid = user.User;
            using (var process = Process.GetCurrentProcess()) Session = (uint)process.SessionId;
            Name = "Vesperfold.LocalMap.v1." + Session + "." + Sid.Value;
        }
        public NamedPipeServerStream Listen()
        {
            var acl = new PipeSecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.SetOwner(Sid);
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
                PipeAccessRights.FullControl, AccessControlType.Deny));
            acl.AddAccessRule(new PipeAccessRule(Sid, PipeAccessRights.FullControl, AccessControlType.Allow));
            return new NamedPipeServerStream(Name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous, 4096, 4096, acl);
        }
    }

    // Length prefix plus UTF-8. A single deadline covers all fragments of a path.
    static bool Read(PipeStream pipe, byte[] bytes, Stopwatch time, CancellationToken token)
    {
        int offset = 0;
        while (offset < bytes.Length)
        {
            int left = 1200 - (int)time.ElapsedMilliseconds;
            if (left <= 0) return false;
            Task<int> part = pipe.ReadAsync(bytes, offset, bytes.Length - offset, token);
            if (!part.Wait(left, token) || part.Result == 0) return false;
            offset += part.Result;
        }
        return true;
    }
    public static bool Send(string path)
    {
        string local = DirectoryPath(path);
        if (local == null) return false;
        try
        {
            var scope = new Scope();
            using (var pipe = new NamedPipeClientStream(".", scope.Name, PipeDirection.InOut,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Identification))
            {
                pipe.Connect(600);
                uint session;
                if (!GetNamedPipeServerSessionId(pipe.SafePipeHandle,out session) || session != scope.Session ||
                    !scope.Sid.Equals(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)))) return false;
                byte[] body = Text.GetBytes(local);
                byte[] message = new byte[4 + body.Length];
                Buffer.BlockCopy(BitConverter.GetBytes(body.Length),0,message,0,4);
                Buffer.BlockCopy(body,0,message,4,body.Length);
                if (!pipe.WriteAsync(message,0,message.Length).Wait(800)) return false;
                var ack = new byte[1];
                return Read(pipe,ack,Stopwatch.StartNew(),CancellationToken.None) && ack[0] == 1;
            }
        }
        catch (Exception) { return false; }
    }

    public MapEntry(Action<string> onLocalPath)
    {
        if (onLocalPath == null) throw new ArgumentNullException("onLocalPath");
        receive = onLocalPath;
        NamedPipeServerStream pipe = null;
        try
        {
            var scope = new Scope();
            pipe = scope.Listen();
            var token = stopping.Token;
            thread = new Thread(new ThreadStart(delegate { Serve(scope,pipe,token); })) { IsBackground = true };
            listening = true;
            thread.Start();
        }
        catch (Exception)
        {
            listening = false;
            if (pipe != null) pipe.Dispose();
        }
    }

    void Serve(Scope scope, NamedPipeServerStream server, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                bool accepted = false;
                try
                {
                    server.WaitForConnectionAsync(token).Wait(token);
                    accepted = true;
                    uint session;
                    if (!GetNamedPipeClientSessionId(server.SafePipeHandle,out session) || session != scope.Session) continue;
                    var time = Stopwatch.StartNew();
                    var header = new byte[4];
                    if (!Read(server, header, time, token)) continue;
                    int size = BitConverter.ToInt32(header, 0);
                    if (size <= 0 || size > MaxBytes) continue;
                    byte[] payload = new byte[size];
                    if (!Read(server, payload, time, token)) continue;
                    string path = DirectoryPath(Text.GetString(payload));
                    if (path == null || token.IsCancellationRequested) continue;
                    receive(path); // The caller posts to its dispatcher and confirms the request.
                    server.WriteAsync(new byte[]{1},0,1,token).Wait(300,token);
                }
                catch (Exception) { if (!accepted || token.IsCancellationRequested) break; }
                finally
                {
                    // Closing the instance also cancels a partial or timed-out read.
                    server.Dispose();
                    if (!token.IsCancellationRequested && accepted) server = scope.Listen();
                }
            }
        }
        catch (Exception) { }
        finally { listening = false; server.Dispose(); }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed,1) != 0) return;
        listening = false;
        stopping.Cancel();
        if (thread == null || !thread.IsAlive || (thread != Thread.CurrentThread && thread.Join(120)))
            stopping.Dispose();
    }

    static string Command(string exe) { return "\"" + exe + "\" --map \"%1\""; }
    static bool Owned(RegistryKey verb)
    {
        if (verb == null || !OwnerTag.Equals(verb.GetValue("VesperfoldOwner"))) return false;
        string exe = verb.GetValue("VesperfoldFile") as string;
        if (String.IsNullOrEmpty(exe) || !Caption.Equals(verb.GetValue("MUIVerb")) ||
            !("\"" + exe + "\",0").Equals(verb.GetValue("Icon")) || !"Single".Equals(verb.GetValue("MultiSelectModel")) ||
            verb.ValueCount != 5 || verb.SubKeyCount != 1) return false;
        using (var cmd = verb.OpenSubKey("command",false))
            return cmd != null && cmd.SubKeyCount == 0 && cmd.ValueCount == 1 && Command(exe).Equals(cmd.GetValue(""));
    }
    public static bool Enabled
    {
        get
        {
            try { using (var verb = Registry.CurrentUser.OpenSubKey(Key,false)) return Owned(verb); }
            catch (Exception) { return false; }
        }
    }
    public static void SetEnabled(bool enabled)
    {
        using (var existing = Registry.CurrentUser.OpenSubKey(Key,false))
        {
            if (existing == null && !enabled) return;
            if (existing != null && !Owned(existing))
                throw new InvalidOperationException("同名的文件夹菜单项已被其他程序创建或更改，已保留现有设置。");
        }
        if (enabled)
        {
            string exe = System.Windows.Forms.Application.ExecutablePath;
            using (var verb = Registry.CurrentUser.CreateSubKey(Key))
            {
                verb.SetValue("VesperfoldOwner", OwnerTag);
                verb.SetValue("VesperfoldFile", exe);
                verb.SetValue("MUIVerb", Caption);
                verb.SetValue("Icon", "\"" + exe + "\",0");
                verb.SetValue("MultiSelectModel","Single");
                using (var cmd = verb.CreateSubKey("command")) cmd.SetValue("", Command(exe));
            }
        }
        else
        {
            Registry.CurrentUser.DeleteSubKey(Key + @"\command", false);
            Registry.CurrentUser.DeleteSubKey(Key, false);
        }
        SHChangeNotify(0x08000000, 0x2000, IntPtr.Zero, IntPtr.Zero);
    }
}
