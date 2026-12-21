$stdin = [Console]::OpenStandardInput()
$lenBytes = New-Object byte[] 4
if ($stdin.Read($lenBytes, 0, 4) -ne 4) { exit 0 }
$len = [BitConverter]::ToInt32($lenBytes, 0)
$buf = New-Object byte[] $len
$read = 0
while ($read -lt $len) {
    $n = $stdin.Read($buf, $read, $len - $read)
    if ($n -le 0) { break }
    $read += $n
}
$json = [System.Text.Encoding]::UTF8.GetString($buf, 0, $read)

$dir = Join-Path $env:LOCALAPPDATA "WindowsVisibilityResearchLab\ExtensionBridge"
New-Item -ItemType Directory -Path $dir -Force | Out-Null
[System.IO.File]::WriteAllText((Join-Path $dir "latest_capture.json"), $json, [System.Text.Encoding]::UTF8)

$respBytes = [System.Text.Encoding]::UTF8.GetBytes('{"ok":true}')
$stdout = [Console]::OpenStandardOutput()
$stdout.Write([BitConverter]::GetBytes($respBytes.Length), 0, 4)
$stdout.Write($respBytes, 0, $respBytes.Length)
$stdout.Flush()
