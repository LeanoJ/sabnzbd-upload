# Installs SABnzbd-Upload for this Windows account (no admin rights) and associates .nzb with it.
$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'SABnzbd-Upload'
$exe = Join-Path $target 'SABnzbd-Upload.exe'
$progId = 'SABnzbdUpload.nzb'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'SABnzbd Upload.lnk'
$classes = 'HKCU:\Software\Classes'
$fileExts = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.nzb'

# German texts on a German Windows, English everywhere else. The program itself decides the same way.
$text = if ((Get-UICulture).TwoLetterISOLanguageName -eq 'de') {
    @{ FileType = 'NZB-Datei'; Send = 'An SABnzbd senden'; Shortcut = 'Zeigt die Downloads in SABnzbd'
       Installed = 'Installiert'; Before = 'Programm bisher'; Now = 'Programm jetzt' }
} else {
    @{ FileType = 'NZB file'; Send = 'Send to SABnzbd'; Shortcut = 'Shows the downloads in SABnzbd'
       Installed = 'Installed'; Before = 'Previous .nzb handler'; Now = 'Current .nzb handler' }
}

# Close an open window properly, otherwise the EXE is locked.
$running = Get-Process 'SABnzbd-Upload' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
if ($running) {
    Start-Process $exe -ArgumentList '--quit' -Wait
    $running | Wait-Process -Timeout 15
}

& (Join-Path $PSScriptRoot 'build.ps1')

New-Item -ItemType Directory -Force $target | Out-Null
# Windows may hold the EXE a moment after the window has closed: try again for a few seconds.
foreach ($file in 'SABnzbd-Upload.exe', 'uninstall.ps1') {
    for ($try = 1; ; $try++) {
        try { Copy-Item (Join-Path $PSScriptRoot $file) $target -Force; break }
        catch [System.IO.IOException] {
            if ($try -ge 10) { throw }
            Start-Sleep -Milliseconds 500
        }
    }
}

# Remember the previous association so that uninstall.ps1 can restore it.
$ext = Join-Path $classes '.nzb'
$previous = if (Test-Path $ext) { (Get-Item $ext).GetValue('') }
if ($previous -and $previous -ne $progId) {
    Set-Content (Join-Path $target 'previous-handler.txt') $previous -Encoding UTF8
}

New-Item -Force "$classes\$progId\shell\open\command" | Out-Null
New-Item -Force "$classes\$progId\DefaultIcon" | Out-Null
Set-Item "$classes\$progId" $text.FileType
Set-Item "$classes\$progId\DefaultIcon" "`"$exe`",0"
Set-Item "$classes\$progId\shell\open" $text.Send
Set-Item "$classes\$progId\shell\open\command" "`"$exe`" `"%1`""

if (-not (Test-Path $ext)) { New-Item $ext | Out-Null }
Set-Item $ext $progId
# No OpenWithProgids on purpose: with two programs listed there, Windows shows "Open with" on double-click.
if (Test-Path $fileExts) { Set-ItemProperty $fileExts -Name 'Progid' -Value $progId }

# Start menu entry to open the window without an NZB file.
$link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
$link.TargetPath = $exe
$link.WorkingDirectory = $target
$link.Description = $text.Shortcut
$link.Save()

Add-Type -Namespace SabUpload -Name Shell -MemberDefinition '[DllImport("shell32.dll")] public static extern void SHChangeNotify(int e, uint f, IntPtr a, IntPtr b);'
[SabUpload.Shell]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)

"$($text.Installed): $exe"
"$($text.Before): $previous"
"$($text.Now): $((Get-Item $ext).GetValue(''))"
