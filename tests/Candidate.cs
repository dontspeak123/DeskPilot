using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Diagnostics;
using System.Windows.Forms;
using System.Reflection;
using DeskPilot;
partial class Tests
{
    static void Reject(Action a, string title)
    {
        try
        {
            a();
        }
        catch (InvalidDataException)
        {
            Require(true, title);
            return;
        }
        throw new Exception(title);
    }
    static void Candidate(string root, string exe)
    {
        var cfg = new Preferences();
        var engine = new Engine(cfg);
        var script = Engine.Key(Path.Combine(root, "local demo.ps1"));
        File.WriteAllText(script, "Write-Output 'demo'");
        Engine.Close(exe, true);
        Wait(() => !Engine.Running(exe), "fixture stopped");
        using (var window = Process.Start(exe, "--window"))
        {
            try
            {
                Wait(
                    () =>
                    {
                        window.Refresh();
                        return window.MainWindowHandle != IntPtr.Zero;
                    },
                    "window ready");
                Require(!engine.Scan().ContainsKey(exe), "unregistered process not listed automatically");
                cfg.Store(new Entry { Path = exe, Name = "Fixture", Kind = "便携程序" }, null);
                cfg.Save();
                Require(engine.Scan()[exe].Pids.Contains(window.Id), "registered visible status");
                window.CloseMainWindow();
                Require(window.WaitForExit(4000) &&
                            new Engine(Preferences.Load()).Scan()[exe].State == "未运行",
                        "history after exit and reload");
            }
            finally
            {
                if (!window.HasExited)
                    window.Kill();
            }
        }
        engine.Discover();
        Require(engine.Catalog.Items.Count == 0 && !engine.Scan().ContainsKey(script), "no folder discovery");
        cfg.Store(new Entry { Path = script, Name = "local demo" }, null);
        var rows = engine.Scan();
        Require(rows[exe].Kind == "便携程序" && rows[script].Name == "local demo" &&
                    rows[script].Kind == "脚本", "manual offline entries");
        cfg.Remove(exe);
        cfg.Remove(script);
        Require(Safety.ScriptTarget("powershell.exe -NoProfile -File \"" + script + "\" arg") == script &&
                    Safety.ScriptTarget("powershell.exe -Command \"" + script + "\"") == "",
                "script recognition");
        Reject(() => new Entry { Path = script, Work = script }.Checked(), "invalid directory");
        Reject(() => new Entry { Path = script + ".missing" }.Checked(), "missing file");
        var batch = Engine.Key(Path.Combine(root, "script fixture.cmd"));
        File.WriteAllText(batch, "@echo off\r\necho test>script-result.txt\r\n");
        Require(new Entry { Path = script, Args = "demo" }.LaunchInfo().Arguments.EndsWith("\" demo"),
                "script args");
        Reject(() => new Entry { Path = batch, Args = "test" }.Checked(), "batch args rejected");
        cfg.Store(new Entry { Path = batch }, null);
        engine.OpenEntry(batch);
        Wait(() => !engine.Owned(batch) && File.Exists(Path.Combine(root, "script-result.txt")),
             "temporary batch working directory");
        cfg.Remove(batch);
        var json = Path.Combine(root, "entries.json");
        string entry = "{\"Name\":\"Fixture\",\"Path\":\"" + exe.Replace("\\", "/") + "\"}";
        File.WriteAllText(json, "[" + entry + "," + entry + "]");
        Reject(() => Inventory.Import(json), "duplicate import");
        File.WriteAllText(json, "[" + entry + "]");
        var app = Inventory.Import(json).Single();
        var fixture = new Entry { Name = "Mock", Path = exe, Group = "Desktop", Note = "test group",
                                  Kind = "便携程序" };
        var staged = Bridge.Stage(
            new[] { new { fixture.Name, fixture.Path, fixture.Group, fixture.Note, fixture.Kind } });
        var draft = Inventory.Import(Path.Combine(Bridge.Inbox, staged)).Single();
        Require(draft.Group == "Desktop" && draft.Note == fixture.Note && !Engine.Running(exe) &&
                    cfg.Custom.Count == 0,
                "AI stages only");
        Reject(
            () => Bridge.Stage(new[] { new { fixture.Name, fixture.Path, fixture.Kind, env = "forbidden" } }),
            "no extra AI fields");
        Reject(() => Bridge.Stage(new[] { new { fixture.Name, fixture.Path, fixture.Kind, Note = "a\nb" } }),
               "reject multiline fields");
        string request = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/" +
                         "call\",\"params\":{\"name\":\"deskpilot_stage\",\"arguments\":{\"entries\":" +
                         File.ReadAllText(Path.Combine(Bridge.Inbox, staged)) + "}}}";
        var result = new StringWriter();
        Bridge.Run(new StringReader(request), result);
        Require(result.ToString().Contains("Draft-") &&
                    Directory.GetFiles(Bridge.Inbox, "*.json").Length == 2,
                "MCP draft call");
        using (var child = Process.Start(new ProcessStartInfo(typeof(Bridge).Assembly.Location, "--mcp") {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8
        }))
        {
            foreach (var method in new[] { "initialize", "tools/list", "resources/list", "resources/read",
                                           "unknown" })
                child.StandardInput.WriteLine(
                    "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"" + method +
                    "\",\"params\":{\"uri\":\"deskpilot://skills/deskpilot-import\"}}");
            child.StandardInput.Close();
            string output = child.StandardOutput.ReadToEnd();
            Require(child.WaitForExit(5000) && child.ExitCode == 0 && output.Contains("protocolVersion") &&
                        output.Contains("deskpilot_stage") && output.Contains("用途") &&
                        output.Contains("-32601"),
                    "real stdio and embedded skill");
        }
        app.Group = "Demo";
        app.Note = "fixture";
        cfg.Store(app, null);
        app.Name = "Renamed";
        app.Work = root;
        app.Args = "--mark";
        app.Kind = "MCP";
        cfg.Store(app, exe);
        cfg.Advanced = true;
        cfg.Save();
        cfg = Preferences.Load();
        engine = new Engine(cfg);
        Require(engine.Scan()[exe].Name == "Renamed" && engine.Get(exe).Work == root,
                "import edit persistence");
        Require(engine.Get(exe).Group == "Demo" && engine.Get(exe).Note == "fixture",
                "persist group and note");
        var scope = new HashSet<string> { exe };
        engine.OpenEntry(exe);
        using (var other = Process.Start(exe))
        {
            try
            {

                Wait(() =>
                         File.Exists(Path.Combine(root, "marker.txt")) && engine.Scan()[exe].Bytes > 25000000,
                     "owned MCP args cwd and memory");
                Thread.Sleep(500);
                Require(engine.Trim(scope, true) == 0, "pressure disabled by default");
                cfg.McpPressure = true;
                cfg.Keep.Add(exe);
                Require(engine.Trim(scope, true) == 0, "MCP protection exclusion");
                try
                {
                    engine.Rest(exe);
                    throw new Exception("protected service stopped");
                }
                catch (InvalidOperationException)
                {
                    Require(engine.Owned(exe), "sleep respects protection");
                }
                cfg.Keep.Clear();
                Require(engine.Trim(scope, true) == 1 && engine.Owned(exe), "idle MCP working set only");
                engine.Rest(exe);
                Require(engine.ServiceState(exe) == "已休眠", "manual service sleep");
                Wait(() => !engine.Owned(exe) && !other.HasExited, "same path sibling untouched");
            }
            finally
            {
                if (!other.HasExited)
                {
                    other.Kill();
                    other.WaitForExit();
                }
            }
        }
        engine.OpenEntry(exe);
        Wait(() => engine.Owned(exe), "manual wake");
        engine.StopEntry(exe);
        Wait(() => !engine.Owned(exe), "stop awakened service");
        cfg.Remove(exe);
        cfg.Save();
        Require(!new Engine(Preferences.Load()).Scan().ContainsKey(exe) && File.Exists(exe),
                "remove without disk delete");
        var extra = Path.Combine(root, "extra.json");
        File.WriteAllText(extra, "{\"servers\":{\"custom\":{\"command\":\"sample\"}}}");
        var meta = new { Path = extra,      Kind = "MCP 配置",  Service = "custom",
                         Name = "Friendly", Group = "Research", Note = "read only" };
        var labels = Inventory.Import(Path.Combine(Bridge.Inbox, Bridge.Stage(new[] { meta })));
        var label = labels.Single();
        cfg.Store(label, null);
        cfg.Save();
        Require(Preferences.Load().Label(new Server { File = extra, Name = "custom" }).Name == "Friendly" &&
                    !cfg.Custom.Any(x => x.Path == label.Path),
                "read only service metadata");
        Reject(() => label.LaunchInfo(), "configuration never executable");
        Reject(() => Bridge.Stage(new[] { new { meta.Path, meta.Kind, meta.Name, Service = "unknown" } }),
               "unknown MCP service");
        Require(Bridge.ClientConfig(exe).Contains("--mcp"), "local client setup");
        var invalid = Path.Combine(root, "bad.json");
        File.WriteAllText(invalid, "{}");
        var servers = Discovery.Servers(root, root, new[] { extra, extra, invalid, extra + ".missing" }, true);
        Require(servers.Count(s => s.Name == "custom") == 1 && servers.Any(s => s.Type == "跳过") &&
                    servers.Any(s => s.Type == "无效"),
                "custom MCP source dedup and errors");
        Require(Discovery.Games(new string[0]).Count == 0 &&
                    Discovery.Games(new[] { exe }).Single().Target == exe, "game list only explicitly added");
        cfg.Aliases[extra + "|custom"] = "alias";
        cfg.Save();
        Require(Preferences.Load().Aliases[extra + "|custom"] == "alias", "MCP alias persisted");
        var now = DateTime.Now;
        Require(!Engine.Due(cfg, now, now, now, 99) && Engine.Memory().total > 0, "manual default and RAM");
        cfg.Auto = true;
        Require(Engine.Due(cfg, now, now, now, 10) && !Engine.Due(cfg, now, now.AddMinutes(3), now, 10),
                "timer");
        cfg.Auto = false;
        cfg.Threshold = 15;
        Require(!Engine.Due(cfg, now, now, now, 85) && Engine.Due(cfg, now, now, now, 86) &&
                    !Engine.Due(cfg, now, now, now.AddMinutes(1), 99),
                "threshold cooldown");
        cfg.Log("test");
        Require(File.ReadAllText(Path.Combine(root, "activity.log")).Contains("test"), "activity");
        var uninstall = Path.Combine(root, "unins000.exe");
        File.Copy(exe, uninstall);
        Require(Safety.UninstallPlan("\"" + uninstall + "\"").FileName == uninstall &&
                    Safety.UninstallPlan("msiexec.exe /I" + Guid.NewGuid().ToString("B"))
                        .Arguments.StartsWith("/x"),
                "uninstall plans only");
        Reject(() => Safety.UninstallPlan("\"" + uninstall + "\" /silent"), "reject silent uninstall");
        cfg = new Preferences();
        engine = new Engine(cfg);
        cfg.Rules[exe] = "block";
        Require(engine.Preview(new Game { Target = exe }).Single().Contains("跳过") &&
                    engine.Preview(new Game { Target = "" }).Single().Contains("仅拦截") &&
                    engine.Active == null,
                "game preview excludes target");
        var stale = engine.Preview(new Game { Target = "" });
        cfg.Rules[exe] = "allow";
        try
        {
            engine.Begin(new Game { Target = "" }, stale);
            throw new Exception("stale preview");
        }
        catch (InvalidOperationException)
        {
            Require(engine.Active == null, "changed preview rejected");
        }
        cfg.Restore.Add(exe + ".missing");
        engine.Restore();
        engine.Verify();
        Require(cfg.Restore.Count == 1, "failed restoration retained");
        cfg.Restore.Clear();
        try
        {
            engine.Begin(new Game { Target = exe + ".missing" });
            throw new Exception("invalid game accepted");
        }
        catch (InvalidOperationException)
        {
            Require(engine.Active == null, "invalid game rejected before close");
        }
        File.Delete(Path.Combine(root, "marker.txt"));
        cfg.Store(new Entry { Path = exe, Name = "Example", Args = "--mark", Work = root }, null);
        cfg.Restore.Add(exe);
        engine.Restore(new HashSet<string>());
        Require(!Engine.Running(exe), "partial restore excludes unchecked");
        engine.Restore(new HashSet<string> { exe });
        Wait(() => File.Exists(Path.Combine(root, "marker.txt")), "restore with custom args and directory");
        engine.Verify();
        Engine.Close(exe, true);
        Wait(() => !Engine.Running(exe), "restore fixture stopped");
        File.WriteAllText(Path.Combine(root, "settings.json"), "null");
        Reject(() => Preferences.Load(), "bad settings rejected");
        Require(Preferences.Recover().Blocked.Count == 0 && Directory.GetFiles(root, "*.bak").Length == 1,
                "safe settings backup");
        if (Environment.UserInteractive)
        {
            var prefs = new Preferences { Width = 880, Height = 630, X = 90000, Y = 90000 };
            prefs.Store(
                new Entry { Path = exe, Name = "Fixture A", Group = "Local pack", Note = "only-note" }, null);
            prefs.Store(new Entry { Path = script, Name = "Fixture B", Group = "Local pack" }, null);
            using (var f = new MainForm(prefs))
            {
                var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var type = typeof(MainForm);
                Require(Screen.FromControl(f).WorkingArea.IntersectsWith(f.Bounds), "window clamped");
                f.ShowInTaskbar = false;
                f.Opacity = 0;
                f.Show();
                Application.DoEvents();
                var list = (ListView)type.GetField("grid", flags).GetValue(f);
                var find = (TextBox)type.GetField("search", flags).GetValue(f);
                find.Text = "pack only-note";
                Require(list.Items.Count == 1 && list.Items[0].ImageIndex >= 0 &&
                            list.SmallImageList.Images.Count >= 2 &&
                            list.Items[0].Group.Header == "Local pack",
                        "group icons and note search");
                list.Items[0].Selected = true;
                type.GetMethod("SelectGroup", flags).Invoke(f, null);
                Require(list.CheckedItems.Count == 2, "select group without running");
                find.Text = "fixture";
                Require(list.CheckedItems.Count == 0, "filter clears selection");
                find.Clear();
                string capture = Environment.GetEnvironmentVariable("DESKPILOT_TEST_CAPTURE");
                if (!String.IsNullOrEmpty(capture) && Directory.Exists(capture))
                {
                    f.Opacity = 0;
                    using (var bitmap = new System.Drawing.Bitmap(f.Width, f.Height))
                    {
                        f.DrawToBitmap(bitmap, new System.Drawing.Rectangle(0, 0, f.Width, f.Height));
                        bitmap.Save(Path.Combine(capture, "apps.png"));
                    }
                }
                foreach (int i in new[] { 1, 2, 3, 0 })
                {
                    type.GetMethod("Switch", flags).Invoke(f, new object[] { i });
                    Application.DoEvents();
                }
                type.GetMethod("Switch", flags).Invoke(f, new object[] { 2 });
                if (!String.IsNullOrEmpty(capture) && Directory.Exists(capture))
                {
                    using (var bitmap = new System.Drawing.Bitmap(f.Width, f.Height))
                    {
                        f.DrawToBitmap(bitmap, new System.Drawing.Rectangle(0, 0, f.Width, f.Height));
                        bitmap.Save(Path.Combine(capture, "game.png"));
                    }
                }
                var embedded = (Engine)type.GetField("engine", flags).GetValue(f);
                var buttons = (Dictionary<string, Button>)type.GetField("actions", flags).GetValue(f);
                embedded.Begin(new Game { Target = "", Folder = "" });
                type.GetMethod("Buttons", flags).Invoke(f, null);
                Require(buttons["关闭游戏模式"].Enabled && buttons["一键恢复"].Enabled &&
                            !buttons["启动游戏模式"].Enabled,
                        "game controls active");
                buttons["关闭游戏模式"].PerformClick();
                for (int i = 0; i < 40 && !buttons["启动游戏模式"].Enabled; i++)
                {
                    Thread.Sleep(100);
                    Application.DoEvents();
                }
                Require(embedded.Active == null && buttons["启动游戏模式"].Enabled,
                        "exit button releases game mode");
                f.Close();
                Require(!f.Visible && !f.IsDisposed && Preferences.Load().Width == f.Width,
                        "navigation tray and bounds");
                type.GetField("quit", flags).SetValue(f, true);
                f.Close();
            }
        }
    }
}
