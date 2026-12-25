param([switch]$Test, [switch]$Package, [string[]]$CheckArgs = @())

$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $fx = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
    if (-not (Test-Path -LiteralPath "$fx\csc.exe")) {
        $fx = Join-Path $env:windir 'Microsoft.NET\Framework\v4.0.30319'
    }
    $compiler = Join-Path $fx 'csc.exe'
    function Invoke-FrameMarkCompiler([string[]]$Options) {
        & $compiler /nologo /codepage:65001 /optimize+ /warn:4 @Options
        if ($LASTEXITCODE -ne 0) { throw 'FrameMark compilation failed.' }
    }

    New-Item -Path 'build','dist\1.4.0' -ItemType Directory -Force | Out-Null
    Invoke-FrameMarkCompiler @('/out:build\Icon.exe','/r:System.Drawing.dll','tools\Icon.cs')
    & .\build\Icon.exe 'build\FrameMark.ico'
    if ($LASTEXITCODE -ne 0) { throw 'Icon generation failed.' }

    $common = @(
        '/platform:anycpu', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Xaml.dll',
        '/r:System.Runtime.Serialization.dll', '/r:System.Net.Http.dll', '/r:System.Web.Extensions.dll',
        '/r:System.Xml.Linq.dll', "/r:$fx\WPF\WindowsBase.dll", "/r:$fx\WPF\PresentationCore.dll",
        "/r:$fx\WPF\PresentationFramework.dll", '/win32manifest:src\FrameMark.manifest',
        '/win32icon:build\FrameMark.ico', '/resource:build\FrameMark.ico,FrameMark.ico',
        '/resource:assets\Main.xaml,Main.xaml'
    )
    $common += @(Get-ChildItem -LiteralPath 'src' -Filter '*.cs' -File | ForEach-Object { $_.FullName })
    Invoke-FrameMarkCompiler (@('/target:winexe','/out:dist\1.4.0\FrameMark.exe','/main:FrameMark.Program') + $common)
    if ($Test) {
        $checks = @(Get-ChildItem -LiteralPath 'tests' -Filter '*.cs' -File | ForEach-Object { $_.FullName })
        Invoke-FrameMarkCompiler (@('/target:exe','/debug:pdbonly','/define:CHECKS','/out:build\Checks.exe','/main:FrameMark.Checks') + $common + $checks)
        & .\build\Checks.exe @CheckArgs
        if ($LASTEXITCODE -ne 0) { throw 'FrameMark checks failed.' }
    }
    if ($Package) {
        Copy-Item -LiteralPath 'README.md' -Destination 'dist\1.4.0\README.md' -Force
        Compress-Archive -LiteralPath 'dist\1.4.0\FrameMark.exe','README.md' -DestinationPath 'dist\1.4.0\FrameMark-Windows.zip' -Force
    }
}
finally {
    Pop-Location
}
