# Builds and runs the tests in tests\Tests.cs. The SABnzbd API is simulated on this PC, no server is contacted.
$ErrorActionPreference = 'Stop'
$out = Join-Path $env:TEMP 'SABnzbd-Upload-Tests.exe'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /target:exe /main:Tests /codepage:65001 "/out:$out" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Security.dll /r:System.Web.Extensions.dll `
    (Join-Path $PSScriptRoot 'SabUpload.cs') (Join-Path $PSScriptRoot 'Widget.cs') (Join-Path $PSScriptRoot 'Strings.cs') `
    (Join-Path $PSScriptRoot 'Rules.cs') (Join-Path $PSScriptRoot 'tests\Tests.cs')
if ($LASTEXITCODE -ne 0) { throw "Compiler error ($LASTEXITCODE)" }
& $out
$code = $LASTEXITCODE
Remove-Item $out -ErrorAction SilentlyContinue
exit $code
