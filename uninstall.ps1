# Removes SABnzbd-Upload including the stored key and restores the previous .nzb association.
$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'SABnzbd-Upload'
$progId = 'SABnzbdUpload.nzb'
$exe = Join-Path $target 'SABnzbd-Upload.exe'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'SABnzbd Upload.lnk'
$classes = 'HKCU:\Software\Classes'
$ext = Join-Path $classes '.nzb'
$fileExts = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.nzb'

# Close an open window properly, otherwise the EXE is locked.
$running = Get-Process 'SABnzbd-Upload' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
if ($running) {
    Start-Process $exe -ArgumentList '--quit' -Wait
    $running | Wait-Process -Timeout 15
}

$saved = Join-Path $target 'previous-handler.txt'
$previous = if (Test-Path $saved) { (Get-Content $saved -Encoding UTF8 -TotalCount 1).Trim() } else { '' }

# Only reset if .nzb still points to this program.
if ((Test-Path $ext) -and (Get-Item $ext).GetValue('') -eq $progId) {
    Set-Item $ext $previous
    if (Test-Path $fileExts) { Set-ItemProperty $fileExts -Name 'Progid' -Value $previous }
}
if (Test-Path "$classes\$progId") { Remove-Item "$classes\$progId" -Recurse -Force }

Remove-Item $shortcut -Force -ErrorAction SilentlyContinue
foreach ($file in 'SABnzbd-Upload.exe', 'config.txt', 'widget.txt', 'rules.txt', 'upload.log', 'previous-handler.txt', 'uninstall.ps1') {
    Remove-Item (Join-Path $target $file) -Force -ErrorAction SilentlyContinue
}
if ((Test-Path $target) -and -not (Get-ChildItem $target -Force)) { Remove-Item $target -Force }

$german = (Get-UICulture).TwoLetterISOLanguageName -eq 'de'
if ($german) { 'Entfernt.' } else { 'Removed.' }
if ($previous) { if ($german) { "NZB-Dateien gehen wieder an: $previous" } else { "NZB files are handled again by: $previous" } }
