using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Diagnostics;
using System.Windows.Forms;
using DeskPilot;
using Microsoft.Win32;
partial class Tests
{
    static void Require(bool value, string name)
    {
        if (!value)
            throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    static void Wait(Func<bool> check, string name)
    {
        for (int i = 0; i < 60 && !check(); i++)
            Thread.Sleep(100);
        Require(check(), name);
    }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            return Execute(args);
        }
        catch (Exception e)
        {
            Console.WriteLine("FAIL " + e.Message + " " + e.StackTrace);
            return 1;
        }
    }
    static int Execute(string[] args)
    {
        if (Path.GetFileName(Application.ExecutablePath) != "Tests.exe")
        {
            if (args.Contains("--window"))
            {
                using (var form = new Form { ShowInTaskbar = true, StartPosition = FormStartPosition.Manual,
                                             Left = -8000, Opacity = 0 })
                {
                    Application.Run(form);
                }
                return 0;
            }
            var bytes = new byte[args.Contains("--mark") ? 40000000 : 1];
            for (int i = 0; i < bytes.Length; i += 4096)
                bytes[i] = 1;
            if (args.Contains("--mark"))
                File.WriteAllText("marker.txt", "ok");
            Thread.Sleep(60000);
            GC.KeepAlive(bytes);
            return 0;
        }
        var root = Path.Combine(Path.GetTempPath(), "DeskPilot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Preferences.Dir = root;
        var exe = Engine.Key(Path.Combine(root, "Example-" + Guid.NewGuid().ToString("N") + ".exe"));
        File.Copy(Application.ExecutablePath, exe);
        File.Copy(typeof(Engine).Assembly.Location, Path.Combine(root, "DeskPilot.exe"));
        try
        {
            var games = new List<Game>();
            string library = Path.Combine(root, "steamapps");
            Directory.CreateDirectory(Path.Combine(library, "common", "Example"));
            File.WriteAllText(Path.Combine(library, "appmanifest_1.acf"),
                              "\"appid\" \"123\"\n\"installdir\" \"Example\"\n\"name\" \"Demo\"");
            Discovery.Steam(games, root);
            Require(games.Count == 1 && games[0].Target == "steam://rungameid/123", "Steam manifest");
            File.WriteAllText(Path.Combine(root, "demo.item"),
                              "{\"DisplayName\":\"Demo 2\",\"AppName\":\"example\",\"InstallLocation\":\"" +
                                  root.Replace("\\", "/") + "\",\"LaunchExecutable\":\"game.exe\"}");
            Discovery.Epic(games, root);
            Require(games.Count == 2 && games[1].Source == "Epic", "Epic manifest");
            string testKey = @"Software\DeskPilotTest-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var parent = Registry.CurrentUser.CreateSubKey(testKey))
                {
                    using (var k = parent.CreateSubKey("7"))
                    {
                        k.SetValue("DisplayName", "Demo");
                        k.SetValue("InstallPath", root);
                    }
                    Discovery.Fever(games, parent);
                }
                Require(games.Last().Target == "fevergames://mygame/?gameId=7", "Fever registry");
            }
            finally
            {
                Registry.CurrentUser.DeleteSubKeyTree(testKey);
            }
            Directory.CreateDirectory(Path.Combine(root, ".codex"));
            File.WriteAllText(Path.Combine(root, @".codex\config.toml"),
                              "[mcp_servers.sample]\n[mcp_servers.sample.env]\nDUMMY='fixture'");
            File.WriteAllText(Path.Combine(root, ".claude.json"),
                              "{\"mcpServers\":{\"demo\":{\"command\":\"never-execute-this\"}}}");
            Require(Discovery.Servers(root, root, new string[0], true).Count == 0, "no implicit MCP discovery");
            var servers = Discovery.Servers(root, root, new[] { Path.Combine(root, @".codex\config.toml"), Path.Combine(root, ".claude.json") }, true);
            Require(servers.Count == 2 && servers.Any(x => x.Name == "sample") &&
                        servers.Any(x => x.Type == "本地命令"),
                    "MCP config discovery");
            var cfg = new Preferences();
            Require(!cfg.Advanced && !cfg.Auto, "opt-in defaults");
            var engine = new Engine(cfg);
            cfg.Store(new Entry { Path = exe, Name = "Fixture", Kind = "便携程序" }, null);
            cfg.Rules[exe] = "block";
            cfg.Keep.Add(exe);
            Engine.Start(exe);
            Wait(() => Engine.Running(exe), "test app started");
            Require(engine.Trim(new HashSet<string> { exe }) == 0, "protected memory");
            engine.Begin(new Game { Target = "", Folder = "" });
            Require(Preferences.Load().Restore.Contains(exe), "snapshot persisted");
            engine.Launch(false);
            Wait(() => !Engine.Running(exe), "close");
            Engine.Start(exe);
            Thread.Sleep(250);
            engine.Guard();
            Wait(() => !Engine.Running(exe), "block restart");
            engine.End();
            engine.Restore();
            Wait(() => Engine.Running(exe), "restore");
            engine.Verify();
            Require(cfg.Restore.Count == 0, "clear successful restore");
            cfg.Rules[exe] = "allow";
            engine.Begin(new Game { Target = "", Folder = "" });
            engine.Launch(false);
            Wait(() => !Engine.Running(exe), "exit once");
            Engine.Start(exe);
            engine.Guard();
            Require(Engine.Running(exe), "allow restart");
            engine.End();
            engine.Verify();
            cfg.Rules[exe] = "keep";
            engine.Begin(new Game { Target = "", Folder = "" });
            engine.Launch(false);
            engine.Guard();
            Require(Engine.Running(exe) && cfg.Restore.Count == 0, "keep running");
            engine.End();
            Require(!Engine.Eligible(Application.ExecutablePath) &&
                        !Engine.Eligible(Path.Combine(Environment.SystemDirectory, "cmd.exe")),
                    "system exclusions");
            Candidate(root, exe);
            return 0;
        }
        finally
        {
            Engine.Close(exe, true);
            Thread.Sleep(500);
            Directory.Delete(root, true);
        }
    }
}
