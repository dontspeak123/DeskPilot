using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Drawing;
using System.Collections.Generic;
namespace DeskPilot
{
public partial class MainForm
{
    const string caption = "DeskPilot · Manual RC";
    T Current<T>()
        where T : class
    {
        if (grid.SelectedItems.Count != 1 || !(grid.SelectedItems[0].Tag is T))
            throw new InvalidOperationException("请先单击选择一行");
        return (T)grid.SelectedItems[0].Tag;
    }
    void Remember()
    {
        if (WindowState == FormWindowState.Minimized)
            return;
        var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        cfg.Width = bounds.Width;
        cfg.Height = bounds.Height;
        cfg.X = bounds.X;
        cfg.Y = bounds.Y;
        cfg.Maximized = WindowState == FormWindowState.Maximized;
        cfg.Save();
    }
    void LayoutWindow()
    {
        var rect = new Rectangle(cfg.X, cfg.Y, cfg.Width, cfg.Height);
        var screen = cfg.Width > 0 ? Screen.FromRectangle(rect) : Screen.PrimaryScreen;
        var area = screen.WorkingArea;
        MinimumSize = new Size(Math.Min(850, area.Width), Math.Min(605, area.Height));
        Size = new Size(Math.Min(area.Width, cfg.Width > 0 ? cfg.Width : Width),
                        Math.Min(area.Height, cfg.Height > 0 ? cfg.Height : Height));
        if (cfg.Width > 0)
        {
            StartPosition = FormStartPosition.Manual;
            Location = new Point(Math.Max(area.Left, Math.Min(cfg.X, area.Right - Width)),
                                 Math.Max(area.Top, Math.Min(cfg.Y, area.Bottom - Height)));
        }
        if (cfg.Maximized)
            WindowState = FormWindowState.Maximized;
        ResizeEnd += (o, e) => Safe(Remember);
        nav.AutoScroll = true;
        bar.Resize += (o, e) => FitBar();
        grid.Resize += (o, e) => FitColumns();
    }
    bool fitting;
    void FitColumns()
    {
        if (fitting || grid.Columns.Count != 6)
            return;
        fitting = true;
        try
        {
            int width = grid.ClientSize.Width - 20;
            int[] sizes = width < 820 ? new[] { 66, 87, 74, 126, 88 } : new[] { 95, 105, 110, 164, 140 };
            for (int i = 0; i < sizes.Length; i++)
                grid.Columns[i + 1].Width = sizes[i];
            grid.Columns[0].Width = Math.Max(144, width - sizes.Sum());
        }
        finally
        {
            fitting = false;
        }
    }
    void FitBar()
    {
        if (bar.ClientSize.Width < 100)
            return;
        int h = bar.GetPreferredSize(new Size(bar.ClientSize.Width - 20, 0)).Height;
        bar.Height = Math.Min(188, Math.Max(48, h + 6));
    }
    bool Review(string heading, string text, bool confirm)
    {
        using (var d = new Form { Text = heading, Size = new Size(720, 480), MinimumSize = new Size(450, 300),
                                  Font = Font, StartPosition = FormStartPosition.CenterParent })
        {
            var box = new TextBox { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
                                    Dock = DockStyle.Fill,
                                    Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n") };
            var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56,
                                               FlowDirection = FlowDirection.RightToLeft };
            var cancel = Btn(confirm ? "取消" : "关闭", () => d.DialogResult = DialogResult.Cancel);
            d.CancelButton = cancel;
            footer.Controls.Add(cancel);
            if (confirm)
                footer.Controls.Add(Btn("确认执行", () => d.DialogResult = DialogResult.OK));
            d.Controls.Add(box);
            d.Controls.Add(footer);
            return d.ShowDialog(this) == DialogResult.OK;
        }
    }
    void EditItem(bool add)
    {
        var old = add ? null : Current<AppRow>();
        var item = add ? new Entry() : engine.Get(old.Path);
        using (var dialog =
                   new Form { Text = add ? "添加入口" : "编辑入口", Font = Font, Size = new Size(655, 555),
                              StartPosition = FormStartPosition.CenterParent, AutoScroll = true })
        {
            var fields = new List<TextBox>();
            string[] labels = { "名称", "文件路径", "启动参数", "工作目录", "解释器 EXE" };
            string[] values = { add ? "" : old.Name, item.Path, item.Args, item.Work, item.Host };
            for (int i = 0; i < labels.Length; i++)
            {
                int j = i;
                var field = new TextBox { Left = 131, Top = 20 + i * 46, Width = 385, Text = values[i] };
                dialog.Controls.Add(
                    new Label { Text = labels[i], Left = 18, Top = field.Top + 3, Width = 110 });
                fields.Add(field);
                dialog.Controls.Add(field);
                if (i == 1 || i == 3 || i == 4)
                {
                    var pick =
                        Btn("浏览",
                            () =>
                            {
                                if (j == 3)
                                {
                                    using (var f = new FolderBrowserDialog()) if (f.ShowDialog() ==
                                                                                  DialogResult.OK)
                                        field.Text = f.SelectedPath;
                                }
                                else
                                    using (var f = new OpenFileDialog {
                                        Filter = j == 4 ? "解释器|*.exe"
                                                        : "程序或脚本|*.exe;*.ps1;*.cmd;*.bat;*.py;*.js;*.vbs"
                                    }) if (f.ShowDialog() == DialogResult.OK) field.Text = f.FileName;
                            });
                    pick.Location = new Point(525, field.Top - 4);
                    dialog.Controls.Add(pick);
                }
            }
            var kind = new ComboBox { Left = 131, Top = 255, Width = 235,
                                      DropDownStyle = ComboBoxStyle.DropDownList };
            kind.Items.AddRange(new object[] { "软件", "便携程序", "脚本" });
            if (cfg.Advanced)
                kind.Items.Add("MCP");
            kind.SelectedItem = item.Kind;
            if (kind.SelectedIndex < 0)
                kind.SelectedIndex = 0;
            if (page == 4)
                kind.SelectedItem = "MCP";
            dialog.Controls.Add(kind);
            var group = new TextBox { Left = 131, Top = 295, Width = 385, Text = item.Group, MaxLength = 60 };
            var note = new TextBox { Left = 131, Top = 335, Width = 385, Text = item.Note, MaxLength = 300 };
            dialog.Controls.AddRange(new Control[] { group, note,
                                                     new Label { Text = "分组", Left = 18, Top = 298 },
                                                     new Label { Text = "用途备注", Left = 18, Top = 338 } });
            dialog.Controls.Add(new Label { Left = 18, Top = 258, Text = "类型" });
            dialog.Controls.Add(new Label {
                Left = 18, Top = 377, Width = 590, Height = 65,
                Text = "每个文件路径一个入口。脚本按扩展名识别，Python 和 JS 需指定解释器。参数按 Windows " +
                       "命令行传递并明文保存在本机，不要填写密钥。MCP 仅适用于可独立启动的本地服务。"
            });
            var save = Btn(
                "保存",
                () =>
                {
                    try
                    {
                        var value = new Entry { Group = group.Text,    Note = note.Text,
                                                Name = fields[0].Text, Path = fields[1].Text.Trim().Trim('"'),
                                                Args = fields[2].Text, Work = fields[3].Text,
                                                Host = fields[4].Text, Kind = (string)kind.SelectedItem }
                                        .Checked();
                        if (old != null &&
                            (old.Startup || cfg.Restore.Contains(old.Path) || engine.Owned(old.Path)))
                            throw new InvalidOperationException("请先取消自启或完成恢复，并停止托管实例");
                        if (old != null && old.Path != value.Path &&
                            (cfg.Blocked.Contains(old.Path) || cfg.Rules.ContainsKey(old.Path) ||
                             cfg.Keep.Contains(old.Path)))
                            throw new InvalidOperationException("原路径有策略，请添加新入口并单独处理旧策略");
                        if (value.Managed &&
                            (cfg.Rules.ContainsKey(value.Path) || cfg.Blocked.Contains(value.Path)))
                            throw new InvalidOperationException("请先移除该路径已有的游戏策略或禁用状态");
                        cfg.Store(value, old == null ? null : old.Path);
                        cfg.Save();
                        dialog.DialogResult = DialogResult.OK;
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(dialog, ex.Message, "保存失败");
                    }
                });
            save.Location = new Point(520, 450);
            dialog.Controls.Add(save);
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                search.Clear();
                checkedPaths.Clear();
                Reload();
            }
        }
    }
    void RemoveItem()
    {
        var a = Current<AppRow>();
        if (a.Startup || engine.Owned(a.Path))
            throw new InvalidOperationException("请先取消本工具自启或停止托管实例");
        if (!Ask("从列表移除并清除该入口的策略？不会删除文件。\n" + a.Name + "\n" + a.Path))
            return;
        cfg.Remove(a.Path);
        cfg.Save();
        checkedPaths.Clear();
        Reload();
    }
    void ImportEntries()
    {
        using (var f = new OpenFileDialog { Filter = "DeskPilot JSON|*.json" })
        {
            if (f.ShowDialog() != DialogResult.OK)
                return;
            Accept(f.FileName);
        }
    }
    void Folder()
    {
        using (var dlg = new FolderBrowserDialog { Description =
                                                       "仅扫描所选本地目录及两级子目录，再次选择可取消扫描" })
        {
            if (dlg.ShowDialog() != DialogResult.OK)
                return;
            string p = Engine.Key(dlg.SelectedPath);
            if (!Discovery.Local(p) || p.Length <= 3)
                throw new InvalidOperationException("请选择本地子目录");
            bool add = !cfg.Folders.Contains(p);
            if (!Ask((add ? "添加扫描目录" : "移除扫描目录") + "\n" + p))
                return;
            Put(cfg.Folders, p, add);
            cfg.Save();
            RefreshCatalog();
        }
    }
    void RefreshCatalog()
    {
        if (page == 0)
            engine.Discover();
        Reload();
        if (page == 0 && engine.Catalog.Issues.Count > 0)
            Review("扫描提示", String.Join("\n", engine.Catalog.Issues.Take(30)), false);
    }
    void ChangeServer(bool hide)
    {
        var r = Current<Server>();
        string id = r.File + "|" + r.Name;
        if (hide)
        {
            if (!Ask("只从本工具隐藏该配置，不修改宿主。"))
                return;
            cfg.Aliases[id] = "";
        }
        else
        {
            var prior = cfg.Label(r);
            string alias;
            if (!cfg.Aliases.TryGetValue(id, out alias))
                alias = prior == null ? r.Name : prior.Name;
            using (var dlg = new Form { Text = "只读配置 · 编辑本地标签", ClientSize = new Size(460, 216),
                                        StartPosition = FormStartPosition.CenterParent, Font = Font })
            {
                var values =
                    new[] { alias, prior == null ? "" : prior.Group, prior == null ? "" : prior.Note };
                var fields = new List<TextBox>();
                for (int i = 0; i < 3; i++)
                {
                    var field = new TextBox { Left = 90, Top = 18 + i * 44, Width = 345, Text = values[i] };
                    fields.Add(field);
                    dlg.Controls.Add(field);
                    dlg.Controls.Add(new Label { Left = 15, Top = field.Top + 3, Width = 75,
                                                 Text = new[] { "名称", "分组", "备注" }[i] });
                }
                var ok = Btn("保存", () => dlg.DialogResult = DialogResult.OK);
                ok.Location = new Point(335, 158);
                dlg.Controls.Add(ok);
                if (dlg.ShowDialog(this) != DialogResult.OK)
                    return;
                if (r.Type != "配置项" && r.Type != "本地命令" && r.Type != "远程 / 其他")
                    throw new InvalidOperationException("无效的配置项");
                var label = new Entry { Kind = "MCP 配置",     Service = r.Name,       Path = r.File,
                                        Name = fields[0].Text, Group = fields[1].Text, Note = fields[2].Text }
                                .Checked();
                cfg.ServerLabels[label.Path + "|" + label.Service] = label;
                cfg.Aliases.Remove(id);
            }
        }
        cfg.Save();
        Reload();
    }
    void AttachMcp()
    {
        using (var f = new OpenFileDialog { Filter = "MCP 配置|*.json;*.toml" })
        {
            if (f.ShowDialog() != DialogResult.OK)
                return;
            string p = Engine.Key(f.FileName);
            if (!Discovery.Local(p))
                throw new InvalidOperationException("只接受本地配置");
            bool add = !cfg.McpFiles.Contains(p);
            if (!Ask((add ? "添加只读配置来源" : "移除配置来源") + "\n" + p))
                return;
            Put(cfg.McpFiles, p, add);
            cfg.Save();
            Reload();
        }
    }
    void LogView()
    {
        string f = Path.Combine(Preferences.Dir, "activity.log");
        Review("本机操作日志", File.Exists(f) ? File.ReadAllText(f) : "暂无记录", false);
    }
}
}
