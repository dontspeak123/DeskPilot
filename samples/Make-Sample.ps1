# Generates inert fixtures. No commands are executed or registered.
$ErrorActionPreference = 'Stop'
$folder = Join-Path ([IO.Path]::GetTempPath()) ("DeskPilot-Sample-" + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($folder)
$scriptPath = Join-Path $folder 'hello demo.ps1'
Set-Content -LiteralPath $scriptPath -Encoding UTF8 -Value 'param([string]$Label) [IO.File]::WriteAllText((Join-Path (Get-Location) "example-output.txt"), $Label)'
$entries = @([ordered]@{Name='Local example'; Kind='脚本'; Group='演示工具'; Note='仅在手动启动时生成样例文本'; Path=$scriptPath; Args='"hello world"'; Work=$folder})
ConvertTo-Json -InputObject $entries | Set-Content -LiteralPath (Join-Path $folder 'entries.json') -Encoding UTF8
Set-Content -LiteralPath (Join-Path $folder 'mcp.json') -Value '{"mcpServers":{"demo-two":{"url":"https://example.invalid/two"},"demo-config-only":{"url":"https://example.invalid/mcp"}}}' -Encoding UTF8
$labels = @('demo-config-only','demo-two') | ForEach-Object {
    [ordered]@{Kind='MCP 配置'; Service=$_; Name="示例服务 $_"; Path=(Join-Path $folder 'mcp.json'); Group='演示工具'; Note='仅用于查看配置标签'}
}
ConvertTo-Json -InputObject $labels | Set-Content -LiteralPath (Join-Path $folder 'labels.json') -Encoding UTF8
Write-Output $folder
