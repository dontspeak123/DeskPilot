using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Diagnostics;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DeskPilot
{
public partial class Preferences
{
    public List<string> Keep = new List<string>(), Games = new List<string>(), Blocked = new List<string>(),
                        Restore = new List<string>(), Apps = new List<string>();
    public Dictionary<string, string> Rules = new Dictionary<string, string>();
    public bool Auto = false, Advanced = false;
    public int Minutes = 30, Areas = 32, Threshold = 0;
    public static string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskPilot-RC");
    static string FileName
    {
        get {
            return Path.Combine(Dir, "settings.json");
        }
    }
    public static Preferences Load()
    {
        if (!File.Exists(FileName))
            return new Preferences();
        var p = new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(FileName));
        if (p == null || p.Apps == null || p.ServerLabels == null || p.Custom == null || p.Folders == null ||
            p.Hidden == null || p.McpFiles == null || p.Aliases == null || p.Rules == null ||
            p.Keep == null || p.Games == null || p.Blocked == null || p.Restore == null ||
            p.Custom.Any(x => x == null || !Discovery.Local(x.Path)) || p.Minutes < 1 || p.Minutes > 1440 ||
            p.Areas < 0 || p.Areas > 127 || (p.Areas & 48) == 48 || p.Threshold < 0 || p.Threshold > 90)
            throw new InvalidDataException("配置无效，请检查 " + FileName);
        return p;
    }
    public static Preferences Recover()
    {
        if (File.Exists(FileName))
            File.Move(FileName, FileName + "." + Guid.NewGuid().ToString("N") + ".bak");
        return new Preferences();
    }
    public void Save()
    {
        Directory.CreateDirectory(Dir);
        string tmp = FileName + ".tmp";
        File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this));
        if (File.Exists(FileName))
            File.Replace(tmp, FileName, null);
        else
            File.Move(tmp, FileName);
    }
}
public class AppRow
{
    public string Path, Name;
    public string Kind, Source, State;
    public long Private;
    public long Bytes;
    public bool Visible, Startup;
    public List<int> Pids = new List<int>();
}
public partial class Engine
{
    public Preferences Config;
    public Game Active;
    HashSet<string> guarded = new HashSet<string>();
    DateTime since;
    public int Hits;
    static int session = Process.GetCurrentProcess().SessionId;
    static string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    static string exe = Application.ExecutablePath;
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static HashSet<string> reserved =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "explorer",
                                                                "cmd",
                                                                "powershell",
                                                                "pwsh",
                                                                "python",
                                                                "pythonw",
                                                                "node",
                                                                "java",
                                                                "javaw",
                                                                "bash",
                                                                "wscript",
                                                                "cscript",
                                                                "msedgewebview2",
                                                                "conhost",
                                                                "steam",
                                                                "steamwebhelper",
                                                                "epicgameslauncher",
                                                                "epicwebhelper",
                                                                "fevergameslauncher",
                                                                "securityhealthsystray",
                                                                "msmpeng",
                                                                "taskmgr",
                                                                "deskpilot",
                                                                "runtimebroker",
                                                                "applicationframehost",
                                                                "dllhost",
                                                                "windowsTerminal",
                                                                "openconsole",
                                                                "searchhost",
                                                                "shellexperiencehost",
                                                                "startmenuexperiencehost",
                                                                "winlogon",
                                                                "dwm" };
    public static string Key(string p)
    {
        return Path.GetFullPath(p).ToLowerInvariant();
    }
    public static bool Eligible(string p)
    {
        if (!Discovery.Local(p) || !p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(p))
            return false;
        return !Discovery.Inside(p, windows) && !String.Equals(p, exe, StringComparison.OrdinalIgnoreCase) &&
               !reserved.Contains(Path.GetFileNameWithoutExtension(p)) &&
               !System.Text.RegularExpressions.Regex.IsMatch(
                   p, @"(?i)\\(Windows Defender|Windows " +
                          @"Security|AntiCheat|Huorong|EasyAntiCheat|BattlEye)\\|(?:service|crashhandler|" +
                          @"updater|unins\d*)\.exe$");
    }
    public Engine(Preferences p)
    {
        Config = p;
    }
    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr h);
    [DllImport("psapi.dll", SetLastError = true)]
    static extern bool EmptyWorkingSet(IntPtr process);
    [DllImport("kernel32.dll")]
    static extern IntPtr OpenProcess(int flags, bool inherit, int pid);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);
    [StructLayout(LayoutKind.Sequential)]
    public class Status
    {
        public int length = 64, percent;
        public ulong total, available, swap, freeSwap, virtualTotal, virtualFree, extra;
    }
    [DllImport("kernel32.dll")]
    static extern bool GlobalMemoryStatusEx([In, Out] Status s);
    public static Status Memory()
    {
        var s = new Status();
        if (!GlobalMemoryStatusEx(s))
            throw new InvalidOperationException("无法获取内存状态");
        return s;
    }
    static string RunName(string p)
    {
        using (var hash = System.Security.Cryptography.SHA256.Create()) return "DeskPilotRC." +
            BitConverter.ToString(hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(Key(p))), 0, 10)
                .Replace("-", "");
    }
    public static void SetStartup(string p, bool enabled)
    {
        if (enabled && !Eligible(p))
            throw new InvalidOperationException("无效的程序路径");
        using (var key = Registry.CurrentUser.CreateSubKey(Run))
        {
            if (enabled)
                key.SetValue(RunName(p), "\"" + p + "\"");
            else
                key.DeleteValue(RunName(p), false);
        }
    }
    [DllImport("advapi32.dll")]
    static extern bool OpenProcessToken(IntPtr h, int rights, out IntPtr token);
    static readonly System.Security.Principal.SecurityIdentifier currentUser =
        System.Security.Principal.WindowsIdentity.GetCurrent().User;
    static bool SameUser(Process p)
    {
        IntPtr token;
        var h = OpenProcess(0x1000, false, p.Id);
        if (h == IntPtr.Zero)
            return false;
        try
        {
            if (!OpenProcessToken(h, 8, out token))
                return false;
            try
            {
                using (var identity = new System.Security.Principal.WindowsIdentity(
                           token)) return currentUser.Equals(identity.User);
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(h);
        }
    }
    public static string ProcessPath(Process p)
    {
        if (p.SessionId != session)
            return "";
        return Key(p.MainModule.FileName);
    }
    public Dictionary<string, AppRow> Scan()
    {
        var rows = new Dictionary<string, AppRow>();
        var entries = new Dictionary<string, Entry>(Catalog.Items);
        foreach (var entry in Config.Custom)
            entries[entry.Path] = entry;
        foreach (var p in Config.Apps.Concat(Config.Restore)
                     .Concat(Config.Rules.Keys)
                     .Concat(Config.Blocked)
                     .Distinct())
            if (!entries.ContainsKey(p) && Discovery.Local(p))
                entries[p] = Get(p);
        foreach (var item in entries.Values)
            if (!Config.Hidden.Contains(item.Path) && (Config.Advanced || item.Kind != "MCP"))
                rows[item.Path] = new AppRow { Path = item.Path, Name = item.Name };
        bool remember = false;
        // Add running tray programs registered in the user or machine Run list.
        var loginApps = new HashSet<string>();
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using (var k = hive.OpenSubKey(Run))
                {
                    if (k == null)
                        continue;
                    foreach (var id in k.GetValueNames())
                    {
                        string command = Discovery.Clean(k.GetValue(id));
                        var m = System.Text.RegularExpressions.Regex.Match(
                            command, @"^(?:""([^""]+\.exe)""|([^\s""]+\.exe))(?:\s|$)",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        if (m.Success)
                        {
                            string path = m.Groups[1].Value + m.Groups[2].Value;
                            if (Discovery.Local(path))
                                loginApps.Add(Key(path));
                        }
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        foreach (var path in loginApps)
            if (Eligible(path) && !entries.ContainsKey(path) && !Config.Hidden.Contains(path))
            {
                var e = new Entry { Path = path, Name = Entry.Title(path), Kind = "软件", Source = "登录项" };
                entries[path] = e;
                rows[path] = new AppRow { Path = path, Name = e.Name };
            }
        var snapshot = Process.GetProcesses();
        foreach (var p in snapshot)
            try
            {
                if (p.SessionId != session || p.MainWindowHandle == IntPtr.Zero ||
                    reserved.Contains(p.ProcessName))
                    continue;
                string path = ProcessPath(p);
                if (Eligible(path) && !rows.ContainsKey(path) && !entries.ContainsKey(path) &&
                    !Config.Hidden.Contains(path))
                    rows[path] = new AppRow { Path = path, Name = p.ProcessName };
            }
            catch (Exception)
            {
            }
        foreach (var p in snapshot)
            using (p)
            try
            {
                if (p.SessionId != session || reserved.Contains(p.ProcessName))
                    continue;
                string path = ProcessPath(p);
                AppRow row;
                if (!rows.TryGetValue(path, out row))
                    continue;
                if ((entries.ContainsKey(path) && entries[path].Managed) || !SameUser(p))
                    continue;
                row.Private += p.PrivateMemorySize64;
                row.Bytes += p.WorkingSet64;
                row.Pids.Add(p.Id);
                if (p.MainWindowHandle != IntPtr.Zero && !IsIconic(p.MainWindowHandle))
                    row.Visible = true;
            }
            catch (Exception)
            {
            }
        foreach (var a in rows.Values)
        {
            Entry item;
            bool known = entries.TryGetValue(a.Path, out item);
            a.Kind = known ? item.Kind : "软件";
            a.Source = known ? item.Source : "运行窗口";
            if (!known || item.Source == "历史")
                a.Name = Entry.Title(a.Path);
            if (known && item.Managed && Owned(a.Path))
            {
                var child = owned[a.Path];
                try
                {
                    a.Pids.Add(child.Id);
                    a.Bytes = child.WorkingSet64;
                    a.Private = child.PrivateMemorySize64;
                }
                catch (Exception)
                {
                }
            }
            a.State = !File.Exists(a.Path)    ? "路径失效"
                      : a.Pids.Count > 0      ? "运行中"
                      : known && item.Managed ? (External.Contains(a.Path) ? "外部 · 快照" : "未托管")
                                              : "未运行";
            if (a.Kind == "MCP" && File.Exists(a.Path))
                a.State = ServiceState(a.Path);
            if (a.Pids.Count > 0 && !Config.Hidden.Contains(a.Path) && !Config.Apps.Contains(a.Path) &&
                (!known || !item.Managed))
            {
                Config.Apps.Add(a.Path);
                remember = true;
            }
        }
        if (remember)
            try
            {
                Config.Save();
            }
            catch (Exception e)
            {
                Notice = "历史保存失败 " + e.Message;
            }
        using (var k = Registry.CurrentUser.OpenSubKey(Run)) if (k != null) foreach (var r in rows.Values)
            r.Startup = k.GetValue(RunName(r.Path)) != null;
        return rows;
    }
    public static bool Running(string path)
    {
        bool found = false;
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
            using (p)
            try
            {
                if (Matches(p, path))
                    found = true;
            }
            catch (Exception)
            {
            }
        return found;
    }
    public static void Start(string p)
    {
        if (!Eligible(p))
            throw new InvalidOperationException("程序路径已失效");
        if (!Running(p))
            Process.Start(new ProcessStartInfo(p) { WorkingDirectory = Path.GetDirectoryName(p),
                                                    UseShellExecute = true });
    }
    static bool Matches(Process p, string path)
    {
        try
        {
            return !p.HasExited && ProcessPath(p) == path && SameUser(p);
        }
        catch (Exception)
        {
            return false;
        }
    }
    public static int Close(string path, bool force)
    {
        if (!Eligible(path))
            return 0;
        int count = 0;
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
            using (p)
            try
            {
                if (!Matches(p, path))
                    continue;
                if (force)
                {
                    p.Kill();
                    count++;
                }
                else if (p.CloseMainWindow())
                    count++;
            }
            catch (Exception)
            {
            }
        return count;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct IoData
    {
        public ulong reads, writes, other, readBytes, writeBytes, otherBytes;
    }
    [DllImport("kernel32.dll")]
    static extern bool GetProcessIoCounters(IntPtr handle, out IoData data);
    static ulong Transfer(Process p)
    {
        IoData data;
        var h = OpenProcess(0x1000, false, p.Id);
        if (h == IntPtr.Zero)
            throw new UnauthorizedAccessException();
        try
        {
            if (!GetProcessIoCounters(h, out data))
                throw new UnauthorizedAccessException();
            return data.readBytes + data.writeBytes;
        }
        finally
        {
            CloseHandle(h);
        }
    }
    public int BusySkipped, TrimErrors;
    public int Trim(HashSet<string> targets, bool pressureOnly = false, bool includeMcp = false)
    {
        BusySkipped = TrimErrors = 0;
        int count = 0;
        var watched = new Dictionary<int, Tuple<AppRow, TimeSpan, DateTime, ulong>>();
        foreach (var app in Scan().Values)
        {
            if (app.Visible || !targets.Contains(app.Path) || Config.Keep.Contains(app.Path) ||
                app.Bytes < 24 * 1024 * 1024 || app.Kind == "脚本")
                continue;
            if (pressureOnly && app.Kind != "MCP")
                continue;
            if (app.Kind == "MCP" && (!(pressureOnly || includeMcp) || !Config.Advanced ||
                                      !Config.McpPressure || !Owned(app.Path)))
                continue;
            foreach (var id in app.Pids)
                try
                {
                    using (var p = Process.GetProcessById(id)) watched[id] =
                        Tuple.Create(app, p.TotalProcessorTime, p.StartTime, Transfer(p));
                }
                catch (Exception)
                {
                    TrimErrors++;
                }
        }
        if (watched.Count > 0)
            System.Threading.Thread.Sleep(260);
        foreach (var w in watched)
            try
            {
                using (var p = Process.GetProcessById(w.Key))
                {
                    var a = w.Value.Item1;
                    if (p.StartTime != w.Value.Item3 || Transfer(p) > w.Value.Item4 ||
                        p.TotalProcessorTime - w.Value.Item2 > TimeSpan.FromMilliseconds(12) ||
                        (p.MainWindowHandle != IntPtr.Zero && !IsIconic(p.MainWindowHandle)))
                    {
                        BusySkipped++;
                        continue;
                    }
                    IntPtr h = OpenProcess(0x1100, false, p.Id);
                    if (h == IntPtr.Zero)
                    {
                        TrimErrors++;
                        continue;
                    }
                    try
                    {
                        bool ok =
                            a.Kind == "MCP" ? Owned(a.Path) && owned[a.Path].Id == p.Id : Matches(p, a.Path);
                        if (ok && p.StartTime == w.Value.Item3 && EmptyWorkingSet(h))
                            count++;
                        else
                            TrimErrors++;
                    }
                    finally
                    {
                        CloseHandle(h);
                    }
                }
            }
            catch (Exception)
            {
                TrimErrors++;
            }
        return count;
    }
    public List<string> Preview(Game game)
    {
        return PreviewRows(game, Scan());
    }
    List<string> PreviewRows(Game game, Dictionary<string, AppRow> rows)
    {
        var preview = new List<string>();
        foreach (var item in Config.Rules)
        {
            string path = item.Key;
            AppRow a;
            rows.TryGetValue(path, out a);
            bool running = a != null && a.Pids.Count > 0;
            string label =
                (!Eligible(path) || Get(path).Managed || Config.Blocked.Contains(path) || InGame(game, path))
                    ? "跳过"
                : item.Value == "block"            ? (running ? "退出并拦截" : "仅拦截")
                : item.Value == "allow" && running ? "仅退出"
                                                   : "保留";
            preview.Add(label + "  ·  " + (a == null ? Path.GetFileNameWithoutExtension(path) : a.Name) +
                        "  " + path +
                        (running ? "  PID " + String.Join(",", a.Pids.OrderBy(id => id)) : ""));
        }
        return preview;
    }
    static bool InGame(Game game, string p)
    {
        return game != null &&
               (Discovery.Local(game.Target) ? Key(game.Target) == p : Discovery.Inside(p, game.Folder));
    }
    readonly Dictionary<string, List<Tuple<int, DateTime>>> initial =
        new Dictionary<string, List<Tuple<int, DateTime>>>();
    public bool GameFile(string p)
    {
        return Active != null && (Discovery.Local(Active.Target) ? Key(Active.Target) == p
                                                                 : Discovery.Inside(p, Active.Folder));
    }
    public void Begin(Game game, List<string> confirmed = null)
    {
        if (game == null || game.Target == null ||
            (game.Target != "" && !Eligible(game.Target) &&
             !System.Text.RegularExpressions.Regex.IsMatch(
                 game.Target, @"^(steam://rungameid/[0-9]+|fevergames://mygame/" +
                                  @"\?gameId=[0-9]+|com.epicgames.launcher://apps/[^\s]+)$")))
            throw new InvalidOperationException("游戏入口失效，未关闭任何程序");
        if (game.Target != "" && !Discovery.Local(game.Target) &&
            (!Discovery.Local(game.Folder) || !Directory.Exists(game.Folder)))
            throw new InvalidOperationException("游戏目录不可用");
        if (Active != null || Config.Restore.Count > 0)
            throw new InvalidOperationException("请先处理上次的恢复清单。");
        var rows = Scan();
        if (confirmed != null && !confirmed.SequenceEqual(PreviewRows(game, rows)))
            throw new InvalidOperationException("运行状态已变化，请重新预览");
        initial.Clear();
        Active = game;
        Hits = 0;
        guarded.Clear();
        var close = new List<string>();
        foreach (var r in Config.Rules)
        {
            if (!Eligible(r.Key) || Get(r.Key).Managed || GameFile(r.Key) || Config.Blocked.Contains(r.Key))
                continue;
            if (r.Value == "block")
                guarded.Add(r.Key);
            if ((r.Value == "allow" || r.Value == "block") && rows.ContainsKey(r.Key) &&
                rows[r.Key].Pids.Count > 0)
            {
                var ids = new List<Tuple<int, DateTime>>();
                foreach (var id in rows[r.Key].Pids)
                    try
                    {
                        using (var p = Process.GetProcessById(id)) if (Matches(p, r.Key))
                            ids.Add(Tuple.Create(id, p.StartTime));
                    }
                    catch (Exception)
                    {
                    }
                if (ids.Count > 0)
                {
                    initial[r.Key] = ids;
                    close.Add(r.Key);
                }
            }
        }
        Config.Restore = close;
        try
        {
            Config.Save();
        }
        catch
        {
            Active = null;
            guarded.Clear();
            throw;
        }
        since = DateTime.MaxValue;
        CloseInitial(false);
    }
    void CloseInitial(bool force)
    {
        foreach (var pair in initial)
            foreach (var id in pair.Value)
                try
                {
                    using (var p = Process.GetProcessById(id.Item1))
                    {
                        if (p.StartTime != id.Item2 || !Matches(p, pair.Key))
                            continue;
                        if (force)
                            p.Kill();
                        else
                            p.CloseMainWindow();
                    }
                }
                catch (ArgumentException)
                {
                }
                catch (Exception e)
                {
                    Config.Log("游戏退出失败 " + e.GetType().Name);
                }
    }
    public void Launch(bool reclaim = true)
    {
        if (Active == null)
            return;
        CloseInitial(true);
        // Reclaim remaining idle background pages. A game keep rule is also a trim exclusion.
        var background = new HashSet<string>(
            Scan()
                .Values.Where(x => !x.Visible && !GameFile(x.Path) && !Config.Rules.ContainsKey(x.Path))
                .Select(x => x.Path));
        if (reclaim && background.Count > 0)
            Trim(background);
        since = DateTime.Now;
        if (Active.Target != "")
            Process.Start(new ProcessStartInfo(Active.Target) { UseShellExecute = true });
    }
    public void Guard()
    {
        foreach (string p in Config.Blocked.Concat(Active == null ? new string[0] : guarded.ToArray())
                     .Distinct())
        {
            if (!GameFile(p) && !Get(p).Managed)
                Hits += Close(p, true);
        }
    }
    public List<Process> End(Func<string[], bool> confirmPlatform = null)
    {
        var found = new List<Process>();
        if (Active == null)
            return found;
        guarded.Clear();
        foreach (Process p in Process.GetProcesses())
        {
            try
            {
                if (p.SessionId == session && p.StartTime >= since && p.MainWindowHandle != IntPtr.Zero &&
                    GameFile(ProcessPath(p)) && Eligible(ProcessPath(p)) && SameUser(p))
                {
                    found.Add(p);
                    continue;
                }
            }
            catch (Exception)
            {
            }
            p.Dispose();
        }
        bool platform = !Discovery.Local(Active.Target);
        Active = null;
        if (found.Count != 0 && platform)
        {
            try
            {
                if (confirmPlatform == null ||
                    !confirmPlatform(found.Select(p => ProcessPath(p) + "  PID " + p.Id).ToArray()))
                {
                    foreach (var p in found)
                        p.Dispose();
                    return new List<Process>();
                }
            }
            catch
            {
                foreach (var p in found)
                    p.Dispose();
                throw;
            }
        }
        foreach (var p in found)
            try
            {
                p.CloseMainWindow();
            }
            catch (Exception)
            {
            }
        return found;
    }
    public void Restore(HashSet<string> scope = null)
    {
        if (Active != null)
            return;
        foreach (string path in Config.Restore.ToArray())
        {
            if ((scope != null && !scope.Contains(path)) || Config.Blocked.Contains(path))
                continue;
            try
            {
                OpenEntry(path);
            }
            catch (Exception ex)
            {
                Config.Log("恢复失败 " + Path.GetFileName(path) + " " + ex.GetType().Name);
            }
        }
    }
    public void Verify()
    {
        Config.Restore.RemoveAll(Running);
        Config.Save();
    }
}
}
