$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $fw = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
    $csc = "$fw\csc.exe"
    New-Item -ItemType Directory -Force -Path bin | Out-Null
    $common = @('/nologo','/codepage:65001','/optimize+','/win32manifest:src\Blackout.manifest',
        '/win32icon:src\Blackout.ico','/resource:src\Settings.xaml,Settings.xaml',"/lib:$fw\WPF",
        '/r:WindowsBase.dll,PresentationFramework.dll,PresentationCore.dll,System.Xaml.dll,WindowsFormsIntegration.dll,System.Management.dll')
    $sources = @(Get-ChildItem .\src\*.cs | Sort-Object Name | ForEach-Object { $_.FullName })
    & $csc /target:winexe /out:bin\装死.exe @common @sources
    if ($LASTEXITCODE) { throw 'StillHost build failed' }
    Write-Output 'Built bin\装死.exe'
} finally { Pop-Location }
