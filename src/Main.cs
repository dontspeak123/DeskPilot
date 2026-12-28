using System;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;

[assembly:System.Reflection.AssemblyTitle("DeskPilot")]
[assembly:System.Reflection.AssemblyVersion("0.2.0.2")]
namespace DeskPilot
{
public class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--mcp")
            return Bridge.Stdio();
        if (args.Length == 2 && args[0] == "--reclaim")
            return WinMemoryCleaner.Reclaimer.Run(new[] { args[1], "low" });
        if (args.Length == 1 && args[0] == "--check")
            return WinMemoryCleaner.Reclaimer.Run(args);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args.Length == 1 && args[0] == "--smoke-test")
            return MainForm.SmokeTest();
        bool created;
        using (var mutex = new System.Threading.Mutex(true, @"Local\DeskPilot.UI.Manual.RC", out created))
        {
            if (!created)
            {
                ShowExisting();
                return 0;
            }
            try
            {
                Preferences prefs;
                try
                {
                    prefs = Preferences.Load();
                }
                catch (Exception ex)
                {
                    if (MessageBox.Show("读取配置失败。备份原文件并以默认设置打开？\n" + ex.Message,
                                        "DeskPilot", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                                        MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                        return 1;
                    prefs = Preferences.Recover();
                }
                if (args.Length == 1 && args[0] == "--safe")
                {
                    prefs.Blocked.Clear();
                    prefs.Auto = false;
                    prefs.McpPressure = false;
                    prefs.Threshold = 0;
                    prefs.Save();
                }
                Application.Run(new MainForm(prefs));
            }
            catch (Exception e)
            {
                MessageBox.Show(e.Message, "DeskPilot");
                return 1;
            }
        }
        return 0;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr hwnd, int message, IntPtr a, IntPtr b);
    static void ShowExisting()
    {
        var h = FindWindow(null, "DeskPilot · Manual RC");
        if (h != IntPtr.Zero)
            PostMessage(h, 0x8104, IntPtr.Zero, IntPtr.Zero);
    }
}
public partial class MainForm : Form
{
    readonly Engine engine;
    readonly Preferences cfg;
    readonly Color navy = Color.FromArgb(17, 30, 45), green = Color.FromArgb(0, 116, 130),
                   muted = Color.FromArgb(166, 191, 210),
                   ink = Color.FromArgb(232, 243, 251), surface = Color.FromArgb(26, 43, 61);
    readonly Label title = new Label(), sub = new Label(), status = new Label(), memory = new Label();
    readonly FlowLayoutPanel nav = new FlowLayoutPanel(), bar = new FlowLayoutPanel();
    readonly ListView grid = new ListView();
    readonly TextBox search = new TextBox();
    readonly ComboBox games = new ComboBox();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly Timer tick = new Timer { Interval = 900 };
    readonly HashSet<string> checkedPaths = new HashSet<string>();
    readonly Dictionary<string, Button> actions = new Dictionary<string, Button>();
    readonly List<Button> tabs = new List<Button>();
    readonly string[] names = { "启动管理", "内存管理", "游戏模式", "卸载软件", "MCP 管理" };
    List<AppRow> apps = new List<AppRow>();
    List<Package> packages = new List<Package>();
    List<Server> servers = new List<Server>();
    int page = -1, refresh;
    bool quit, starting, ending, rendering, optimizing;
    DateTime next, pressure;
    Timer launchTimer;
    public MainForm(Preferences prefs)
    {
        if (prefs == null)
            throw new ArgumentNullException("prefs");
        cfg = prefs;
        engine = new Engine(cfg);
        Font = new Font("Microsoft YaHei UI", 9.5f);
        Text = caption;
        Icon = System.Drawing.Icon.ExtractAssociatedIcon(typeof(Program).Assembly.Location);
        BackColor = Color.FromArgb(12, 23, 35);
        ForeColor = ink;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1180, 760);
        MinimumSize = new Size(1030, 680);
        nav.Dock = DockStyle.Left;
        nav.Width = 182;
        nav.BackColor = navy;
        nav.FlowDirection = FlowDirection.TopDown;
        nav.WrapContents = false;
        nav.Padding = new Padding(12, 16, 10, 0);
        nav.Controls.Add(new Label { Text = "DeskPilot", Font = new Font("Segoe UI", 19, FontStyle.Bold),
                                     ForeColor = Color.White, Height = 55, Width = 158 });
        foreach (string n in names)
        {
            int index = tabs.Count;
            var button = Btn(n, () => Switch(index));
            button.Width = 152;
            button.Height = 38;
            button.AutoSize = false;
            button.ForeColor = Color.White;
            button.TextAlign = ContentAlignment.MiddleLeft;
            button.Padding = new Padding(15, 0, 0, 0);
            nav.Controls.Add(button);
            tabs.Add(button);
        }
        tabs[4].Visible = cfg.Advanced;
        var advanced = Btn("高级选项", Settings);
        advanced.BackColor = Color.FromArgb(42, 63, 86);
        advanced.Width = 152;
        advanced.AutoSize = false;
        advanced.ForeColor = Color.White;
        advanced.Margin = new Padding(3, 18, 3, 0);
        nav.Controls.Add(advanced);
        var main = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 10, 14, 8) };
        var header = new Panel { Dock = DockStyle.Top, Height = 77 };
        title.Font = new Font(Font.FontFamily, 18, FontStyle.Bold);
        title.SetBounds(0, 2, 320, 38);
        sub.ForeColor = muted;
        sub.SetBounds(3, 44, 860, 27);
        sub.AutoEllipsis = true;
        memory.TextAlign = ContentAlignment.MiddleRight;
        memory.ForeColor = Color.FromArgb(98, 225, 219);
        memory.SetBounds(0, 6, 170, 30);
        search.SetBounds(0, 7, 190, 30);
        search.BackColor = surface; search.ForeColor = ink;
        InitGroups();
        search.TextChanged += (o, e) =>
        {
            checkedPaths.Clear();
            Render();
        };
        var reload = Btn("刷新", RefreshCatalog);
        reload.Top = 4;
        var findLabel = new Label { Text = "搜索", ForeColor = muted, Width = 48, Top = 9 };
        header.Controls.AddRange(new Control[] { title, sub, memory, search, reload, findLabel });
        header.Resize += (o, e) =>
        {
            reload.Left = header.Width - reload.Width - 2;
            search.Left = reload.Left - 200;
            findLabel.Left = search.Left - 45;
            memory.Left = findLabel.Left - 182;
            memory.Visible = memory.Left > 170;
            title.Width = memory.Visible ? memory.Left : findLabel.Left;
            sub.Width = header.Width - 6;
        };
        bar.Dock = DockStyle.Top;
        bar.Height = 88;
        bar.AutoScroll = true;
        games.DropDownStyle = ComboBoxStyle.DropDownList;
        games.Width = 235;
        games.Margin = new Padding(3, 6, 8, 3);
        grid.Dock = DockStyle.Fill;
        grid.View = View.Details;
        grid.FullRowSelect = true;
        grid.HideSelection = false;
        grid.BorderStyle = BorderStyle.None;
        grid.BackColor = surface; grid.ForeColor = ink;
        grid.CheckBoxes = true;
        grid.ShowItemToolTips = true;
        grid.MultiSelect = false;

        grid.ItemChecked += (o, e) =>
        {
            if (!rendering && e.Item.Tag is AppRow)
            {
                string p = ((AppRow)e.Item.Tag).Path;
                if (e.Item.Checked)
                    checkedPaths.Add(p);
                else
                    checkedPaths.Remove(p);
            }
        };
        grid.DoubleClick += (o, e) =>
        {
            if (grid.SelectedItems.Count > 0)
                MessageBox.Show(grid.SelectedItems[0].ToolTipText, "详细信息");
        };
        status.Dock = DockStyle.Bottom;
        status.Height = 33;
        status.TextAlign = ContentAlignment.MiddleLeft;
        status.ForeColor = muted;
        status.AutoEllipsis = true;
        main.Controls.AddRange(new Control[] { grid, status, bar, header });
        Controls.Add(main);
        Controls.Add(nav);
        tray.Text = "DeskPilot";
        tray.Icon = Icon;
        tray.ContextMenuStrip = new ContextMenuStrip();
        tray.ContextMenuStrip.Items.Add("打开工作台", null, (s, e) => Reveal());
        tray.ContextMenuStrip.Items.Add("关闭游戏模式", null, (s, e) => Safe(() => End(false)));
        tray.ContextMenuStrip.Items.Add("一键恢复", null, (s, e) => Safe(() => End(true)));
        tray.ContextMenuStrip.Items.Add("退出并解除限制", null,
                                        (s, e) =>
                                        {
                                            quit = true;
                                            Close();
                                        });
        tray.MouseClick += (o, e) =>
        {
            if (e.Button == MouseButtons.Left)
                Reveal();
        };
        tray.Visible = true;
        FormClosing += (o, e) =>
        {
            Safe(Remember);
            if (!quit &&
                (e.CloseReason == CloseReason.UserClosing || e.CloseReason == CloseReason.TaskManagerClosing))
            {
                e.Cancel = true;
                Hide();
            }
        };
        FormClosed += (o, e) =>
        {
            tick.Stop();
            tray.Dispose();
        };
        next = DateTime.Now.AddMinutes(cfg.Minutes);
        pressure = DateTime.Now.AddMinutes(5);
        tick.Tick += (o, e) => Safe(Pulse);
        LayoutWindow();
        engine.Discover();
        Switch(0);
        tick.Start();
    }

    internal static int SmokeTest()
    {
        // The real executable can be tested with temporary settings, no UI focus
        // and no real registry/process mutations or singleton contact.
        string tmp = Path.Combine(Path.GetTempPath(), "DeskPilot-Smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        Preferences.Dir = tmp;
        try
        {
            using (var f = new MainForm(new Preferences()))
            {
                f.tray.Visible = false;
                f.ShowInTaskbar = false;
                f.Opacity = 0;
                f.Show();
                Application.DoEvents();
                bool valid = f.page == 0 && f.grid.Items.Count == 0 &&
                             f.actions.ContainsKey("添加") && f.actions.ContainsKey("导入") &&
                             !f.actions.ContainsKey("扫描目录") && f.cfg.Custom.Count == 0 &&
                             !f.cfg.Auto && !f.cfg.Advanced;
                f.quit = true;
                f.Close();
                return valid ? 0 : 3;
            }
        }
        catch (Exception)
        {
            return 2;
        }
        finally
        {
            if (Directory.Exists(tmp))
                Directory.Delete(tmp, true);
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x8104)
        {
            Reveal();
            return;
        }
        base.WndProc(ref m);
    }
    void Reveal()
    {
        Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Activate();
    }
    void Safe(Action a)
    {
        try
        {
            a();
        }
        catch (Exception e)
        {
            status.Text = "未完成 · " + e.Message;
            status.AccessibleDescription = e.Message;
            cfg.Log("操作失败 " + e.GetType().Name);
        }
    }
    Button Btn(string text, Action act)
    {
        var b = new Button { Text = text,
                             BackColor = surface,
                             ForeColor = ink,
                             AutoSize = true,
                             FlatStyle = FlatStyle.Flat,
                             Height = 32,
                             MinimumSize = new Size(65, 30),
                             Padding = new Padding(5, 1, 5, 1),
                             Cursor = Cursors.Hand };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (o, e) => Safe(act);
        return b;
    }
    void Add(string text, Action act, bool primary = false)
    {
        var b = Btn(text, act);
        if (primary)
        {
            b.BackColor = green;
            b.ForeColor = Color.White;
        }
        actions[text] = b;
        bar.Controls.Add(b);
    }
    void Enable(string text, bool state)
    {
        if (actions.ContainsKey(text))
            actions[text].Enabled = state;
    }
    void Buttons()
    {
        bool game = engine.Active != null;
        Enable("启动游戏模式", !game && !ending && !optimizing && cfg.Restore.Count == 0);
        Enable("关闭游戏模式", game);
        Enable("一键恢复", !ending && (game || cfg.Restore.Count > 0));
        Enable("恢复勾选", !game && !ending && cfg.Restore.Count > 0);
        Enable("放弃清单", !game && !ending && cfg.Restore.Count > 0);
        Enable("一键优化", !game && !optimizing && !ending);
        games.Enabled = !game && !ending;
        foreach (string key in new[] { "批量分组", "AI 待审", "唤醒", "休眠", "移除游戏", "添加", "编辑",
                                       "移除", "导入", "扫描目录", "恢复隐藏", "添加本地服务" })
            Enable(key, !game && !ending);
        foreach (string n in new[] { "添加游戏", "退出并临时禁用", "仅退出", "保留运行", "启动", "关闭",
                                     "禁用", "解除禁用", "切换自启动", "卸载所选" })
            Enable(n, !game && !ending);
        tray.Text = game ? "DeskPilot · 游戏模式中" : "DeskPilot";
    }
    void Switch(int index)
    {
        if (index == 4 && !cfg.Advanced)
            return;
        page = index;
        title.Text = names[index];
        search.Clear();
        checkedPaths.Clear();
        for (int i = 0; i < tabs.Count; i++)
            tabs[i].BackColor = i == index ? green : navy;
        actions.Clear();
        bar.Controls.Clear();
        bar.Height = index == 2 || index == 0 ? 92 : 50;
        if (index < 2)
            Add("全选", () =>
                        {
                            foreach (ListViewItem row in grid.Items)
                                row.Checked = true;
                        });
        if (index < 2)
            Add("清空", () =>
                        {
                            checkedPaths.Clear();
                            Render();
                        });
        if (index == 0)
        {
            Add("启动", () => Apply("start"), true);
            Add("关闭", () => Apply("close"));
            Add("禁用", () => Apply("block"));
            Add("解除禁用", () => Apply("unblock"));

            Add("切换自启动", () => Apply("run"));
            Add("添加", () => EditItem(true));
            Add("编辑", () => EditItem(false));
            Add("移除", RemoveItem);
            Add("导入", ImportEntries);
            Add("AI 待审", AiDraft);
            Add("选中整组", SelectGroup);
            Add("批量分组", GroupSelected);
            Add("AI 指南", Guide);
            
            Add("日志", LogView);
        }
        else if (index == 1)
        {
            Add("一键优化", () => Optimize(false), true);
            Add("保留", () => Apply("keep"));
            Add("取消保留", () => Apply("unkeep"));
            Add("高级设置", Settings);
            Add("日志", LogView);
        }
        else if (index == 2)
        {
            bar.Controls.Add(games);
            Add("添加游戏", () => Browse(true));
            Add("移除游戏", () =>
                            {
                                var g = games.SelectedItem as Game;
                                if (g == null || !cfg.Games.Contains(g.Target))
                                    throw new InvalidOperationException("只能移除手动添加的游戏。");
                                cfg.Games.Remove(g.Target);
                                cfg.Save();
                                Reload();
                            });
            Add("启动游戏模式", Begin, true);
            Add("关闭游戏模式", () => End(false));
            Add("一键恢复", () => End(true));
            Add("恢复勾选", () =>
                            {
                                var scope = new HashSet<string>(grid.Items.Cast<ListViewItem>()
                                                                    .Where(i => i.Checked)
                                                                    .Select(i => ((AppRow)i.Tag).Path)
                                                                    .Where(cfg.Restore.Contains));
                                if (scope.Count == 0)
                                    throw new InvalidOperationException("请勾选待恢复项");
                                End(true, scope);
                            });
            bar.SetFlowBreak(actions["一键恢复"], true);
            Add("全选", () =>
                        {
                            foreach (ListViewItem row in grid.Items)
                                row.Checked = true;
                        });
            Add("清空", () =>
                        {
                            checkedPaths.Clear();
                            Render();
                        });
            Add("退出并临时禁用", () => Apply("gameblock"));
            Add("仅退出", () => Apply("gameallow"));
            Add("保留运行", () => Apply("gamekeep"));
            Add("放弃清单", () =>
                            {
                                if (Ask("放弃未恢复的清单？不会删除软件。"))
                                {
                                    cfg.Restore.Clear();
                                    cfg.Save();
                                    Reload();
                                }
                            });
        }
        else if (index == 3)
        {
            Add("核对登记应用的卸载信息", CheckUninstall, true);
            Add("卸载所选", Uninstall);
        }
        else
        {
            Add("重新检测", Reload, true);
            Add("配置来源", AttachMcp);
            Add("唤醒", () => Service("wake"), true);
            Add("休眠", () => Service("sleep"));
            Add("切换保留", () => Service("keep"));
            Add("编辑标签", () => ChangeServer(false));
            Add("隐藏", () => ChangeServer(true));
            Add("重置别名与隐藏", () =>
                                  {
                                      if (Ask("重置全部 MCP 别名、分组备注与隐藏设置？保留配置来源。"))
                                      {
                                          cfg.Aliases.Clear();
                                          cfg.ServerLabels.Clear();
                                          cfg.Save();
                                          Reload();
                                      }
                                  });
            Add("添加本地服务", () =>
                                { EditItem(true); });
        }
        FitBar();
        Reload();
    }
    void Reload()
    {
        if (page < 3)
            apps = engine.Scan().Values.OrderByDescending(x => x.Bytes).ToList();
        if (page == 2)
        {
            var prior = engine.Active ?? games.SelectedItem as Game;
            var list = Discovery.Games(cfg.Games);
            list.Add(new Game { Name = "只优化，不启动游戏", Source = "手动", Target = "", Folder = "" });
            games.DataSource = list;
            games.SelectedItem =
                list.FirstOrDefault(x => prior != null && x.Target == prior.Target) ?? list[0];
        }
        if (page == 3)
            packages = new List<Package>();
        if (page == 4 && cfg.Advanced)
            servers = Discovery.Servers("", "", cfg.McpFiles, true);
        Render();
        Buttons();
    }
    void CheckUninstall()
    {
        var registered = new HashSet<string>(cfg.Custom.Where(x => !x.Managed && x.Kind != "MCP 配置")
            .Select(x => x.Path), StringComparer.OrdinalIgnoreCase);
        if (registered.Count == 0) { status.Text = "请先手动添加需要管理的应用。"; return; }
        if (!Ask("仅核对已登记应用的 Windows 卸载信息；不会卸载或修改任何内容。继续？")) return;
        packages = Discovery.Packages().Where(x => {
            try {
                string icon = System.Text.RegularExpressions.Regex.Replace(x.Icon ?? "", @",\s*-?\d+$", "").Trim('"');
                return Discovery.Local(icon) && registered.Contains(Engine.Key(icon));
            } catch (Exception) { return false; }
        }).ToList();
        Render();
        status.Text = packages.Count == 0 ? "未找到唯一的已登记卸载入口；请使用 Windows 设置手动核对。" :
            "已核对 " + packages.Count + " 项；卸载仍须再次确认。";
    }
    void Row(object tag, string tip, params string[] cells)
    {
        var app = tag as AppRow;
        var entry = app != null     ? engine.Get(app.Path)
                    : tag is Server ? cfg.Label((Server)tag)
                                    : tag as Entry;
        string group = entry == null ? "" : entry.Group ?? "";
        if (entry != null)
            tip = (group == "" ? "" : group + " · ") + entry.Note + "\n" + tip;
        string corpus = String.Join(" ", cells) + " " + tip;
        if (search.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Any(word => corpus.IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0))
            return;
        var item = new ListViewItem(
            cells) { Tag = tag, ToolTipText = tip,
                     BackColor = grid.Items.Count % 2 == 0 ? surface : Color.FromArgb(31, 49, 68), ForeColor = ink };
        if (tag is AppRow)
            item.Checked = checkedPaths.Contains(((AppRow)tag).Path);
        if (entry != null)
        {
            item.ImageIndex = IconFor(entry.Path);
            if ((page == 0 || page == 4) && group != "")
            {
                string key = "g:" + group.ToLowerInvariant();
                if (grid.Groups[key] == null)
                    grid.Groups.Add(key, group);
                item.Group = grid.Groups[key];
            }
            else if (page == 0 || page == 4)
                item.Group = grid.Groups["base"];
        }
        else if (page == 4)
            item.Group = grid.Groups["base"];
        grid.Items.Add(item);
    }
    void Render()
    {
        if (page < 0)
            return;
        rendering = true;
        grid.BeginUpdate();
        try
        {
            grid.Clear();
            grid.Groups.Clear();
            grid.ShowGroups = page == 0 || page == 4;
            if (grid.ShowGroups)
            {
                foreach (var groupName in cfg.Custom
                             .Concat(page == 4 ? cfg.ServerLabels.Values.AsEnumerable()
                                               : Enumerable.Empty<Entry>())
                             .Where(x => page == 4 ? x.Kind.StartsWith("MCP")
                                                   : cfg.Advanced || x.Kind != "MCP")
                             .Select(x => x.Group)
                             .Where(x => !String.IsNullOrWhiteSpace(x))
                             .Distinct(StringComparer.OrdinalIgnoreCase)
                             .OrderBy(x => x))
                    grid.Groups.Add("g:" + groupName.ToLowerInvariant(), groupName);
                grid.Groups.Add("base", page == 4 ? "宿主配置与未分组服务" : "未分组");
                grid.ShowGroups = grid.Groups.Count > 1;
            }
            grid.CheckBoxes = page < 3;
            string[] cols = page == 3   ? new[] { "已安装软件", "版本", "发布者" }
                            : page == 4 ? new[] { "服务名称", "客户端", "配置类型" }
                                        : new[] { "应用",
                                                  "类型",
                                                  "状态",
                                                  "工作集",
                                                  page == 2   ? "游戏策略"
                                                  : page == 1 ? "优化策略"
                                                              : "管理方式",
                                                  page == 2   ? "恢复清单"
                                                  : page == 1 ? "窗口"
                                                              : "本工具自启" };
            int[] widths = page >= 3 ? new[] { Math.Max(240, grid.Width - 485), 165, 290 }
                                     : new[] { Math.Max(180, grid.Width - 644), 95, 100, 110, 164, 140 };
            for (int i = 0; i < cols.Length; i++)
                grid.Columns.Add(cols[i], widths[i]);
            if (page == 3)
                foreach (var x in packages)
                    Row(x, x.Name + " · " + x.Publisher, x.Name, x.Version, x.Publisher);
            else if (page == 4)
            {
                foreach (var x in servers)
                {
                    string alias;
                    if (!cfg.Aliases.TryGetValue(x.File + "|" + x.Name, out alias))
                        alias = cfg.Label(x) == null ? x.Name : cfg.Label(x).Name;
                    if (alias != "")
                        Row(x, x.File + " · " + x.Name, alias, x.Host, x.Type + " · 未探测");
                }
                foreach (var e in cfg.Custom.Where(x => x.Kind == "MCP"))
                    Row(e, e.Path, e.Name, "手动 · " + (cfg.Keep.Contains(e.Path) ? "保留" : "可休眠"),
                        engine.ServiceState(e.Path));
            }
            else
                foreach (var a in apps.OrderBy(
                             a => page == 0 && String.IsNullOrEmpty(engine.Get(a.Path).Group) ? 1 : 0))
                {
                    string p = a.Path;
                    bool run = a.Pids.Count > 0;
                    if ((page == 1 && !run) || (page == 2 && (a.Kind == "脚本" || a.Kind == "MCP")))
                        continue;
                    string rule;
                    cfg.Rules.TryGetValue(p, out rule);
                    Row(a,
                        p + "\n" + a.Source + " · " + a.Pids.Count + " 个进程 · 私有提交 " +
                            Math.Round(a.Private / 1048576d) + " MB",
                        a.Name, a.Kind, a.State, Math.Round(a.Bytes / 1048576d) + " MB",
                        page == 2   ? (rule == "block"   ? "退出并临时禁用"
                                       : rule == "allow" ? "仅退出"
                                                         : "保留运行")
                        : page == 1 ? (cfg.Keep.Contains(p) ? "保留" : "手动")
                                    : (cfg.Blocked.Contains(p) ? "已禁用" : "正常"),
                        page == 2   ? (cfg.Restore.Contains(p) ? "待恢复" : "—")
                        : page == 1 ? (a.Visible ? "可见" : "后台")
                                    : (a.Startup ? "已开启" : "未开启"));
                }
            sub.Text = new[] { "只管理手动登记的条目。点添加/导入，勾选后确认执行。",
                               "只回收后台工作集，不退出应用。未勾选时优化全部符合条件的后台应用。",
                               "勾选应用并设置策略。关闭模式会请求退出本次游戏，一键恢复还会重开之前的软件。",
                               "单选软件并核对卸载命令。卸载由该软件自己的卸载程序执行。",
                               "选择手动服务后可休眠或唤醒。配置项只读。双击查看备注与来源。" }[page];
            if (page == 1)
            {
                var m = Engine.Memory();
                sub.Text = String.Format(
                    "可用 {0:F1} / {1:F1} GB   ·   已提交 {2:F1} GB   ·   {3}   ·   低可用阈值 {4}%",
                    m.available / 1073741824d, m.total / 1073741824d, (m.swap - m.freeSwap) / 1073741824d,
                    cfg.Auto ? "每 " + cfg.Minutes + " 分钟" : "定时关闭", cfg.Threshold);
            }
            status.Text =
                engine.Notice != ""
                    ? engine.Notice
                    : grid.Items.Count + " 项   ·   " +
                          (engine.Active != null   ? "游戏模式中，已拦截 " + engine.Hits + " 次"
                           : cfg.Restore.Count > 0 ? "待恢复 " + cfg.Restore.Count + " 项，请前往游戏模式处理"
                                                   : "关闭窗口后可从系统托盘重新打开");
        }
        finally
        {
            grid.EndUpdate();
            FitColumns();
            rendering = false;
        }
    }

    bool Ask(string msg)
    {
        return MessageBox.Show(this, msg, "DeskPilot", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning,
                               MessageBoxDefaultButton.Button2) == DialogResult.OK;
    }
    static void Put(List<string> list, string p, bool yes)
    {
        list.Remove(p);
        if (yes)
            list.Add(p);
    }
    void Apply(string op)
    {
        var rows = grid.Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => (AppRow)i.Tag).ToList();
        if (rows.Count == 0)
        {
            status.Text = "请先勾选应用";
            return;
        }
        if (rows.Any(a => engine.Get(a.Path).Managed) &&
            (op == "run" || op == "block" || op.StartsWith("game")))
            throw new InvalidOperationException(
                "脚本与手动 MCP 不支持自启、临时禁用或持续拦截。未执行本批操作。");
        if (op == "run" &&
            rows.Any(a => !a.Startup && (engine.Get(a.Path).Args != "" || engine.Get(a.Path).Work != "" ||
                                         cfg.Blocked.Contains(a.Path))))
            throw new InvalidOperationException("仅普通、未禁用、无自定义参数和目录的 EXE 可设置自启。");
        if (op == "start" &&
            !Review("核对启动项，脚本将执行本地代码",
                    String.Join("\n", rows.Select(a => a.Path + " " + engine.Get(a.Path).Args + "\n解释器 " +
                                                       engine.Get(a.Path).Host + " · 工作目录 " +
                                                       engine.Get(a.Path).Work)),
                    true))
            return;
        if ((op == "block" || op == "close" || op == "run") &&
            !Ask((op == "run"     ? "切换当前用户的 DeskPilot 自启动项"
                  : op == "block" ? "按完整路径强退当前用户本会话的全部匹配实例，工作台运行期间持续拦截。未" +
                                        "保存内容可能丢失"
                                  : "请求退出普通程序，直接结束本次启动的脚本或服务，未保存内容可能丢失") +
                 "\n" + String.Join("、", rows.Select(x => x.Name).Take(15)) + "  等 " + rows.Count +
                 " 项"))
            return;
        var failed = new List<string>();
        foreach (var a in rows)
        {
            string p = a.Path;
            try
            {
                if (op == "start")
                {
                    if (!cfg.Blocked.Contains(p))
                        engine.OpenEntry(p);
                    else
                        failed.Add(a.Name);
                }
                if (op == "close")
                    engine.StopEntry(p);
                if (op == "block" && !Engine.Eligible(p))
                    throw new InvalidOperationException("无效路径，未禁用");
                if (op == "block" || op == "unblock")
                    Put(cfg.Blocked, p, op == "block");
                if (op == "keep" || op == "unkeep")
                    Put(cfg.Keep, p, op == "keep");
                if (op == "run")
                    Engine.SetStartup(p, !a.Startup);
                if (op.StartsWith("game"))
                    cfg.Rules[p] = op.Substring(4);
                if (op != "close")
                    Put(cfg.Apps, p, true);
            }
            catch (Exception ex)
            {
                failed.Add(a.Name + " " + ex.Message);
            }
        }
        cfg.Save();
        cfg.Log(op + " 目标 " + rows.Count + " 失败 " + failed.Count);
        checkedPaths.Clear();
        Reload();
        if (failed.Count > 0)
            Review("部分操作未执行", String.Join("\n", failed), false);
    }
    void Browse(bool game)
    {
        using (var box = new OpenFileDialog { Filter = "Windows 程序|*.exe", CheckFileExists = true })
        {
            if (box.ShowDialog() != DialogResult.OK)
                return;
            string path = Engine.Key(box.FileName);
            if (!Engine.Eligible(path))
                throw new InvalidOperationException("请选取普通应用程序。");
            Put(game ? cfg.Games : cfg.Apps, path, true);
            cfg.Save();
            Reload();
            if (game)
                games.SelectedItem = games.Items.Cast<Game>().First(x => x.Target == path);
        }
    }
    void Delay(int ms, Action act)
    {
        var t = new Timer { Interval = ms };
        t.Tick += (o, e) =>
        {
            t.Stop();
            t.Dispose();
            Safe(act);
        };
        t.Start();
    }
    void Begin()
    {
        var game = games.SelectedItem as Game;
        if (game == null || engine.Active != null)
            return;
        if (!String.IsNullOrEmpty(game.Target) && Discovery.Local(game.Target) &&
            cfg.Blocked.Contains(Engine.Key(game.Target)))
        {
            status.Text = "该游戏已在启动管理中禁用，请先解除禁用。";
            return;
        }
        var preview = engine.Preview(game);
        if (!Review("启动游戏模式 · 操作预览",
                    game.Name + "\n" + game.Target +
                        ("\n请先保存数据，4 " +
                         "秒后强制退出未关闭的目标。临时禁用也包括尚未启动的软件。\n未列出的程序保留。请检" +
                         "查远程工具及游戏依赖。\n\n") +
                        String.Join("\n", preview),
                    true))
            return;
        engine.Begin(game, preview);
        cfg.Log("游戏模式启动 · 待恢复 " + cfg.Restore.Count);
        starting = true;
        checkedPaths.Clear();
        Buttons();
        status.Text = "清单已保存，正在退出应用。现在可以取消。";
        launchTimer = new Timer { Interval = 4000 };
        launchTimer.Tick += (o, e) =>
        {
            launchTimer.Stop();
            launchTimer.Dispose();
            starting = false;
            try
            {
                engine.Launch();
                Reload();
            }
            catch (Exception ex)
            {
                engine.Active = null;
                Buttons();
                status.Text = "启动失败，限制已解除 · " + ex.Message;
            }
        };
        launchTimer.Start();
    }
    void End(bool recover, HashSet<string> scope = null)
    {
        if (ending || (!recover && engine.Active == null))
            return;
        if (starting)
        {
            launchTimer.Stop();
            launchTimer.Dispose();
            starting = false;
        }
        ending = true;
        List<Process> procs;
        try
        {
            procs = engine.End(paths => Review("已解除限制 · 是否请求关闭这些新窗口？",
                                               "平台目录也可能包含其他程序。取消会保留全部窗口。\n" +
                                                   String.Join("\n", paths),
                                               true));
        }
        catch
        {
            ending = false;
            Buttons();
            throw;
        }
        Buttons();
        status.Text = "已解除临时限制，正在处理本次游戏。";
        Delay(procs.Count == 0 ? 100 : 5000,
              () =>
              {
                  int left = 0;
                  foreach (var p in procs)
                      using (p)
                      try
                      {
                          if (!p.HasExited)
                              left++;
                      }
                      catch (Exception)
                      {
                      }
                  try
                  {
                      if (recover)
                          engine.Restore(scope);
                  }
                  finally
                  {
                      Delay(recover ? 2000 : 100, () =>
                                                  {
                                                      ending = false;
                                                      Buttons();
                                                      engine.Verify();
                                                      cfg.Log("游戏模式结束 · 剩余 " + cfg.Restore.Count);
                                                      Reload();
                                                      if (left > 0)
                                                          status.Text =
                                                              "已请求退出，请在游戏内确认。剩余恢复项 " +
                                                              cfg.Restore.Count;
                                                  });
                  }
              });
    }
    void Pulse()
    {
        var now = DateTime.Now;
        if (!starting)
            engine.Guard();
        var mem = Engine.Memory();
        memory.Text = "内存  " + mem.percent + "%";
        if (engine.Active == null && !ending && !optimizing)
        {
            if (Engine.Due(cfg, now, next, pressure, mem.percent))
                Optimize(true);
            else if (cfg.Advanced && cfg.McpPressure && mem.percent >= 85 && now >= pressure)
            {
                pressure = now.AddMinutes(5);
                int trimmed = engine.Trim(
                    new HashSet<string>(cfg.Custom.Where(e => e.Kind == "MCP").Select(e => e.Path)), true);
                cfg.Log("MCP 压力保护 · 回收 " + trimmed + " 忙碌跳过 " + engine.BusySkipped + " 失败 " +
                        engine.TrimErrors);
            }
        }
        if (++refresh % 8 == 0 && Visible && WindowState != FormWindowState.Minimized && page < 3 &&
            !starting && !ending && !optimizing && checkedPaths.Count == 0 && !games.DroppedDown)
        {
            int top = grid.ShowGroups || grid.TopItem == null ? 0 : grid.TopItem.Index;
            apps = engine.Scan().Values.OrderByDescending(x => x.Bytes).ToList();
            Render();
            if (!grid.ShowGroups && grid.Items.Count > top)
                grid.TopItem = grid.Items[top];
        }
    }
    void Optimize(bool automatic)
    {
        if (optimizing || engine.Active != null || ending)
            return;
        var before = Engine.Memory().available;
        var targets = automatic ? new HashSet<string>(engine.Scan().Keys)
                                : new HashSet<string>(grid.Items.Cast<ListViewItem>()
                                                          .Where(i => checkedPaths.Count == 0 || i.Checked)
                                                          .Select(i => ((AppRow)i.Tag).Path));
        if (!automatic && targets.Count == 0 && checkedPaths.Count > 0)
            throw new InvalidOperationException("勾选的应用已被过滤，请清空后重选");
        int n = engine.Trim(targets, false, !automatic || Engine.Memory().percent >= 85);
        next = DateTime.Now.AddMinutes(cfg.Minutes);
        pressure = DateTime.Now.AddMinutes(5);
        Action<string> done = detail =>
        {
            optimizing = false;
            Buttons();
            status.Text = (automatic ? "自动" : "手动") + "优化 · 已处理 " + n +
                          " 个进程，整机可用内存变化 " +
                          Math.Round(((double)Engine.Memory().available - before) / 1048576d) + " MB   " +
                          detail + " · 忙碌跳过 " + engine.BusySkipped + " · 失败 " + engine.TrimErrors;
            cfg.Log(status.Text);
        };
        if (automatic || cfg.Areas == 0)
        {
            done("");
            return;
        }
        optimizing = true;
        Buttons();
        try
        {
            var child = Process.Start(
                new ProcessStartInfo(Application.ExecutablePath,
                                     "--reclaim " + cfg.Areas) { Verb = "runas", UseShellExecute = true });
            var wait = new Timer { Interval = 500 };
            wait.Tick += (o, e) =>
            {
                if (!child.HasExited)
                    return;
                wait.Stop();
                wait.Dispose();
                int code = child.ExitCode;
                child.Dispose();
                done(code == 0 ? "系统回收完成" : "系统回收未全部完成 · " + code);
            };
            wait.Start();
        }
        catch (Exception)
        {
            done("系统回收已取消或授权失败");
        }
    }
    void Settings()
    {
        using (var dialog =
                   new Form { AutoScroll = true, Text = "高级选项", Font = Font,
                              ClientSize = new Size(540, 470), StartPosition = FormStartPosition.CenterParent,
                              FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false,
                              MinimizeBox = false })
        {
            var auto = new CheckBox { Text = "定时优化后台工作集，每", Checked = cfg.Auto, Left = 24,
                                      Top = 22, Width = 210 };
            var minutes = new NumericUpDown { Minimum = 1, Maximum = 1440, Value = cfg.Minutes,
                                              Left = 240,  Top = 22,       Width = 80 };
            var threshold = new NumericUpDown { Minimum = 0, Maximum = 90, Value = cfg.Threshold,
                                                Left = 240,  Top = 63,     Width = 80 };
            var advanced = new CheckBox { Text = "显示 MCP 管理（宿主配置只读，按需扫描）",
                                          Checked = cfg.Advanced, Left = 24, Top = 352, Width = 470 };
            var sections =
                new CheckedListBox { Left = 24, Top = 155, Width = 485, Height = 190, CheckOnClick = true };
            string[] labels = { "合并相同页面",   "刷新已修改文件缓存（磁盘写入）",
                                "写回已修改页面", "注册表缓存",
                                "全部待机缓存",   "低优先级待机缓存",
                                "系统文件缓存" };
            for (int i = 0; i < labels.Length; i++)
                sections.Items.Add(labels[i], (cfg.Areas & (1 << i)) != 0);
            sections.ItemCheck += (o, e) =>
            {
                if (e.NewValue == CheckState.Checked && (e.Index == 4 || e.Index == 5))
                    sections.SetItemChecked(9 - e.Index, false);
            };
            var mcpProtect = new CheckBox { Text = "MCP 压力保护（占用 ≥ 85%，仅本次托管）",
                                            Checked = cfg.McpPressure, Left = 24, Top = 380, Width = 460 };
            dialog.Controls.Add(mcpProtect);
            var save = Btn("保存设置", () => dialog.DialogResult = DialogResult.OK);
            save.Location = new Point(405, 410);
            dialog.Controls.AddRange(new Control[] {
                auto, minutes, threshold, advanced, sections, save,
                new Label { Left = 333, Top = 25, Width = 170, Text = "分钟" },
                new Label { Left = 24, Top = 66, Width = 210, Text = "可用内存低于此比例时优化" },
                new Label { Left = 333, Top = 66, Width = 190, Text = "%   0 关闭，冷却 5 分钟" },
                new Label {
                    Left = 24, Top = 105, Width = 490, Height = 48,
                    Text =
                        ("手动一键优化附加项 · " +
                         "需管理员授权，可能短暂卡顿。\\n全部取消可仅优化后台进程。自动优化不弹出授权窗口。")
                            .Replace("\\n", "\n")
                }
            });
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            if (!advanced.Checked && cfg.Custom.Any(x => x.Kind == "MCP" && engine.Owned(x.Path)))
                throw new InvalidOperationException("请先停止本次托管的服务");
            cfg.Auto = auto.Checked;
            cfg.Minutes = (int)minutes.Value;
            cfg.Threshold = (int)threshold.Value;
            cfg.Advanced = advanced.Checked;
            cfg.McpPressure = cfg.Advanced && mcpProtect.Checked;
            cfg.Areas = 0;
            foreach (int i in sections.CheckedIndices)
                cfg.Areas |= 1 << i;
            cfg.Save();
            next = DateTime.Now.AddMinutes(cfg.Minutes);
            tabs[4].Visible = cfg.Advanced;
            if (!cfg.Advanced)
            {
                servers.Clear();
                if (page == 4)
                    Switch(0);
            }
            Reload();
            status.Text = "高级选项已保存";
        }
    }
    void Uninstall()
    {
        if (grid.SelectedItems.Count != 1)
        {
            status.Text = "请单击选择一个软件";
            return;
        }
        var item = (Package)grid.SelectedItems[0].Tag;
        var plan = Safety.UninstallPlan(item.Command);
        if (!Ask("请核对可信的卸载程序及参数。可能删除个人数据。\n" + item.Name + "\n" + item.Publisher +
                 "\n" + plan.FileName + " " + plan.Arguments))
            return;
        Process.Start(plan);
        cfg.Log("已请求交互式卸载，结果需刷新核实");
        status.Text = "已交给卸载程序，完成后请刷新。";
    }
}
}
