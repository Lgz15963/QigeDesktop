param([switch]$Test, [switch]$TestOnly, [string]$Compiler, [switch]$Headless)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    if (!$Compiler) {
        $finder=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
        if (Test-Path -LiteralPath $finder) {
            $Compiler= & $finder -latest -products '*' -find 'MSBuild\Current\Bin\Roslyn\csc.exe' | Select-Object -First 1
        }
    }
    if (!$Compiler -or !(Test-Path -LiteralPath $Compiler)) {throw '未找到 Roslyn csc.exe。请安装 VS 2022 Build Tools 的 MSBuild 组件，或用 -Compiler 指定编译器。'}
    foreach($dir in @('build','dist')){New-Item -ItemType Directory -Path $dir -Force | Out-Null}
    if(!(Test-Path -LiteralPath 'assets\Qige.ico')){ & '.\tools\Icon.ps1' }
    $refs = @('mscorlib','System','System.Core','System.Drawing','System.Web.Extensions','System.Xml','System.Xaml','System.Windows.Forms','WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework','WPF\UIAutomationClient','WPF\UIAutomationTypes','Microsoft.CSharp')
    $options=@('/nologo','/noconfig','/nostdlib+','/langversion:latest','/codepage:65001','/platform:x64','/deterministic','/optimize+','/win32manifest:src\app.manifest','/win32icon:assets\Qige.ico','/resource:assets\Qige.ico,Qige.ico','/resource:src\Theme.xaml,Theme.xaml')
    $options+='/resource:LICENSE,LICENSE'
    $options+=@($refs | ForEach-Object { "/reference:$fx\$_.dll" })
    $src=@(Get-ChildItem -LiteralPath src -Filter *.cs | ForEach-Object { $_.FullName })
    if(!$TestOnly) {
        & $Compiler @options /target:winexe /main:Qige.Program /out:dist\QigeDesk.exe @src
        if($LASTEXITCODE -ne 0){ throw '应用程序编译失败' }
    }
    if($Test -or $TestOnly) {
        $testFiles=@(Get-ChildItem -LiteralPath tests -Filter *.cs | ForEach-Object { $_.FullName })
        & $Compiler @options /define:QIGE_TEST /target:exe /main:Qige.Tests /out:build\Tests.exe @src @testFiles
        if($LASTEXITCODE -ne 0){ throw '测试编译失败' }
        if($Headless) { & '.\build\Tests.exe' --headless }
        else { & '.\build\Tests.exe' }
        if($LASTEXITCODE -ne 0){ throw '测试未通过' }
    }
    if(!$TestOnly) {
        Get-Item -LiteralPath 'dist\QigeDesk.exe' | Select-Object FullName,Length,LastWriteTime
    }
} finally { Pop-Location }
