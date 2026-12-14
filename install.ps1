# Installiert SABnzbd-Upload fuer dieses Windows-Konto (ohne Adminrechte) und verknuepft .nzb damit.
$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'SABnzbd-Upload'
$exe = Join-Path $target 'SABnzbd-Upload.exe'
$progId = 'SABnzbdUpload.nzb'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'SABnzbd Anzeige.lnk'
$classes = 'HKCU:\Software\Classes'
$fileExts = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.nzb'

# Ein offenes Fenster geordnet schliessen, sonst ist die EXE gesperrt.
$running = Get-Process 'SABnzbd-Upload' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
if ($running) {
    Start-Process $exe -ArgumentList '--quit' -Wait
    $running | Wait-Process -Timeout 15
}

if (-not (Test-Path (Join-Path $PSScriptRoot 'SABnzbd-Upload.exe'))) { & (Join-Path $PSScriptRoot 'build.ps1') }

New-Item -ItemType Directory -Force $target | Out-Null
foreach ($file in 'SABnzbd-Upload.exe', 'uninstall.ps1') {
    Copy-Item (Join-Path $PSScriptRoot $file) $target -Force
}

# Bisherige Verknuepfung merken, damit uninstall.ps1 sie wiederherstellen kann.
$ext = Join-Path $classes '.nzb'
$previous = if (Test-Path $ext) { (Get-Item $ext).GetValue('') }
if ($previous -and $previous -ne $progId) {
    Set-Content (Join-Path $target 'previous-handler.txt') $previous -Encoding UTF8
}

New-Item -Force "$classes\$progId\shell\open\command" | Out-Null
New-Item -Force "$classes\$progId\DefaultIcon" | Out-Null
Set-Item "$classes\$progId" 'NZB-Datei'
Set-Item "$classes\$progId\DefaultIcon" "`"$exe`",0"
Set-Item "$classes\$progId\shell\open" 'An SABnzbd senden'
Set-Item "$classes\$progId\shell\open\command" "`"$exe`" `"%1`""

if (-not (Test-Path $ext)) { New-Item $ext | Out-Null }
Set-Item $ext $progId
# Bewusst kein OpenWithProgids: stehen dort zwei Programme, zeigt Windows beim Doppelklick erst "Oeffnen mit".
if (Test-Path $fileExts) { Set-ItemProperty $fileExts -Name 'Progid' -Value $progId }

# Startmenue-Eintrag, um die Anzeige auch ohne NZB-Datei zu oeffnen.
$link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
$link.TargetPath = $exe
$link.WorkingDirectory = $target
$link.Description = 'Zeigt den Stand der Downloads in SABnzbd'
$link.Save()

Add-Type -Namespace SabUpload -Name Shell -MemberDefinition '[DllImport("shell32.dll")] public static extern void SHChangeNotify(int e, uint f, IntPtr a, IntPtr b);'
[SabUpload.Shell]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)

"INSTALLIERT: $exe"
"VORHER: $previous"
"JETZT: $((Get-Item $ext).GetValue(''))"
