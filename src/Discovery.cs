using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace DeskPilot
{
public class Game
{
    public string Name, Source, Target, Folder;
    public override string ToString()
    {
        return Name + "  ·  " + Source;
    }
}
public class Package
{
    public string Name, Publisher, Version, Command, Icon;
}
public class Server
{
    public string Host, Name, Type, File;
}
public static class Discovery
{
    internal static string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    internal static string Roam = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    public static string Clean(object o)
    {
        return Convert.ToString(o).Split('\0') [0].Trim();
    }
    static string Value(RegistryKey key, string field)
    {
        return key == null ? "" : Clean(key.GetValue(field));
    }
    static string[] Files(string dir, string mask)
    {
        try
        {
            return Directory.GetFiles(dir, mask);
        }
        catch
        {
            return new string[0];
        }
    }
    public static IEnumerable<Package> Packages()
    {
        var result = new List<Package>();
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            foreach (string baseKey in new[] {
                         @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                         @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
                     })
            {
                try
                {
                    using (var parent = hive.OpenSubKey(baseKey))
                    {
                        if (parent == null)
                            continue;
                        foreach (string id in parent.GetSubKeyNames())
                            try
                            {
                                using (var k = parent.OpenSubKey(id))
                                {
                                    string name = Value(k, "DisplayName"), cmd = Value(k, "UninstallString");
                                    if (name == "" || cmd == "" || Value(k, "NoRemove") == "1" ||
                                        Value(k, "SystemComponent") == "1")
                                        continue;
                                    result.Add(new Package { Name = name, Command = cmd,
                                                             Icon = Value(k, "DisplayIcon"),
                                                             Version = Value(k, "DisplayVersion"),
                                                             Publisher = Value(k, "Publisher") });
                                }
                            }
                            catch (UnauthorizedAccessException)
                            {
                            }
                    }
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        return result.GroupBy(x => x.Command, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.First())
            .OrderBy(x => x.Name);
    }
    static string Vdf(string s, string key)
    {
        return Regex.Match(s, "\"" + key + "\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)
            .Groups[1]
            .Value.Replace(@"\\", @"\");
    }
    public static bool Local(string path)
    {
        return !String.IsNullOrEmpty(path) && Regex.IsMatch(path, @"^[A-Za-z]:[\\/]");
    }
    public static bool Inside(string path, string dir)
    {
        if (!Local(path) || !Local(dir))
            return false;
        var root = Path.GetFullPath(dir).TrimEnd('\\');
        return root.Length > 3 &&
               Path.GetFullPath(path).StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
    }
    public static void Steam(List<Game> games, string path)
    {
        if (!Local(path))
            return;
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { path };
        string vdf = Path.Combine(path, @"steamapps\libraryfolders.vdf");
        if (File.Exists(vdf))
            foreach (string line in File.ReadLines(vdf))
            {
                var dir = Vdf(line, "path");
                if (Local(dir))
                    roots.Add(dir);
            }
        foreach (string root in roots)
            foreach (string file in Files(Path.Combine(root, "steamapps"), "appmanifest_*.acf"))
            {
                try
                {
                    string text = File.ReadAllText(file), id = Vdf(text, "appid"), name = Vdf(text, "name"),
                           rel = Vdf(text, "installdir");
                    string baseDir = Path.Combine(root, @"steamapps\common"),
                           folder = Path.Combine(baseDir, rel);
                    if (!Regex.IsMatch(id, @"^\d+$") || id == "228980" || name == "" ||
                        !Inside(folder, baseDir) || !Directory.Exists(folder))
                        continue;
                    games.Add(new Game { Name = name, Source = "Steam", Folder = folder,
                                         Target = "steam://rungameid/" + id });
                }
                catch (Exception)
                {
                }
            }
    }
    public static void Epic(List<Game> games, string dir)
    {
        foreach (string file in Files(dir, "*.item"))
            try
            {
                var d = Json(file);
                string path = Clean(d["InstallLocation"]), id = Clean(d["AppName"]),
                       title = Clean(d["DisplayName"]);
                if (!Local(path) || !Directory.Exists(path) || String.IsNullOrWhiteSpace(id) ||
                    !d.ContainsKey("LaunchExecutable") ||
                    (d.ContainsKey("bIsIncompleteInstall") && true.Equals(d["bIsIncompleteInstall"])))
                    continue;
                games.Add(new Game { Name = title, Source = "Epic", Folder = path,
                                     Target = "com.epicgames.launcher://apps/" + Uri.EscapeDataString(id) +
                                              "?action=launch&silent=true" });
            }
            catch (Exception)
            {
            }
    }
    public static void Fever(List<Game> games, RegistryKey parent)
    {
        if (parent == null)
            return;
        foreach (string id in parent.GetSubKeyNames())
            try
            {
                if (!Regex.IsMatch(id, @"^\d+$"))
                    continue;
                using (var k = parent.OpenSubKey(id))
                {
                    string title = Value(k, "DisplayName"), folder = Value(k, "InstallPath");
                    if (title == "" || !Local(folder) || !Directory.Exists(folder))
                        continue;
                    games.Add(new Game { Name = title, Source = "网易发烧游戏", Folder = folder,
                                         Target = "fevergames://mygame/?gameId=" + id });
                }
            }
            catch (Exception)
            {
            }
    }
    public static List<Game> Games(IEnumerable<string> manual)
    {
        var list = new List<Game>();
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                Steam(list, Value(key, "SteamPath"));
        }
        catch (Exception)
        {
        }
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\FeverGames\FeverGamesInstaller\game"))
                Fever(list, key);
        }
        catch (Exception)
        {
        }
        Epic(list, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                                @"Epic\EpicGamesLauncher\Data\Manifests"));
        foreach (string p in manual.Where(Local))
            list.Add(new Game { Name = Path.GetFileNameWithoutExtension(p),
                                Source = File.Exists(p) ? "手动添加" : "路径失效", Target = p,
                                Folder = Path.GetDirectoryName(p) });
        return list.GroupBy(x => x.Target, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.First())
            .OrderBy(x => x.Name)
            .ToList();
    }
    static Dictionary<string, object> Json(string path)
    {
        if (new FileInfo(path).Length > 4194304)
            throw new InvalidDataException();
        return new JavaScriptSerializer { MaxJsonLength = 4194304 }.Deserialize<Dictionary<string, object>>(
            File.ReadAllText(path));
    }
    public static List<Server> Servers(string home, string roam, IEnumerable<string> extra = null,
                                       bool onlyExtra = false)
    {
        var rows = new List<Server>();
        var codex = Environment.GetEnvironmentVariable("CODEX_HOME");
        var files = new Dictionary<string, string> {
            { "Claude Desktop", Path.Combine(roam, @"Claude\claude_desktop_config.json") },
            { "Claude Code", Path.Combine(home, ".claude.json") },
            { "Cursor", Path.Combine(home, @".cursor\mcp.json") },
            { "VS Code", Path.Combine(roam, @"Code\User\mcp.json") },
            { "Windsurf", Path.Combine(home, @".codeium\windsurf\mcp_config.json") },
            { "Gemini CLI", Path.Combine(home, @".gemini\settings.json") },
            { "Codex", Path.Combine(Local(codex) && home == Home ? codex : Path.Combine(home, ".codex"),
                                    "config.toml") }
        };
        if (onlyExtra)
            files.Clear();
        if (extra != null)
            foreach (var file in extra.Where(Local).Distinct(StringComparer.OrdinalIgnoreCase))
                if (!files.Values.Contains(file, StringComparer.OrdinalIgnoreCase))
                    files["导入 " + files.Count] = file;
        foreach (var pair in files)
        {
            string path = pair.Value;
            int before = rows.Count;
            if (!File.Exists(path))
            {
                if (pair.Key.StartsWith("导入"))
                    rows.Add(new Server { Host = pair.Key, Name = "文件不存在", Type = "无效", File = path });
                continue;
            }
            try
            {
                if (path.EndsWith(".toml", StringComparison.OrdinalIgnoreCase))
                {
                    if (new FileInfo(path).Length > 4194304)
                        throw new InvalidDataException();
                    foreach (string line in File.ReadLines(path))
                    {
                        var match = Regex.Match(
                            line, @"^\s*\[mcp_servers\.(?:""([^""]+)""|'([^']+)'|([\w-]+))\]\s*(?:#.*)?$");
                        if (match.Success)
                            rows.Add(new Server { Host = pair.Key,
                                                  Name = match.Groups[1].Value + match.Groups[2].Value +
                                                         match.Groups[3].Value,
                                                  Type = "配置项", File = path });
                    }
                }
                else
                {
                    var doc = Json(path);
                    object obj;
                    if (!doc.TryGetValue("mcpServers", out obj) && !doc.TryGetValue("servers", out obj))
                    {
                        if (pair.Key.StartsWith("导入"))
                            throw new InvalidDataException();
                        continue;
                    }
                    var servers = obj as Dictionary<string, object>;
                    if (servers == null)
                        throw new InvalidDataException();
                    foreach (var entry in servers)
                    {
                        var item = entry.Value as Dictionary<string, object>;
                        rows.Add(new Server { Host = pair.Key, Name = entry.Key,
                                              Type = item != null && item.ContainsKey("command")
                                                         ? "本地命令"
                                                         : "远程 / 其他",
                                              File = path });
                    }
                }
                if (rows.Count == before && pair.Key.StartsWith("导入"))
                    rows.Add(new Server { Host = pair.Key, Name = "未识别服务", Type = "空或不支持",
                                          File = path });
            }
            catch (Exception)
            {
                rows.Add(new Server { Host = pair.Key, Name = "配置无法解析", Type = "跳过", File = path });
            }
        }
        return rows.GroupBy(x => x.File + "|" + x.Name).Select(x => x.First()).ToList();
    }
}
}
