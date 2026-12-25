using System;
using System.Linq;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Diagnostics;
namespace DeskPilot
{
public partial class Engine
{
    readonly HashSet<string> resting = new HashSet<string>();
    public string ServiceState(string path)
    {
        return Owned(path)               ? "本次运行"
               : resting.Contains(path)  ? "已休眠"
               : External.Contains(path) ? "外部 · 快照"
                                         : "未托管";
    }
    public void Rest(string path)
    {
        if (Get(path).Kind != "MCP" || !Owned(path))
            throw new InvalidOperationException("只支持本次启动的本地服务");
        if (Config.Keep.Contains(path))
            throw new InvalidOperationException("服务已保留，请先取消保留");
        var child = owned[path];
        var before = child.TotalProcessorTime;
        ulong io = Transfer(child);
        System.Threading.Thread.Sleep(350);
        child.Refresh();
        if (child.HasExited || child.MainWindowHandle != IntPtr.Zero ||
            child.TotalProcessorTime - before > TimeSpan.FromMilliseconds(8) || Transfer(child) != io)
            throw new InvalidOperationException("服务有窗口、正在活动或已退出，未休眠");
        child.Kill();
        if (!child.WaitForExit(2000))
            throw new InvalidOperationException("无法确认已退出");
        resting.Add(path);
    }
}
public partial class MainForm
{
    readonly ImageList icons =
        new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(24, 24) };
    readonly Dictionary<string, int> images = new Dictionary<string, int>();
    int IconFor(string path)
    {
        int index;
        if (images.TryGetValue(path, out index))
            return index;
        if (images.Count >= 800)
            return 0;
        index = 0;
        try
        {
            if (File.Exists(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                using (var icon = System.Drawing.Icon.ExtractAssociatedIcon(path))
                {
                    if (icon != null)
                    {
                        icons.Images.Add(icon);
                        index = icons.Images.Count - 1;
                    }
                }
            }
            else if (Entry.Script(path))
                index = 1;
        }
        catch (Exception)
        {
        }
        images[path] = index;
        return index;
    }
    void InitGroups()
    {
        icons.Images.Add(SystemIcons.Application);
        icons.Images.Add(SystemIcons.Information);
        grid.SmallImageList = icons;
        var h = icons.Handle;
        Disposed += (s, e) => icons.Dispose();
        KeyPreview = true;
        KeyDown += (s, e) =>
        {
            if (e.Control && e.KeyCode == Keys.F)
            {
                search.Focus();
                search.SelectAll();
                e.SuppressKeyPress = true;
            }
            if (e.KeyCode == Keys.Escape && search.Focused)
            {
                search.Clear();
                e.SuppressKeyPress = true;
            }
        };
    }
    void GroupSelected()
    {
        var rows = grid.Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => (AppRow)i.Tag).ToList();
        if (rows.Count == 0)
            throw new InvalidOperationException("先勾选要分组的应用");
        using (var dialog =
                   new Form { Text = "批量分组 · " + rows.Count + " 项", ClientSize = new Size(430, 155),
                              StartPosition = FormStartPosition.CenterParent, Font = Font })
        {
            var name = new TextBox { Top = 50, Left = 16, Width = 385, MaxLength = 60 };
            var save = Btn("保存", () => dialog.DialogResult = DialogResult.OK);
            save.Location = new Point(305, 97);
            dialog.Controls.AddRange(
                new Control[] { new Label { Text = "输入相同名称可加入已有分组，留空则移出分组",
                                            AutoSize = true, Left = 15, Top = 15 },
                                name, save });
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            var saved = cfg.Custom;
            cfg.Custom = saved.ToList();
            try
            {
                foreach (var a in rows)
                {
                    var e = engine.Get(a.Path).Checked();
                    e.Name = a.Name;
                    e.Group = name.Text;
                    cfg.Store(e, a.Path);
                }
                cfg.Save();
            }
            catch
            {
                cfg.Custom = saved;
                throw;
            }
            checkedPaths.Clear();
            search.Clear();
            Reload();
        }
    }
    void SelectGroup()
    {
        var group = engine.Get(Current<AppRow>().Path).Group;
        if (String.IsNullOrWhiteSpace(group))
            throw new InvalidOperationException("请先编辑分组或选择已有分组的成员");
        search.Clear();
        checkedPaths.Clear();
        foreach (var a in apps)
            if (String.Equals(engine.Get(a.Path).Group, group, StringComparison.OrdinalIgnoreCase))
                checkedPaths.Add(a.Path);
        Render();
        status.Text = group + " · 选中 " + checkedPaths.Count + " 项，点击操作按钮执行";
    }
    void Service(string op)
    {
        if (engine.Active != null || ending)
            throw new InvalidOperationException("请先结束游戏模式");
        var e = Current<Entry>();
        if (e.Kind != "MCP")
            return;
        if (op == "keep")
        {
            Put(cfg.Keep, e.Path, !cfg.Keep.Contains(e.Path));
            cfg.Save();
        }
        else if (op == "sleep")
        {
            if (!Review("休眠 · 确认服务可随时重启",
                        e.Name + "\n" + e.Path +
                            ("\n将结束本次直接启动的服务进程，未保存状态会丢失。采样无法确认协议空闲。后续" +
                             "需手动唤醒。"),
                        true))
                return;
            engine.Rest(e.Path);
        }
        else
        {
            if (!Review("启动或重新启动本地服务", Describe(e), true))
                return;
            engine.OpenEntry(e.Path);
        }
        cfg.Log("MCP " + op + " · " + e.Name);
        Render();
    }
    static string Describe(Entry e)
    {
        if (e.Kind == "MCP 配置")
            return "只读来源 · " + e.Path + "\n" + e.Service + " → " + e.Group + " / " + e.Name + "\n" +
                   e.Note + "\n将读取此配置中的服务名及类型，同名标签会更新";
        return e.Group + " / " + e.Name + " · " + e.Kind + "\n" + e.Note + "\n文件 " + e.Path + "\n参数 " +
               e.Args + "\n工作目录 " + e.Work + "\n解释器 " + e.Host;
    }
    void Guide()
    {
        string config = Bridge.ClientConfig(Application.ExecutablePath);
        Review("AI 指南 · 可选中复制",
               "方法一  把下方 Skill 给本机 AI，让它生成 JSON 清单，再点导入。\n方法二  " +
               "将以下条目合并到支持 mcpServers " +
               "格式的客户端，保留原有配置。客户端重载后可提交待审稿。其他客户端请使用相同命令和参数。\n\n" +
                   config + "\n\n" + Bridge.Skill(),
               false);
    }
    void AiDraft()
    {
        Directory.CreateDirectory(Bridge.Inbox);
        using (var f = new OpenFileDialog { Title = "AI 待审 · 只接受可信来源，确认后才导入",
                                            InitialDirectory = Bridge.Inbox, Filter = "待审稿|*.json",
                                            RestoreDirectory = true })
        {
            if (f.ShowDialog() != DialogResult.OK)
                return;
            if (!Discovery.Inside(f.FileName, Bridge.Inbox))
                throw new InvalidOperationException("请选择待审目录中的文件");
            if (Accept(f.FileName))
            {
                status.Text = "已导入，未启动。";
                if (Ask("已保存，是否删除待审目录中的这份 JSON 草稿？"))
                    File.Delete(f.FileName);
            }
        }
    }
    bool Accept(string file)
    {
        var list = Inventory.Import(file);
        if (list.Any(x => (x.Kind == "MCP" || x.Kind == "MCP 配置") && !cfg.Advanced))
            throw new InvalidOperationException("请先在高级选项启用 MCP 管理");
        if (list.Any(x => cfg.Custom.Any(a => a.Path == x.Path) || cfg.Blocked.Contains(x.Path) ||
                          cfg.Restore.Contains(x.Path) || cfg.Rules.ContainsKey(x.Path) ||
                          apps.Any(a => a.Path == x.Path && a.Startup)))
            throw new InvalidOperationException("存在已有手动入口、自启或策略冲突，请单独编辑。未导入。");
        if (!Review("导入预览 · 仅保存，不执行", String.Join("\n\n", list.Select(Describe)), true))
            return false;
        var labels = new Dictionary<string, Entry>(cfg.ServerLabels);
        var sources = cfg.McpFiles.ToList();
        var old = cfg.Custom.ToList();
        var hidden = cfg.Hidden.ToList();
        try
        {
            foreach (var e in list)
                cfg.Store(e, null);
            cfg.Save();
        }
        catch
        {
            cfg.ServerLabels = labels;
            cfg.McpFiles = sources;
            cfg.Custom = old;
            cfg.Hidden = hidden;
            throw;
        }
        search.Clear();
        checkedPaths.Clear();
        Reload();
        return true;
    }
}
}
