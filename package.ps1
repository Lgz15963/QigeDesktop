$ErrorActionPreference="Stop"
Push-Location -LiteralPath $PSScriptRoot
try {
    & '.\build.ps1' -Test
    Copy-Item -LiteralPath '.\build\preview.png' -Destination '.\dist\预览.png' -Force
    Copy-Item -LiteralPath '.\build\monitor-settings.png' -Destination '.\dist\任务栏设置.png' -Force
    $doc=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'README.md'))
    $doc=$doc.Substring(0,$doc.IndexOf('## 构建与测试')).Replace('dist\QigeDesk.exe','QigeDesk.exe').Replace('dist/预览.png','预览.png').Replace('dist/任务栏设置.png','任务栏设置.png')
    [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'dist\使用说明.md'),$doc,[Text.UTF8Encoding]::new($true))
    $files=@('.\dist\QigeDesk.exe','.\dist\预览.png','.\dist\任务栏设置.png','.\dist\使用说明.md')
    $version=(Get-Item -LiteralPath '.\dist\QigeDesk.exe').VersionInfo.FileVersionRaw.ToString(3)
    $zip=".\dist\栖格桌面-$version-win-x64.zip"
    Compress-Archive -LiteralPath $files -DestinationPath $zip -Force
    Get-FileHash -Algorithm SHA256 -LiteralPath '.\dist\QigeDesk.exe',$zip | Format-List
} finally { Pop-Location }
