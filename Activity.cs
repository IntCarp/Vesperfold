using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml;

// UI-thread state. Windows Recent is read on demand by a separate STA.
internal static class Activity
{
    sealed class Entry
    {
        public int Count;
        public bool Pin;
        public long Used, Hidden;
    }
    static readonly StringComparer Same = StringComparer.OrdinalIgnoreCase;
    static readonly Dictionary<string,Entry> Frequent = new Dictionary<string,Entry>(Same);
    static readonly Dictionary<string,Entry> Recent = new Dictionary<string,Entry>(Same);
    static Dictionary<string,long> windows = new Dictionary<string,long>(Same);
    static readonly HashSet<string> Documents = new HashSet<string>(
        ".pdf .doc .docx .docm .ppt .pptx .pptm .pps .ppsx .xls .xlsx .xlsm .xlsb .odt .ods .odp .txt .log .rtf .md .markdown .csv .tsv .wps .epub .et .dps .xps .oxps .ofd .one .xmind .vsd .vsdx .pages .numbers .key .json".Split(' '), Same);
    static readonly HashSet<string> Launchers = new HashSet<string>(
        ".exe .lnk .url .appref-ms .bat .cmd .msi .com .msc .cpl .ps1".Split(' '), Same);
    static XmlDocument xml;
    static bool freqLoaded, recentLoaded, testing, scanning, unreadable;
    static volatile int revision;
    static string signature;
    static long cleared;
    static FileSystemWatcher watcher;
    static DateTime retryWatcher;
    static bool needsScan=true, stopped;
    public static event Action RecentChanged;
    public static string LastError { get; private set; }

    static bool Enabled(bool recent)
    {
        return Desk.Data != null && Desk.Data.Boxes.Any(b => recent ? b.Recent : b.Frequent);
    }
    static bool Active(Box b)
    {
        return b != null && (b.Frequent || b.Recent) && Enabled(b.Recent);
    }
    static bool Local(string p)
    {
        return Desk.Local(p) && !Desk.Special(p) && p.IndexOf(':', 2) < 0;
    }

    // Reject UNC, mapped drives, junctions and cloud placeholders before opening
    // any shortcut. Test fixtures are purely in-memory and never stat their paths.
    static bool Safe(string path, out bool folder)
    {
        folder = false;
        if (!Local(path)) return false;
        if (Desk.Testing) { folder = !Path.HasExtension(path); return true; }
        try
        {
            string full = Path.GetFullPath(path);
            string current = Path.GetPathRoot(full);
            var type = new DriveInfo(current).DriveType;
            if (type != DriveType.Fixed && type != DriveType.Ram && type != DriveType.Removable) return false;
            FileAttributes attrs = FileAttributes.Directory;
            foreach (string part in full.Substring(current.Length).Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, part);
                attrs = File.GetAttributes(current);
                if ((attrs & (FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Device)) != 0) return false;
            }
            folder = (attrs & FileAttributes.Directory) != 0;
            return true;
        }
        catch (Exception) { return false; }
    }

    static string Storage
    {
        get
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolderOption.DoNotVerify), "Vesperfold");
            bool dir;
            if (!Safe(Path.GetDirectoryName(folder), out dir) || !dir) throw new IOException();
            Directory.CreateDirectory(folder);
            if (!Safe(folder, out dir) || !dir) throw new IOException();
            return Path.Combine(folder, "activity.xml");
        }
    }
    static long Number(XmlElement element, string field)
    {
        long value;
        return Int64.TryParse(element.GetAttribute(field), out value) && value >= 0 && value <= DateTime.MaxValue.Ticks ? value : 0;
    }
    static void Ensure(bool recent)
    {
        if (testing != Desk.Testing)
        {
            Pause(true);
            testing = Desk.Testing;
            windows.Clear(); Frequent.Clear(); Recent.Clear();
            freqLoaded = recentLoaded = scanning = unreadable = false;
            xml = null; cleared = 0; LastError = null;
        }
        if (recent ? recentLoaded : freqLoaded) return;
        if (xml == null)
        {
            xml = new XmlDocument { XmlResolver = null };
            try
            {
                if (!testing)
                {
                    string file = Storage;
                    if (File.Exists(file))
                    {
                        bool folder;
                        if (!Safe(file,out folder) || folder) throw new IOException();
                        using (var r = XmlReader.Create(file, new XmlReaderSettings {
                            XmlResolver=null, DtdProcessing=DtdProcessing.Prohibit, MaxCharactersInDocument=8388608 }))
                            xml.Load(r);
                        if (xml.DocumentElement.Name != "Activity") throw new InvalidDataException();
                    }
                }
            }
            catch (Exception)
            {
                xml.RemoveAll();
                unreadable = true;
                LastError = "无法读取本地使用记录，已保留原文件。请检查 activity.xml 后重新启动 Vesperfold。";
            }
            if (xml.DocumentElement == null) xml.AppendChild(xml.CreateElement("Activity"));
        }
        if (recent) recentLoaded = true; else freqLoaded = true;
        var section = xml.DocumentElement[recent ? "Recent" : "Frequent"];
        if (section == null) return;
        if (recent) cleared = Number(section, "Cleared");
        var pool = recent ? Recent : Frequent;
        foreach (XmlElement e in section.SelectNodes("Item"))
        {
            string p = e.GetAttribute("Path");
            if (!Local(p)) continue;
            pool[p] = new Entry { Count=(int)Math.Min(Int32.MaxValue, Number(e,"Count")),
                Used=Number(e,"Used"), Hidden=Number(e,"Hidden"), Pin=e.GetAttribute("Pin")=="1" };
        }
    }
    static bool Save(bool recent, bool reset = false, long cutoff = 0)
    {
        if (unreadable) return false;
        var pool = recent ? Recent : Frequent;
        // Preserve pinned items and individual exclusions. Bound the normal history.
        if (!reset)
            foreach (var p in pool.Where(k => !k.Value.Pin && k.Value.Hidden == 0)
                .OrderByDescending(k => k.Value.Used).Skip(recent ? 256 : 512).Select(k => k.Key).ToArray()) pool.Remove(p);
        if (testing) return true;
        string tmp = null;
        try
        {
            // Only commit a cleared list after the file replacement succeeds.
            // Ordinary updates stay staged for the next write if a file is busy.
            var staged = reset ? (XmlDocument)xml.CloneNode(true) : xml;
            string name = recent ? "Recent" : "Frequent";
            var section = staged.CreateElement(name);
            if (recent) section.SetAttribute("Cleared", XmlConvert.ToString(reset ? cutoff : cleared));
            if (!reset) foreach (var pair in pool)
            {
                var e = staged.CreateElement("Item");
                e.SetAttribute("Path", pair.Key);
                var v = pair.Value;
                if (v.Used != 0) e.SetAttribute("Used", XmlConvert.ToString(v.Used));
                if (v.Hidden != 0) e.SetAttribute("Hidden", XmlConvert.ToString(v.Hidden));
                if (v.Count != 0) e.SetAttribute("Count", XmlConvert.ToString(v.Count));
                if (v.Pin) e.SetAttribute("Pin", "1");
                section.AppendChild(e);
            }
            var root = staged.DocumentElement;
            if (root[name] != null) root.ReplaceChild(section,root[name]); else root.AppendChild(section);
            string file = Storage;
            tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) staged.Save(f);
            if (File.Exists(file)) {
                bool folder;
                if (!Safe(file,out folder) || folder) throw new IOException();
                File.Replace(tmp, file, null);
            } else File.Move(tmp, file);
            tmp = null;
            xml = staged;
            LastError = null;
            return true;
        }
        catch (Exception) {
            LastError = reset ? "未能清空列表，原记录已保留。请检查写入权限或稍后重试。" :
                "无法保存本地使用记录，请检查写入权限或稍后重试。";
            return false;
        }
        finally { if (tmp != null) try { File.Delete(tmp); } catch (Exception) {} }
    }

    // Scan only the top level of Windows Recent. Never change its files, Jump Lists
    // or system history. Destination names from this scan are not saved to disk.
    static Dictionary<string,long> ReadRecent(string dir,int token, ref string stamp)
    {
        var result = new Dictionary<string,long>(Same);
        try
        {
            if (token != revision) return null;
            bool folder;
            if (!Safe(dir, out folder) || !folder) return result;
            var links = new DirectoryInfo(dir).EnumerateFiles("*.lnk", SearchOption.TopDirectoryOnly)
                .TakeWhile(x => token==revision).OrderByDescending(x => x.LastWriteTimeUtc).Take(256).ToArray();
            if (token != revision) return null;
            string current = String.Join("|",links.Select(s => s.Name + ":" + s.LastWriteTimeUtc.Ticks));
            if (current == stamp) return null;
            foreach (var link in links)
            {
                if (token != revision) return null;
                if ((link.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Device)) != 0) continue;
                string p = ShellIcons.Target(link.FullName);
                if (!Local(p) || !Documents.Contains(Path.GetExtension(p)) || result.ContainsKey(p)) continue;
                if (!Safe(p, out folder) || folder) continue;
                result.Add(p, Math.Min(DateTime.UtcNow.Ticks, link.LastWriteTimeUtc.Ticks));
            }
            stamp = current;
        }
        catch (Exception) { return null; }
        return result;
    }
    static bool Visible()
    {
        if (stopped || Desk.Testing || !Desk.LiveSourcesAllowed || Desk.Data==null) return false;
        foreach (var b in Desk.Data.Boxes)
            if (b.Recent && Desk.LiveSourceVisible(b)) return true;
        return false;
    }
    static void Pause(bool forget)
    {
        if (scanning) { revision++; scanning=false; }
        needsScan=true;
        retryWatcher=DateTime.MinValue;
        var previous=watcher;
        watcher=null;
        if (previous!=null) previous.Dispose();
        if (forget) { signature=null; windows.Clear(); }
    }
    internal static void Shutdown()
    {
        stopped=true;
        Pause(true);
        RecentChanged=null;
    }
    static void Listen()
    {
        FileSystemWatcher next=null;
        try
        {
            string dir=Environment.GetFolderPath(Environment.SpecialFolder.Recent, Environment.SpecialFolderOption.DoNotVerify);
            bool folder;
            if (!Safe(dir,out folder) || !folder) throw new DirectoryNotFoundException();
            next=new FileSystemWatcher(dir,"*.lnk") {
                IncludeSubdirectories=false,
                NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size
            };
            int queued=0;
            // FileSystemWatcher raises several callbacks for a single save.
            // Coalesce them before handing work to the shared desk scheduler.
            FileSystemEventHandler updated=delegate {
                if (Interlocked.Exchange(ref queued,1)!=0) return;
                Desk.Post(delegate {
                    Interlocked.Exchange(ref queued,0);
                    if (watcher!=next) return;
                    if (!Visible()) { Pause(!Enabled(true)); return; }
                    signature=null;
                    if (needsScan) return;
                    needsScan=true;
                    Desk.Soon();
                });
            };
            next.Created+=updated; next.Changed+=updated; next.Deleted+=updated;
            next.Renamed+=(sender,e)=>updated(sender,e);
            next.Error+=delegate {
                Desk.Post(delegate {
                    if (watcher!=next) return;
                    Pause(!Enabled(true));
                    signature=null;
                    if (Visible()) Desk.Soon();
                });
            };
            next.EnableRaisingEvents=true;
            watcher=next;
            needsScan=true;
        }
        catch(Exception)
        {
            if (next!=null) next.Dispose();
            retryWatcher=DateTime.UtcNow.AddSeconds(30);
        }
    }
    public static void Tick()
    {
        if (!Visible())
        {
            if (!stopped && !Desk.Testing) Pause(!Enabled(true));
            return;
        }
        Ensure(true);
        if (watcher==null && DateTime.UtcNow>=retryWatcher) Listen();
        if (watcher==null || scanning || !needsScan) return;
        // Subscribe before reading the initial snapshot so a concurrent file
        // change schedules a follow-up instead of being missed.
        string dir=watcher.Path;
        scanning = true;
        needsScan=false;
        int current = revision;
        string stamp = signature;
        var worker = new Thread(new ThreadStart(delegate {
            var snapshot = ReadRecent(dir,current,ref stamp);
            Desk.Post(delegate {
                if (current != revision) return;
                scanning = false;
                if (!Visible()) { Pause(!Enabled(true)); return; }
                if (needsScan) { Desk.Soon(); return; }
                if (snapshot == null) return;
                signature = stamp;
                if (windows.Count == snapshot.Count && windows.All(x => snapshot.ContainsKey(x.Key) && snapshot[x.Key]==x.Value)) return;
                windows = snapshot;
                var changed = RecentChanged;
                if (changed != null) changed();
            });
        })) { IsBackground = true };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }
    static Entry Fetch(Dictionary<string,Entry> pool, string p)
    {
        Entry entry;
        if (!pool.TryGetValue(p, out entry)) pool[p] = entry = new Entry();
        return entry;
    }
    static long DocumentTime(string p)
    {
        long stamp;
        windows.TryGetValue(p, out stamp);
        Entry item;
        long cutoff = cleared;
        if (Recent.TryGetValue(p, out item))
        {
            stamp = Math.Max(stamp, item.Used);
            cutoff = Math.Max(cutoff,item.Hidden);
        }
        return stamp > cutoff ? stamp : 0;
    }
    public static void Record(string path)
    {
        bool freq = Enabled(false), docs = Enabled(true), folder;
        if ((!freq && !docs) || !Safe(path, out folder)) return;
        string target = path;
        if (!folder && !Desk.Testing && Same.Equals(Path.GetExtension(path),".lnk"))
        {
            string p = ShellIcons.Target(path);
            if (p != null)
            {
                if (!Safe(p, out folder)) return;
                target = p;
            }
        }
        if (!folder && Documents.Contains(Path.GetExtension(target)))
        {
            if (!docs) return;
            Ensure(true);
            var item = Fetch(Recent,target);
            item.Used = Math.Max(DateTime.UtcNow.Ticks, Math.Max(cleared,item.Hidden)+1);
            item.Hidden = 0;
            Save(true);
        }
        else if (freq && (folder || Launchers.Contains(Path.GetExtension(target))))
        {
            Ensure(false);
            var item = Fetch(Frequent,path);
            if (item.Count < Int32.MaxValue) item.Count++;
            item.Used = DateTime.UtcNow.Ticks;
            Save(false);
        }
    }

    public static List<string> Get(Box b)
    {
        if (!Active(b)) return new List<string>();
        Ensure(b.Recent);
        if (b.Frequent)
            return Frequent.OrderByDescending(k => k.Value.Pin).ThenByDescending(k => k.Value.Count)
                .ThenByDescending(k => k.Value.Used).ThenBy(k => k.Key,Same).Select(k => k.Key).ToList();
        return Recent.Keys.Concat(windows.Keys).Distinct(Same).Where(p => DocumentTime(p) > 0)
            .OrderByDescending(DocumentTime).ThenBy(p => p,Same).ToList();
    }
    public static void Exclude(Box b, string path)
    {
        if (!Active(b) || !Local(path)) return;
        Ensure(b.Recent);
        if (b.Recent)
        {
            var e = Fetch(Recent,path);
            e.Hidden = Math.Max(DateTime.UtcNow.Ticks,DocumentTime(path));
            e.Used = 0;
        }
        else Frequent.Remove(path);
        Save(b.Recent);
    }
    public static void Pin(string path, bool pin)
    {
        if (!Enabled(false) || !Local(path)) return;
        Ensure(false);
        Entry e;
        if (!Frequent.TryGetValue(path,out e)){
            if(!pin)return;
            e=Fetch(Frequent,path);e.Used=DateTime.UtcNow.Ticks;
        }
        if(e.Pin==pin)return;
        e.Pin = pin; Save(false);
    }
    public static bool Pinned(string path)
    {
        if (!Enabled(false) || !Local(path)) return false;
        Ensure(false);
        Entry e;
        return Frequent.TryGetValue(path,out e) && e.Pin;
    }
    public static void Clear(Box b)
    {
        TryClear(b);
    }
    public static bool TryClear(Box b)
    {
        if (!Active(b)) return false;
        Ensure(b.Recent);
        long cutoff = DateTime.UtcNow.Ticks;
        if (!Save(b.Recent,true,cutoff)) return false;
        if (b.Recent)
        {
            cleared = cutoff;
            revision++; scanning=false; signature=null; needsScan=false;
            Recent.Clear(); windows.Clear();
        }
        else Frequent.Clear();
        return true;
    }
    public static DateTime LastUsed(string path)
    {
        if (!Local(path)) return DateTime.MinValue;
        long stamp = 0;
        if (Enabled(true)) { Ensure(true); stamp = DocumentTime(path); }
        if (Enabled(false))
        {
            Ensure(false);
            Entry e;
            if (Frequent.TryGetValue(path,out e)) stamp = Math.Max(stamp,e.Used);
        }
        return stamp == 0 ? DateTime.MinValue : new DateTime(stamp,DateTimeKind.Utc).ToLocalTime();
    }
    public static void Renamed(string before, string after)
    {
        if (!Local(before) || (after != null && !Local(after))) return;
        foreach (bool docs in new[]{false,true})
        {
            if (!Enabled(docs)) continue;
            Ensure(docs);
            var pool = docs ? Recent : Frequent;
            string prefix = before.TrimEnd('\\')+"\\";
            var keys = pool.Keys.AsEnumerable();
            if (docs) keys = keys.Concat(windows.Keys);
            bool changed = false;
            foreach (string p in keys.Distinct(Same).Where(s => Same.Equals(s,before) || s.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                string next = after == null ? null : after + p.Substring(before.Length);
                Entry e;
                if (pool.TryGetValue(p,out e))
                {
                    pool.Remove(p);
                    if (next != null) pool[next] = e;
                    changed = true;
                }
                long time;
                if (docs && windows.TryGetValue(p,out time))
                {
                    windows.Remove(p);
                    if (next != null) windows[next] = time;
                }
            }
            if (docs && scanning) { revision++; scanning=false; needsScan=true; }
            if (changed) Save(docs);
        }
    }
}
