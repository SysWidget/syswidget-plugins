# Builds a sample plugin and zips it: tools\pack.ps1 -Name uptime  ->  dist\uptime-1.0.0.zip
# Prints the zip's path and SHA-256 (the catalog entry needs both).
param([Parameter(Mandatory = $true)][string]$Name)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dir = Join-Path $root "samples\$Name"
if (-not (Test-Path (Join-Path $dir 'build.bat'))) { throw "no samples\$Name\build.bat" }
$bin = Join-Path $dir 'bin'
if (Test-Path $bin) { Remove-Item $bin -Recurse -Force }
cmd /c (Join-Path $dir 'build.bat'); if ($LASTEXITCODE) { throw "build failed" }
Remove-Item (Join-Path $bin 'SysWidget.dll') -ErrorAction SilentlyContinue # never ship the API stand-in
$m = Get-Content (Join-Path $dir 'plugin.json') -Raw -Encoding UTF8 | ConvertFrom-Json
New-Item (Join-Path $root 'dist') -ItemType Directory -Force | Out-Null
$zip = Join-Path $root "dist\$($m.id)-$($m.version).zip"
if (Test-Path $zip) { Remove-Item $zip }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($bin, $zip)
$sha = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
"$zip"
"sha256 $sha"
