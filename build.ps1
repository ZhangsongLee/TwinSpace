param([string]$Output = 'TwinSpace.exe',[switch]$Tests)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
$compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Requires .NET Framework 4.x (x64)' }
$sourceFiles = (Get-ChildItem -LiteralPath 'src' -Filter '*.cs').FullName
$common = @('/nologo','/codepage:65001','/optimize+','/platform:x64','/r:System.Web.Extensions.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Core.dll')
$work = Join-Path $env:TEMP ('TwinSpaceBuild-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$draw = Join-Path $work 'IconMaker.exe'
$icon = Join-Path $work 'app.ico'
& $compiler @common /target:exe /define:ICON "/out:$draw" src\Art.cs
if ($LASTEXITCODE) { throw 'Icon compilation failed' }
& $draw $icon
if ($LASTEXITCODE) { throw 'Icon generation failed' }
if ($Tests) {
    & $compiler @common /define:CHECKS /target:exe /main:TwinSpace.Checks "/win32icon:$icon" "/out:$Output" @sourceFiles tests\Checks.cs
} else {
    & $compiler @common /target:winexe "/win32icon:$icon" "/out:$Output" @sourceFiles
}
if ($LASTEXITCODE) { throw 'Compilation failed' }
Get-Item -LiteralPath $Output | Select-Object FullName,Length
Remove-Item -LiteralPath $draw,$icon
Remove-Item -LiteralPath $work
} finally {
    Pop-Location
}
