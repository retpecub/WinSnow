[CmdletBinding()]
param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'))

$ErrorActionPreference = 'Stop'
$directory = (New-Item -ItemType Directory -Path $OutputDirectory -Force).FullName
$exe = Join-Path $directory 'WinSnow.exe'
& (Join-Path $PSScriptRoot 'build.ps1') -OutputPath $exe
$version = [System.Reflection.AssemblyName]::GetAssemblyName($exe).Version.ToString(3)
$hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath (Join-Path $directory 'WinSnow.update') -Value @($version, $hash) -Encoding Ascii
Write-Output "Release tag: v$version"
