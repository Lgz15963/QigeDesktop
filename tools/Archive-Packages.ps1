# Archive previous builds only after a matching executable and portable zip exist.
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$dist=Join-Path $root 'dist'
$current=Get-Item -LiteralPath (Join-Path $dist 'QigeDesk.exe')
$version=$current.VersionInfo.FileVersionRaw.ToString(3)
$latest=Join-Path $dist "栖格桌面-$version-win-x64.zip"
if(!(Test-Path -LiteralPath $latest -PathType Leaf)){throw "缺少当前版本的便携包 $latest"}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive=[IO.Compression.ZipFile]::OpenRead($latest)
try {
    $stream=$archive.GetEntry('QigeDesk.exe').Open()
    try { $hash=(Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
    if($hash -ne (Get-FileHash -LiteralPath $current.FullName).Hash){throw '程序与便携包版本不一致'}
} finally { $archive.Dispose() }
$previous=Get-ChildItem -LiteralPath $dist -File -Force | Where-Object {
    $_.Name -match '^栖格桌面-(\d+\.\d+\.\d+)-win-x64\.zip$' -and [version]$Matches[1] -lt [version]$version
}
if($previous){
    $target=Join-Path $root ('build\archive\'+(Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
    $null=New-Item -ItemType Directory -Path $target
    foreach($file in $previous){
        Move-Item -LiteralPath $file.FullName -Destination (Join-Path $target $file.Name)
    }
    Write-Host "旧版便携包已归档到 $target"
}
