using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskPilot
{
public class Entry
{
    public string Name = "", Path = "", Args = "", Work = "", Kind = "", Host = "", Source = "", Group = "",
                  Note = "", Service = "";
    public bool Managed
    {
        get {
            return Kind == "脚本" || Kind == "MCP";
        }
    }
    public static bool Script(string p)
    {
        return Regex.IsMatch(p, @"\.(py|ps1|js|vbs|cmd|bat)$", RegexOptions.IgnoreCase);
    }
    public static string Title(string p)
    {
        string stem = System.IO.Path.GetFileNameWithoutExtension(p);
        if (Script(p))
            return stem;
        try
        {
            var v = FileVersionInfo.GetVersionInfo(p);
            string n = v.FileDescription;
            if (!String.IsNullOrWhiteSpace(n) && n.Length < 90 && !n.StartsWith("@"))
                return n.Trim();
        }
        catch (Exception)
        {
        }
        return stem;
    }
    public Entry Checked()
    {
        var e = (Entry)MemberwiseClone();
        if (!Discovery.Local(e.Path) || !File.Exists(e.Path))
            throw new InvalidDataException("文件不存在或不是本地路径");
        e.Path = Engine.Key(e.Path);
        if (Discovery.Inside(e.Path, Environment.GetFolderPath(Environment.SpecialFolder.Windows)))
            throw new InvalidDataException("不支持 Windows 系统目录");
        e.Work = (e.Work ?? "").Trim();
        e.Args = e.Args ?? "";
        e.Host = (e.Host ?? "").Trim();
        if (e.Work != "" && (!Discovery.Local(e.Work) || !Directory.Exists(e.Work)))
            throw new InvalidDataException("工作目录无效");
        if (e.Args.IndexOfAny(new[] { '\0', '\n', '\r' }) >= 0)
            throw new InvalidDataException("参数仅支持单行");
        if (e.Kind == "MCP 配置")
        {
            if ((!e.Path.EndsWith(".json") && !e.Path.EndsWith(".toml")) || e.Host != "" || e.Work != "" ||
                e.Args != "" || String.IsNullOrWhiteSpace(e.Service) || e.Service.Any(Char.IsControl) ||
                e.Service.Length > 160 || String.IsNullOrWhiteSpace(e.Name))
                throw new InvalidDataException(
                    "只读配置需要文件路径、Service 原名及显示名称，不能携带启动字段");
        }
        else if (!String.IsNullOrEmpty(e.Service))
            throw new InvalidDataException("Service 仅用于 MCP 配置");
        else if (e.Kind != "MCP")
            e.Kind = Script(e.Path) ? "脚本" : e.Kind == "便携程序" ? "便携程序" : "软件";
        if (e.Kind != "MCP 配置" && !Script(e.Path) && !Engine.Eligible(e.Path))
            throw new InvalidDataException("请选择普通 EXE 或支持的脚本，不能直接管理共享宿主");
        if (Script(e.Path))
        {
            string ext = System.IO.Path.GetExtension(e.Path);
            if ((ext == ".bat" || ext == ".cmd") && (e.Args != "" || Regex.IsMatch(e.Path, @"[%!&^|<>]")))
                throw new InvalidDataException("批处理仅允许无参数且路径不含命令符");
            if ((ext == ".cmd" || ext == ".bat") && e.Host != "")
                throw new InvalidDataException("批处理不支持自定义解释器");
            if (e.Host != "" && (!Discovery.Local(e.Host) || !File.Exists(e.Host) ||
                                 !e.Host.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("解释器必须为有效 EXE 路径");
        }
        else
            e.Host = "";
        e.Name = String.IsNullOrWhiteSpace(e.Name) ? Title(e.Path) : e.Name.Trim();
        e.Group = (e.Group ?? "").Trim();
        e.Note = (e.Note ?? "").Trim();
        if (e.Group.Length > 60 || e.Name.Length > 120 || e.Note.Length > 300 ||
            new[] { e.Group, e.Name, e.Note, e.Path, e.Work, e.Host, e.Args }.Any(
                s => s.Any(c => Char.IsControl(c) ||
                                Char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)))
            throw new InvalidDataException("名称、分组、备注最多 120、60、300 字，不允许控制符");
        e.Source = "手动";
        return e;
    }
    public ProcessStartInfo LaunchInfo()
    {
        var e = Checked();
        if (e.Kind == "MCP 配置")
            throw new InvalidDataException("只读配置不可执行");
        string program = e.Path, args = e.Args;
        if (Script(e.Path))
        {
            string ext = System.IO.Path.GetExtension(e.Path);
            string system = Environment.SystemDirectory;
            if (ext == ".cmd" || ext == ".bat")
            {
                program = system + @"\cmd.exe";
                args = "/d /s /c \"\"" + e.Path + "\"\"";
            }
            else
            {
                program = e.Host;
                if (program == "")
                {
                    if (ext == ".ps1")
                        program = system + @"\WindowsPowerShell\v1.0\powershell.exe";
                    else if (ext == ".vbs")
                        program = system + @"\cscript.exe";
                    else
                        throw new InvalidDataException("请编辑条目并指定 Python 或 Node 解释器完整路径");
                }
                args = (ext == ".ps1"   ? "-NoProfile -File "
                        : ext == ".vbs" ? "//nologo "
                                        : "") +
                       "\"" + e.Path + "\" " + args;
            }
        }
        return new ProcessStartInfo(program, args) {
            WorkingDirectory = e.Work == "" ? System.IO.Path.GetDirectoryName(e.Path) : e.Work,
            UseShellExecute = false, CreateNoWindow = e.Managed
        };
    }
}
public class Inventory
{
    public readonly Dictionary<string, Entry> Items = new Dictionary<string, Entry>();
    public readonly List<string> Issues = new List<string>();
    public void Add(string path, string name, string origin, string kind)
    {
        try
        {
            if (!Discovery.Local(path) || !File.Exists(path) ||
                Discovery.Inside(path, Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ||
                (!Entry.Script(path) && !Engine.Eligible(path)))
                return;
            string p = Engine.Key(path);
            if (Items.ContainsKey(p))
                return;
            Items[p] = new Entry { Path = p, Name = String.IsNullOrWhiteSpace(name) ? Entry.Title(p) : name,
                                   Kind = Entry.Script(p) ? "脚本" : kind, Source = origin };
        }
        catch (Exception e)
        {
            Issues.Add(e.GetType().Name + " · 无法读取入口");
        }
    }
    public void Folder(string root, bool shortcuts, int depth)
    {
        if (!Discovery.Local(root) || !Directory.Exists(root))
        {
            Issues.Add("目录不存在 · " + root);
            return;
        }
        var pending = new Queue<Tuple<string, int>>();
        pending.Enqueue(Tuple.Create(root, 0));
        dynamic shell = null;
        try
        {
            if (shortcuts)
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            int count = 0;
            while (pending.Count > 0)
            {
                var cur = pending.Dequeue();
                try
                {
                    if ((File.GetAttributes(cur.Item1) & FileAttributes.ReparsePoint) != 0)
                        continue;
                    foreach (var file in Directory.EnumerateFileSystemEntries(cur.Item1))
                    {
                        if (++count > 3000)
                        {
                            Issues.Add("本次扫描已达 3000 项上限");
                            return;
                        }
                        if (Directory.Exists(file))
                        {
                            if (cur.Item2 < depth)
                                pending.Enqueue(Tuple.Create(file, cur.Item2 + 1));
                            continue;
                        }
                        if (file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                        {
                            if (shell == null)
                                shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                            dynamic link = null;
                            try
                            {
                                link = shell.CreateShortcut(file);
                                string p = link.TargetPath;
                                // Never inherit commands or secrets from a shortcut.
                                if (String.IsNullOrWhiteSpace((string)link.Arguments))
                                    Add(p, Path.GetFileNameWithoutExtension(file), "快捷方式", "软件");
                            }
                            catch (Exception)
                            {
                                Issues.Add("快捷方式无法解析 · " + Path.GetFileName(file));
                            }
                            finally
                            {
                                if (link != null)
                                    Marshal.ReleaseComObject(link);
                            }
                        }
                        else if (!shortcuts || cur.Item2 == 0)
                            Add(file, "", "目录", "便携程序");
                    }
                }
                catch (Exception ex)
                {
                    Issues.Add("目录读取失败 · " + ex.GetType().Name);
                }
            }
        }
        finally
        {
            if (shell != null)
                Marshal.ReleaseComObject(shell);
        }
    }
    public static List<Entry> Import(string file)
    {
        if (new FileInfo(file).Length > 1048576)
            throw new InvalidDataException("清单超过 1 MB");
        return Parse(File.ReadAllText(file));
    }
    public static List<Entry> Parse(string raw)
    {
        var data = new JavaScriptSerializer().Deserialize<List<Entry>>(raw);
        if (data == null || data.Count == 0 || data.Count > 300)
            throw new InvalidDataException("应提供 1 至 300 个条目");
        var output = new List<Entry>();
        foreach (var e in data)
        {
            try
            {
                var item = e.Checked();
                if (output.Any(x => x.Path == item.Path && x.Service == item.Service))
                    throw new InvalidDataException("路径重复");
                output.Add(item);
            }
            catch (Exception ex)
            {
                throw new InvalidDataException("第 " + (output.Count + 1) + " 项 · " + ex.Message);
            }
        }
        foreach (var group in output.Where(x => x.Kind == "MCP 配置").GroupBy(x => x.Path))
        {
            var detected = Discovery.Servers("", "", new[] { group.Key }, true);
            foreach (var x in group)
                if (!detected.Any(r => r.Name == x.Service && (r.Type == "配置项" || r.Type == "本地命令" ||
                                                               r.Type == "远程 / 其他")))
                    throw new InvalidDataException("配置中未找到服务，请核对 Service 和文件格式");
        }
        return output;
    }
}
public partial class Preferences
{
    public Dictionary<string, Entry> ServerLabels = new Dictionary<string, Entry>();
    public Entry Label(Server s)
    {
        Entry e;
        return ServerLabels.TryGetValue(Engine.Key(s.File) + "|" + s.Name, out e) ? e : null;
    }
    public List<Entry> Custom = new List<Entry>();
    public List<string> Hidden = new List<string>(), Folders = new List<string>(),
                        McpFiles = new List<string>();
    public Dictionary<string, string> Aliases = new Dictionary<string, string>();
    public int Width, Height, X, Y;
    public bool Maximized, McpPressure;
    public void Store(Entry value, string old)
    {
        var e = value.Checked();
        if (e.Kind == "MCP 配置")
        {
            string key = e.Path + "|" + e.Service;
            ServerLabels[key] = e;
            if (!McpFiles.Contains(e.Path, StringComparer.OrdinalIgnoreCase))
                McpFiles.Add(e.Path);
            return;
        }
        if (Custom.Any(x => x.Path == e.Path && x.Path != old))
            throw new InvalidOperationException("同一路径已有条目，请编辑原条目");
        if (old != null && old != e.Path)
            Remove(old);
        Custom.RemoveAll(x => x.Path == e.Path);
        Hidden.Remove(e.Path);
        Custom.Add(e);
    }
    public void Remove(string path)
    {
        if (Restore.Contains(path))
            throw new InvalidOperationException("请先处理游戏恢复清单");
        Custom.RemoveAll(x => x.Path == path);
        Apps.Remove(path);
        Rules.Remove(path);
        Keep.Remove(path);
        Blocked.Remove(path);
        if (!Hidden.Contains(path))
            Hidden.Add(path);
    }
    public void Log(string text)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var f = Path.Combine(Dir, "activity.log");
            if (File.Exists(f) && new FileInfo(f).Length > 262144)
                File.WriteAllText(f, "");
            File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " +
                                      text.Replace('\n', ' ') + "\r\n");
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
public partial class Engine
{
    public Inventory Catalog = new Inventory();
    public string Notice = "";
    public HashSet<string> External = new HashSet<string>();
    readonly Dictionary<string, Process> owned = new Dictionary<string, Process>();
    public void Discover()
    {
        var next = new Inventory();
        foreach (var package in Discovery.Packages())
        {
            string icon = Regex.Replace(package.Icon ?? "", @",\s*-?\d+$", "").Trim('"');
            if (Discovery.Local(icon) &&
                Path.GetExtension(icon).Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
                !Regex.IsMatch(Path.GetFileName(icon), @"(?i)^(?:setup|update|unins.*)\.exe$"))
                next.Add(icon, package.Name, "安装登记", "软件");
        }
        foreach (var id in new[] { Environment.SpecialFolder.DesktopDirectory,
                                   Environment.SpecialFolder.CommonDesktopDirectory,
                                   Environment.SpecialFolder.Startup, Environment.SpecialFolder.CommonStartup,
                                   Environment.SpecialFolder.Programs,
                                   Environment.SpecialFolder.CommonPrograms })
        {
            string folder = Environment.GetFolderPath(id);
            if (folder != "")
                next.Folder(folder, true,
                            id == Environment.SpecialFolder.Programs ||
                                    id == Environment.SpecialFolder.CommonPrograms
                                ? 3
                                : 0);
        }
        foreach (var dir in Config.Folders)
            next.Folder(dir, false, 2);
        foreach (var entry in next.Items.Values.Where(e => e.Kind == "软件"))
        {
            string location = entry.Path;
            if (!Discovery.Inside(location,
                                  Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) &&
                !Discovery.Inside(location,
                                  Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)))
                entry.Source += " · 安装类型未知";
        }
        try
        {
            External = Safety.ExternalScripts();
        }
        catch (Exception e)
        {
            next.Issues.Add("无法读取脚本进程 · " + e.GetType().Name);
        }
        foreach (string p in External)
            next.Add(p, "", "当前脚本", "脚本");
        Catalog = next;
    }
    public Entry Get(string path)
    {
        var match = Config.Custom.FirstOrDefault(x => x.Path == path);
        if (match != null)
            return match;
        if (Catalog.Items.TryGetValue(path, out match))
            return match;
        return new Entry { Path = path, Name = Path.GetFileNameWithoutExtension(path),
                           Kind = Entry.Script(path) ? "脚本" : "软件", Source = "历史" };
    }
    public bool Owned(string path)
    {
        Process p;
        if (!owned.TryGetValue(path, out p))
            return false;
        if (!p.HasExited)
            return true;
        p.Dispose();
        owned.Remove(path);
        return false;
    }
    public void OpenEntry(string path)
    {
        var e = Get(path);
        if (Config.Blocked.Contains(path))
            throw new InvalidOperationException("已禁用");
        if (e.Managed)
        {
            if (!Entry.Script(e.Path) && Running(path))
                throw new InvalidOperationException("同路径程序已运行，无法确认归属");
            if (External.Contains(path) && Safety.ExternalScripts().Contains(path))
                throw new InvalidOperationException("检测到同路径脚本，请刷新并核对现有实例");
            if (Owned(path))
                throw new InvalidOperationException("已在运行");
            var child = Process.Start(e.LaunchInfo());
            owned[path] = child;
            resting.Remove(path);
        }
        else if (!Running(path))
            Process.Start(e.LaunchInfo());
    }
    public void StopEntry(string path)
    {
        if (!Get(path).Managed)
        {
            if (Close(path, false) == 0)
                throw new InvalidOperationException("未找到可关闭窗口或权限不足");
            return;
        }
        if (!Owned(path))
            throw new InvalidOperationException("没有本次启动的实例");
        owned[path].Kill();
    }
    public string Mode(string path)
    {
        string mode;
        return Config.Rules.TryGetValue(path, out mode) ? mode : "keep";
    }
    public static bool Due(Preferences p, DateTime now, DateTime next, DateTime cooldown, int used)
    {
        return (p.Auto && now >= next) || (p.Threshold > 0 && 100 - used < p.Threshold && now >= cooldown);
    }
}
}
