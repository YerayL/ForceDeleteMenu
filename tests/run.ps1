$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source = Join-Path $PSScriptRoot '..\src'
$output = Join-Path $PSScriptRoot 'bin\Regression.exe'
[void][IO.Directory]::CreateDirectory((Split-Path -Parent $output))

$files = @("$source\Native.cs", "$source\Owners.cs", "$source\Engine.cs", "$PSScriptRoot\Regression.cs")
& $compiler /nologo /codepage:65001 /platform:x64 /target:exe "/out:$output" @files
if ($LASTEXITCODE -ne 0) { throw 'Failed to build the regression tests.' }
& $output
if ($LASTEXITCODE -ne 0) { throw 'Regression tests failed.' }
