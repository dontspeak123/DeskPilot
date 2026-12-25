using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;
namespace DeskPilot
{
public static class Bridge
{
    const string Uri = "deskpilot://skills/deskpilot-import";
    public static string Inbox
    {
        get {
            return Path.Combine(Preferences.Dir, "Inbox");
        }
    }
    public static string Skill()
    {
        using (var stream = typeof(Bridge).Assembly.GetManifestResourceStream("DeskPilot.Skill")) using (
            var r = new StreamReader(stream)) return r.ReadToEnd();
    }
    static readonly string[] fields = { "Name", "Group", "Note", "Service", "Kind",
                                        "Path", "Args",  "Work", "Host" };
    public static string ClientConfig(string path)
    {
        return new JavaScriptSerializer().Serialize(
            new { mcpServers = new { deskpilot = new { command = path, args = new[] { "--mcp" } } } });
    }
    static object Tool()
    {
        var properties = fields.ToDictionary(k => k, k => new { type = "string" });
        return new {
            name = "deskpilot_stage",
            description =
                "Create a local draft only. Read deskpilot://skills/deskpilot-import first. Never send " +
                "secrets. Group by Group, describe purpose in Note. Kind: 软件, 便携程序, 脚本, MCP, MCP " +
                "配置. For MCP 配置 use config Path and original Service name only, never share credentials.",
            inputSchema =
                new { type = "object",
                      properties =
                          new { entries = new { type = "array", minItems = 1, maxItems = 300,
                                                items = new { type = "object", properties,
                                                              required = new[] { "Name", "Path", "Kind" },
                                                              additionalProperties = false } } },
                      required = new[] { "entries" }, additionalProperties = false }
        };
    }
    public static string Stage(object entries)
    {
        var json = new JavaScriptSerializer();
        string raw = json.Serialize(entries);
        if (Encoding.UTF8.GetByteCount(raw) > 1048576)
            throw new InvalidDataException("清单超过 1 MB");
        var data = json.Deserialize<List<Map>>(raw);
        if (data == null || data.Count < 1 || data.Count > 300)
            throw new InvalidDataException("需要 1–300 个入口");
        foreach (var row in data)
        {
            if (row == null || row.Any(x => !fields.Contains(x.Key) || !(x.Value is string)) ||
                new[] { "Name", "Path", "Kind" }.Any(k => !row.ContainsKey(k) ||
                                                          String.IsNullOrWhiteSpace(row[k] as string)) ||
                !new[] { "软件", "便携程序", "脚本", "MCP", "MCP 配置" }.Contains((string)row["Kind"]))
                throw new InvalidDataException("字段、类型或必填项有误");
        }
        Inventory.Parse(raw);
        Directory.CreateDirectory(Inbox);
        if (Directory.EnumerateFiles(Inbox, "*.json").Take(50).Count() >= 50)
            throw new InvalidDataException("待审目录已满");
        var name = "Draft-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" +
                   Guid.NewGuid().ToString("N").Substring(0, 8) + ".json";
        using (var fs = new FileStream(
                   Path.Combine(Inbox, name), FileMode.CreateNew,
                   FileAccess.Write)) using (var writer = new StreamWriter(fs, new UTF8Encoding(false)))
            writer.Write(raw);
        return name;
    }
    static object Call(Map p)
    {
        try
        {
            if ((string)p["name"] != "deskpilot_stage")
                throw new InvalidDataException("不支持该工具");
            var file = Stage(((Map)p["arguments"])["entries"]);
            return new { content = new[] {
                new { type = "text", text = "仅生成待审稿，尚未导入。启动管理 → AI 待审 → " + file }
            } };
        }
        catch (Exception e)
        {
            return new { isError = true,
                         content = new[] { new { type = "text",
                                                 text = e is InvalidDataException
                                                            ? e.Message
                                                            : "无法生成待审稿，请检查参数和目录权限" } } };
        }
    }
    public static int Run(TextReader input, TextWriter output)
    {
        var json = new JavaScriptSerializer();
        string line;
        while ((line = input.ReadLine()) != null)
        {
            object id = null;
            try
            {
                var msg = json.Deserialize<Map>(line);
                if (!msg.TryGetValue("id", out id))
                    continue;
                object param;
                var p = msg.TryGetValue("params", out param) ? param as Map : new Map();
                object result;
                switch ((string)msg["method"])
                {
                case "initialize":
                    result =
                        new { protocolVersion = "2025-06-18",
                              serverInfo = new { name = "DeskPilot", version = "0.2.0-rc2" },
                              capabilities = new { tools = new {}, resources = new {} },
                              instructions = "Read deskpilot://skills/deskpilot-import. Stage drafts only." };
                    break;
                case "ping":
                    result = new {};
                    break;
                case "tools/list":
                    result = new { tools = new[] { Tool() } };
                    break;
                case "tools/call":
                    result = Call(p);
                    break;
                case "resources/list":
                    result = new { resources = new[] { new { uri = Uri, name = "deskpilot-import",
                                                             mimeType = "text/markdown" } } };
                    break;
                case "resources/read":
                    if ((string)p["uri"] != Uri)
                        throw new InvalidDataException();
                    result =
                        new { contents =
                                  new[] { new { uri = Uri, mimeType = "text/markdown", text = Skill() } } };
                    break;
                default:
                    output.WriteLine(
                        json.Serialize(new { jsonrpc = "2.0", id,
                                             error = new { code = -32601, message = "Unknown method" } }));
                    continue;
                }
                output.WriteLine(json.Serialize(new { jsonrpc = "2.0", id, result }));
            }
            catch (Exception)
            {
                output.WriteLine(json.Serialize(
                    new { jsonrpc = "2.0", id, error = new { code = -32602, message = "Invalid request" } }));
            }
            finally
            {
                output.Flush();
            }
        }
        return 0;
    }
    public static int Stdio()
    {
        using (var reader = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8)) using (
            var writer = new StreamWriter(Console.OpenStandardOutput(),
                                          new UTF8Encoding(false))) return Run(reader, writer);
    }
}
}
