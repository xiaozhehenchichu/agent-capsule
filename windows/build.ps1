param([switch]$Test)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$bin = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Path $bin -Force | Out-Null
$src = @((Join-Path $PSScriptRoot 'Capsule.cs'), (Join-Path $PSScriptRoot 'Source.cs'))
$base = @('/nologo','/codepage:65001','/platform:x64','/optimize+','/warnaserror+')
& $compiler @base /target:winexe "/out:$bin\PaneBeacon.exe" @src
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
if ($Test) {
    $tests = Join-Path $PSScriptRoot '..\tests\SourceTests.cs'
    & $compiler @base /target:exe /main:SourceTests "/out:$bin\SourceTests.exe" @src $tests
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed' }
    & (Join-Path $bin 'SourceTests.exe')
    if ($LASTEXITCODE -ne 0) { throw 'Source tests failed' }
}
