# Checks every catalog entry in plugins\ and builds index.json, the list SysWidget reads.
#   tools\build-index.ps1            check only (pull requests)
#   tools\build-index.ps1 -Write     check, then write index.json
#   -Offline                         skip downloading the zips
# For each plugins\<id>.json: the fields are right, the zip downloads, its SHA-256 matches, and the zip's own
# plugin.json says the same id, version, type and main file (and that file is in the zip).
param([switch]$Write, [switch]$Offline)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$root = Split-Path $PSScriptRoot
$version = '^\d+(\.\d+){1,3}$'
$list = @(); $failed = $false

function Fields($m, [string]$where) {
    $e = @()
    if ($m.id -isnot [string] -or $m.id -cnotmatch '^[a-z0-9][a-z0-9-]{1,39}$' -or $m.id -eq 'data') { $e += "${where}id: 2-40 characters, a-z 0-9 and -" }
    if (-not $m.name) { $e += "${where}name is missing" } elseif ($m.name.Length -gt 40) { $e += "${where}name: 40 characters at most" }
    if ($m.version -notmatch $version) { $e += "${where}version must look like 1.0.0" }
    if ($m.type -ne 'dll' -and $m.type -ne 'exe') { $e += "${where}type must be dll or exe" }
    if ($m.main -isnot [string] -or $m.main -match '[\\/:*?"<>|]' -or -not $m.main.ToLowerInvariant().EndsWith('.' + $m.type)) { $e += "${where}main must be the .$($m.type) file's name" }
    if ($m.minApp -and $m.minApp -notmatch $version) { $e += "${where}minApp must look like 1.7.0" }
    $e
}

New-Item (Join-Path $root 'plugins') -ItemType Directory -Force | Out-Null
foreach ($f in Get-ChildItem (Join-Path $root 'plugins') -Filter *.json | Sort-Object Name) {
    $errs = @()
    try { $m = [IO.File]::ReadAllText($f.FullName) | ConvertFrom-Json } catch { "$($f.Name): FAIL not valid JSON ($($_.Exception.Message))"; $failed = $true; continue }
    $errs += Fields $m ''
    if ($f.BaseName -cne $m.id) { $errs += "the file must be named after the id ($($m.id).json)" }
    if (-not $m.description) { $errs += 'description is missing' } elseif ($m.description.Length -gt 200) { $errs += 'description: 200 characters at most' }
    if (-not $m.author) { $errs += 'author is missing' }
    if ($m.homepage -and $m.homepage -notmatch '^https://') { $errs += 'homepage must be https' }
    if (-not $m.download -or $m.download.url -notmatch '^https://\S+$') { $errs += 'download.url must be https' }
    if (-not $m.download -or $m.download.sha256 -notmatch '^[0-9a-fA-F]{64}$') { $errs += 'download.sha256 must be the zip''s SHA-256' }
    if (-not $errs.Count -and -not $Offline) {
        $tmp = [IO.Path]::GetTempFileName()
        try {
            (New-Object Net.WebClient).DownloadFile($m.download.url, $tmp)
            $sha = (Get-FileHash $tmp -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($sha -ne $m.download.sha256.ToLowerInvariant()) { $errs += "the zip's SHA-256 is $sha" }
            else {
                $zip = [IO.Compression.ZipFile]::OpenRead($tmp)
                try {
                    $names = @($zip.Entries | ForEach-Object { $_.FullName.Replace('\', '/') })
                    $top = ''
                    if ($names -notcontains 'plugin.json') {
                        $dirs = @($names | ForEach-Object { $_.Split('/')[0] } | Sort-Object -Unique)
                        if ($dirs.Count -eq 1 -and $names -contains "$($dirs[0])/plugin.json") { $top = "$($dirs[0])/" }
                    }
                    $entry = $zip.GetEntry("${top}plugin.json")
                    if (-not $entry) { $errs += 'the zip has no plugin.json' }
                    else {
                        $r = New-Object IO.StreamReader($entry.Open()); $inner = $r.ReadToEnd() | ConvertFrom-Json; $r.Close()
                        $errs += Fields $inner "zip's plugin.json: "
                        foreach ($k in 'id', 'version', 'type', 'main') { if ("$($inner.$k)" -ne "$($m.$k)") { $errs += "the zip's plugin.json has $k '$($inner.$k)', the entry '$($m.$k)'" } }
                        if ($names -notcontains "$top$($m.main)") { $errs += "the zip has no $($m.main)" }
                        if ($names -contains "${top}SysWidget.dll" -or $names -contains "${top}SysWidget.exe") { $errs += "the zip must not contain SysWidget.dll/.exe (SysWidget provides it)" }
                    }
                } finally { $zip.Dispose() }
            }
        } catch { $errs += "download: $($_.Exception.Message)" }
        finally { Remove-Item $tmp -ErrorAction SilentlyContinue }
    }
    if ($errs.Count) { "$($f.Name): FAIL"; $errs | ForEach-Object { "    $_" }; $failed = $true }
    else { "$($f.Name): ok ($($m.name) $($m.version))"; $list += $m }
}

if ($failed) { exit 1 }
if ($Write) {
    $index = [ordered]@{ api = 1; plugins = $list }
    $json = ConvertTo-Json -InputObject $index -Depth 6
    [IO.File]::WriteAllText((Join-Path $root 'index.json'), $json + "`n", (New-Object Text.UTF8Encoding($false)))
    "index.json: $($list.Count) plugin(s)"
}
