param([switch]$Headless)
$ErrorActionPreference="Stop"
Push-Location -LiteralPath $PSScriptRoot
try {
    & '.\build.ps1' -Test -Headless:$Headless
    $doc=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'README.md'))
    $doc=$doc.Substring(0,$doc.IndexOf('## 构建与测试')) -replace '从源码运行时，先按文末的构建步骤生成 .*?。',''
    $null=New-Item -ItemType Directory -Path '.\build\portable' -Force
    Copy-Item -LiteralPath '.\LICENSE' -Destination '.\build\portable\LICENSE' -Force
    $files=@('.\dist\QigeDesk.exe','.\build\portable\使用说明.md','.\build\portable\LICENSE')
    $samples=[ordered]@{'preview.png'='预览.png';'spacing-settings.png'='图标间距.png';'monitor-settings.png'='任务栏设置.png';'inline-title.png'='格子改名.png';'drop-outline.png'='拖放提示.png'}
    $imageDir=if($Headless){'.\docs'}else{'.\build'}
    foreach($sample in $samples.GetEnumerator()) {
        $dest=Join-Path '.\build\portable' $sample.Value
        Copy-Item -LiteralPath (Join-Path $imageDir $sample.Key) -Destination $dest -Force
        $doc=$doc.Replace('docs/'+$sample.Key,$sample.Value)
        $files+=$dest
    }
    [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'build\portable\使用说明.md'),$doc,[Text.UTF8Encoding]::new($true))
    $version=(Get-Item -LiteralPath '.\dist\QigeDesk.exe').VersionInfo.FileVersionRaw.ToString(3)
    $zip=".\dist\栖格桌面-$version-win-x64.zip"
    Compress-Archive -LiteralPath $files -DestinationPath $zip -Force
    & '.\tools\Archive-Packages.ps1'
    Get-FileHash -Algorithm SHA256 -LiteralPath '.\dist\QigeDesk.exe',$zip | Format-List
} finally { Pop-Location }
