$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$files=Get-ChildItem -LiteralPath . -Filter '*.cs' -File | Where-Object Name -NotIn 'NetworkEvents.cs' | ForEach-Object FullName
& $compiler /nologo /platform:x64 /target:exe /main:Offline /out:.build\Offline.exe /r:.build/Microsoft.Web.WebView2.Core.dll /r:.build/Microsoft.Web.WebView2.WinForms.dll /r:System.Security.dll /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.Web.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /codepage:65001 tests\Offline.cs $files
if($LASTEXITCODE) {throw 'Test compilation failed'}
node tests/loopback.cjs
if($LASTEXITCODE) {throw 'Test failed'}
