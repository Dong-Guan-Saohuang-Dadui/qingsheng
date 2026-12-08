param([switch]$SelfTest)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$compilerOptions = @('/nologo','/target:winexe','/platform:x64','/optimize+')
$sources = @('XunfeiLite.cs','Settings.cs','Desktop.cs','Continuous.cs','About.cs')
if ($SelfTest) {
 $compilerOptions += @('/define:TESTING','/out:XunfeiLite.Tests.exe')
 $sources += @('FeatureTests.cs','ContinuousTests.cs')
} else { $compilerOptions += '/out:XunfeiLite.exe' }
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" @compilerOptions /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.Security.dll @sources
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }


