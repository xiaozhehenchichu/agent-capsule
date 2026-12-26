param([switch]$Test)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$bin = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Path $bin -Force | Out-Null
$ico = Join-Path $PSScriptRoot 'agent-capsule.ico'
if (-not (Test-Path -LiteralPath $ico)) {
    throw "Missing icon file: $ico"
}
$src = @((Join-Path $PSScriptRoot 'Capsule.cs'), (Join-Path $PSScriptRoot 'Source.cs'))
$refs = @('/r:System.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Core.dll')
$base = @('/nologo', '/codepage:65001', '/platform:x64', '/optimize+', '/warnaserror+')
& $compiler @base @refs /target:winexe "/win32icon:$ico" "/out:$bin\AgentCapsule.exe" @src
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
if ($Test) {
    $tests = Join-Path $PSScriptRoot '..\tests\SourceTests.cs'
    & $compiler @base @refs /target:exe /main:SourceTests "/out:$bin\SourceTests.exe" @src $tests
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed' }
    & (Join-Path $bin 'SourceTests.exe')
    if ($LASTEXITCODE -ne 0) { throw 'Source tests failed' }
}
