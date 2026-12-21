param([switch]$Test, [switch]$HardwareTest)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $options = @('/nologo','/platform:x64','/optimize+','/codepage:65001','/resource:Palette.xaml,Palette.xaml',
        "/reference:$fx\WPF\PresentationFramework.dll","/reference:$fx\WPF\WindowsBase.dll",
        "/reference:$fx\WPF\PresentationCore.dll","/reference:$fx\System.Xaml.dll",
        "/reference:$fx\System.Windows.Forms.dll","/reference:$fx\System.Drawing.dll","/reference:$fx\System.Management.dll")
    $options += "/reference:$fx\System.Net.Http.dll","/reference:$fx\System.Runtime.Serialization.dll"
    $src = 'Keyboard.cs','DriverSources.cs','Palette.cs','Visuals.cs','Effects.cs','Tray.cs','Updates.cs'
    & "$fx\csc.exe" /nologo /target:exe /out:Icon.exe "/reference:$fx\System.Drawing.dll" Icon.cs
    if ($LASTEXITCODE -ne 0) { throw 'Icon compiler failed' }
    & '.\Icon.exe'
    if ($LASTEXITCODE -ne 0) { throw 'Icon creation failed' }
    & "$fx\csc.exe" @options /target:winexe /win32manifest:Palette.manifest /win32icon:Palette.ico /out:Palitra.exe @src
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    Get-Item -LiteralPath 'Palitra.exe' | Select-Object Name, Length
    foreach($check in 'Test','Integration'){
        if(($check -eq 'Test' -and !$Test) -or ($check -eq 'Integration' -and !$HardwareTest)){ continue }
        if(!(Test-Path -LiteralPath work)){ New-Item -ItemType Directory -Path work | Out-Null }
        $entry=if($check -eq 'Test'){'Verify'}else{'Integration'}
        & "$fx\csc.exe" @options /target:exe "/main:$entry" /win32manifest:Palette.manifest /win32icon:Palette.ico "/out:$check.exe" @src "tests\$check.cs"
        if ($LASTEXITCODE -ne 0) { throw 'Test compiler failed' }
        & ".\$check.exe"
        if ($LASTEXITCODE -ne 0) { throw 'Test failed' }
    }
} finally {
    Pop-Location
}
