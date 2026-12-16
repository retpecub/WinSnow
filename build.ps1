[CmdletBinding()]
param([string]$OutputPath = (Join-Path $PSScriptRoot 'WinSnow.exe'))

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:windir 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'The Windows .NET Framework 4 C# compiler was not found.'
}

$sources = (Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -File).FullName
$icon = Join-Path $PSScriptRoot 'WinSnow.ico'
$metadata = Join-Path $env:windir 'System32\WinMetadata'
$runtime = Join-Path (Split-Path $compiler) 'System.Runtime.dll'
& $compiler /nologo /target:winexe /platform:anycpu /optimize+ /r:System.Drawing.dll /r:System.Windows.Forms.dll "/r:$runtime" "/r:$metadata\Windows.Media.winmd" "/r:$metadata\Windows.Foundation.winmd" "/win32icon:$icon" "/out:$OutputPath" $sources
if ($LASTEXITCODE -ne 0) { throw "WinSnow build failed (exit code $LASTEXITCODE)." }
