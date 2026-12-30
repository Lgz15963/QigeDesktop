param(
    [Parameter(Mandatory=$true)]
    [ValidatePattern('^v(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})$')]
    [string]$Tag,
    [switch]$Headless
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$version=[version]($Tag.Substring(1)+'.0')
if($version.Major -gt 65534 -or $version.Minor -gt 65534 -or $version.Build -gt 65534) {
    throw '版本号各段不能超过 65534'
}

# Build in a fresh copy so a running desktop and the source checkout are untouched.
$out=Join-Path $root "build\release\$Tag"
$work=Join-Path $out ('work-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $work -Force
$null=New-Item -ItemType Directory -Path "$work\tools"
Copy-Item -LiteralPath "$root\tools\Archive-Packages.ps1" -Destination "$work\tools"
foreach($name in 'src','assets','tests','docs','README.md','LICENSE','build.ps1','package.ps1'){
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $work -Recurse
}
$utf8=[Text.UTF8Encoding]::new($true)
$program=Join-Path $work 'src\Program.cs'
$manifest=Join-Path $work 'src\app.manifest'
$cs=[IO.File]::ReadAllText($program)
$xml=[IO.File]::ReadAllText($manifest)
$original=([xml]$xml).assembly.assemblyIdentity.version
if(!$original -or !$cs.Contains("AssemblyVersion(""$original"")")){throw '程序集与清单版本不一致'}
[IO.File]::WriteAllText($program,$cs.Replace("AssemblyVersion(""$original"")","AssemblyVersion(""$version"")"),$utf8)
[IO.File]::WriteAllText($manifest,$xml.Replace("version=""$original""","version=""$version"""),$utf8)
& "$work\package.ps1" -Headless:$Headless

$exe=Get-Item -LiteralPath "$work\dist\QigeDesk.exe"
$zip=Get-Item -LiteralPath "$work\dist\栖格桌面-$($version.ToString(3))-win-x64.zip"
if($exe.VersionInfo.FileVersionRaw -ne $version){throw 'EXE 版本与发布标签不一致'}
$exeHash=(Get-FileHash -LiteralPath $exe.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
$zipHash=(Get-FileHash -LiteralPath $zip.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive=[IO.Compression.ZipFile]::OpenRead($zip.FullName)
try {
    $expected=@('QigeDesk.exe','使用说明.md','LICENSE','预览.png','图标间距.png','任务栏设置.png','格子改名.png','拖放提示.png')
    if(Compare-Object $expected @($archive.Entries.FullName) -CaseSensitive){throw '便携包内容不完整或包含意外文件'}
    foreach($entry in $archive.Entries){
        $stream=$entry.Open()
        try { $actual=(Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
        finally { $stream.Dispose() }
        $source=if($entry.FullName -eq 'QigeDesk.exe'){$exe.FullName}else{"$work\build\portable\$($entry.FullName)"}
        if($actual -ne (Get-FileHash -LiteralPath $source).Hash){throw "压缩包文件校验失败 $($entry.FullName)"}
    }
} finally { $archive.Dispose() }
Copy-Item -LiteralPath $exe.FullName -Destination "$out\QigeDesk.exe" -Force
Copy-Item -LiteralPath $zip.FullName -Destination "$out\QigeDesktop-win-x64.zip" -Force

$changes=Join-Path $root "docs\releases\$Tag.md"
$notes=@(
    '适用于 Windows 10 / 11 x64，需要 .NET Framework 4.8。'
    ''
    '在下方 Assets 下载 **QigeDesk.exe** 即可运行。需要使用说明、示例图和 MIT 许可证时，请下载 **QigeDesktop-win-x64.zip** 并解压。'
    ''
    '已有用户请先从托盘退出栖格桌面，再替换原目录中的程序。布局和设置保存在用户数据目录。'
    ''
    if(Test-Path -LiteralPath $changes){[IO.File]::ReadAllText($changes).Trim();''}
    '### SHA-256'
    ''
    '~~~text'
    "$exeHash  QigeDesk.exe"
    "$zipHash  QigeDesktop-win-x64.zip"
    '~~~'
)
[IO.File]::WriteAllLines("$out\notes.md",[string[]]$notes,[Text.UTF8Encoding]::new($false))
Write-Host "发布文件校验通过 $out"

# Remove only this successful build's temporary copy. Leave failed builds for diagnosis.
$staging=Get-Item -LiteralPath $work -Force
$expected=[IO.Path]::GetFullPath((Join-Path $root "build\release\$Tag"))
if($staging.Parent.FullName -ne $expected -or $staging.Name -notmatch '^work-[a-f0-9]{32}$'){
    throw '临时构建路径异常，跳过清理'
}
for($dir=$staging;$dir -and $dir.FullName -ne $root;$dir=$dir.Parent){
    if($dir.Attributes -band [IO.FileAttributes]::ReparsePoint){throw '临时构建路径含链接，跳过清理'}
}
if(!$dir -or (Get-ChildItem -LiteralPath $staging.FullName -Recurse -Force -Attributes ReparsePoint)){
    throw '临时构建目录不在工程内或含链接，跳过清理'
}
Remove-Item -LiteralPath $staging.FullName -Recurse -Force
