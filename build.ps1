[CmdletBinding()]
param([switch] $PackageOnly)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Install .NET Framework 4.8 on Windows x64 to build this project.' }

Push-Location -LiteralPath $PSScriptRoot
try {
    $null = New-Item -ItemType Directory -Path dist -Force
    $common = @(
        '/nologo', '/target:winexe', '/optimize+', '/codepage:65001', '/platform:x64',
        '/win32icon:src\Trash.ico', '/win32manifest:src\app.manifest',
        "/r:$framework\WPF\WindowsBase.dll", "/r:$framework\WPF\PresentationCore.dll",
        "/r:$framework\WPF\PresentationFramework.dll", "/r:$framework\System.Xaml.dll"
    )
    if (-not $PackageOnly) {
        $sources = @('src\Native.cs', 'src\Owners.cs', 'src\Engine.cs', 'src\Dialog.cs')
        & $compiler @common /resource:src\Dialog.xaml,Dialog.xaml /out:dist\ForceDeleteMenu.exe @sources
        if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
    }
    $sha = (Get-FileHash -Algorithm SHA256 -LiteralPath 'dist\ForceDeleteMenu.exe').Hash
    $code = 'internal static class BuildHash { internal const string Expected = "' + $sha + '"; }'
    Set-Content -LiteralPath 'dist\BuildHash.cs' -Value $code -Encoding Ascii
    & $compiler @common /resource:setup\Setup.xaml,Setup.xaml /resource:LICENSE,LICENSE `
        /resource:dist\ForceDeleteMenu.exe,ForceDeleteMenu.exe /out:dist\ForceDeleteMenu-Setup-x64.exe `
        setup\MenuPackage.cs setup\Setup.cs dist\BuildHash.cs
    if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }
    $checksum = (Get-FileHash -Algorithm SHA256 -LiteralPath 'dist\ForceDeleteMenu-Setup-x64.exe').Hash.ToLowerInvariant()
    Set-Content -LiteralPath 'dist\SHA256SUMS.txt' -Encoding Ascii -Value "$checksum  ForceDeleteMenu-Setup-x64.exe"
    Write-Output "Built dist\ForceDeleteMenu-Setup-x64.exe ($checksum)"
}
finally {
    Pop-Location
}
