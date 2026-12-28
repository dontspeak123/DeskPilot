using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Management;
using System.Runtime.InteropServices;
namespace DeskPilot
{
public static class Safety
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CommandLineToArgvW(string cmd, out int count);
    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr p);
    public static string ScriptTarget(string line)
    {
        if (String.IsNullOrWhiteSpace(line))
            return "";
        int n;
        var ptr = CommandLineToArgvW(line, out n);
        if (ptr == IntPtr.Zero)
            return "";
        try
        {
            var argv = Enumerable.Range(0, n)
                           .Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(ptr, i * IntPtr.Size)))
                           .ToArray();
            if (n < 2)
                return "";
            var host = Path.GetFileNameWithoutExtension(argv[0]).ToLowerInvariant();
            if (!new[] { "python", "pythonw", "node", "pwsh", "powershell", "cscript", "wscript" }.Contains(
                    host))
                return "";
            for (int i = 1; i < n; i++)
            {
                string arg = argv[i];
                if (Regex.IsMatch(arg,
                                  @"(?i)^(-noprofile|-noninteractive|-nologo|-file|-u|-i|-b|//nologo|//b)$"))
                    continue;
                return Discovery.Local(arg) && Entry.Script(arg) ? Engine.Key(arg) : "";
            }
        }
        finally
        {
            LocalFree(ptr);
        }
        return "";
    }
    public static HashSet<string> ExternalScripts()
    {
        var result = new HashSet<string>();
        int session = Process.GetCurrentProcess().SessionId;
        using (var query = new ManagementObjectSearcher(
                   "SELECT CommandLine FROM Win32_Process WHERE SessionId=" + session +
                   (" AND (Name='python.exe' OR Name='pythonw.exe' OR Name='node.exe' OR " +
                    "Name='powershell.exe' OR Name='pwsh.exe' OR Name='cscript.exe' OR Name='wscript.exe')")))
        {
            query.Options.Timeout = TimeSpan.FromSeconds(2);
            using (var set = query.Get()) foreach (ManagementObject row in set) using (row)
            {
                var path = ScriptTarget(row["CommandLine"] as string);
                if (path != "")
                    result.Add(path);
            }
        }
        return result;
    }
    public static ProcessStartInfo UninstallPlan(string command)
    {
        if (String.IsNullOrWhiteSpace(command) || command.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
            throw new InvalidDataException("无效卸载命令");
        var match = Regex.Match(command.Trim(), @"^(?:""([^""]+\.exe)""|([^\s""]+))(?:\s+(.+))?$",
                                RegexOptions.IgnoreCase);
        var file = match.Groups[1].Value + match.Groups[2].Value;
        var args = match.Groups[3].Value.Trim();
        var system = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
        if (file.Equals("msiexec", StringComparison.OrdinalIgnoreCase) ||
            file.Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase) ||
            file.Equals(system, StringComparison.OrdinalIgnoreCase))
        {
            var msi = Regex.Match(args, @"(?i)^/[ix]\s*(\{[0-9a-f-]{36}\})$");
            Guid product;
            if (!msi.Success || !Guid.TryParseExact(msi.Groups[1].Value, "B", out product))
                throw new InvalidDataException("MSI 编号或参数无效");
            file = system;
            args = "/x " + product.ToString("B");
        }
        else if (!Discovery.Local(file) || !File.Exists(file) ||
                 Discovery.Inside(file, Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ||
                 !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                 !Regex.IsMatch(Path.GetFileName(file),
                                @"(?i)^(?:unins(?:tall(?:er)?)?[\w .()-]*|remove|setup|update)\.exe$") ||
                 (args != "" && !Regex.IsMatch(args, @"(?i)^(?:--?|/)(?:uninstall|remove)$")) ||
                 (args == "" && Regex.IsMatch(Path.GetFileName(file), @"(?i)^(setup|update)\.exe$")))
            throw new InvalidDataException("卸载程序或参数不在支持范围，请在系统已安装应用中核对。");
        return new ProcessStartInfo(file, args) { WorkingDirectory = Path.GetDirectoryName(file),
                                                  UseShellExecute = true };
    }
}
}
