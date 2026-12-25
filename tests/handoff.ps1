param(
    [string]$MakeNSIS = (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'NSIS\makensis.exe')
)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$root=Join-Path $PWD ('.build\update check '+[Guid]::NewGuid())
$destination=Join-Path $root 'temporary app'
New-Item -ItemType Directory -Path $destination | Out-Null
$compiler=Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
& $compiler /nologo /target:winexe "/out:$destination\UnityRay.exe" .\tests\UpdateFixture.cs
if($LASTEXITCODE) {throw 'Fixture compilation failed'}
# Exercise the real .onInit, handoff and relaunch callbacks. No registry or shortcut operations.
$script=Get-Content -Raw -LiteralPath 'installer.nsi'
$body=$script.Substring(0,$script.IndexOf("`nSection" )).TrimEnd()
if(!$body.Contains('Function .onInstSuccess') -or $body.Contains('WriteReg')) {throw 'Unsafe fixture body'}
$body+=[Environment]::NewLine + @'
Section
  StrCmp $Updating 1 0 fail
  SetOutPath "$INSTDIR"
  FileOpen $0 "$INSTDIR\installed.txt" w
  FileWrite $0 "Test only"
  FileClose $0
  Goto done
  fail:
    Abort
  done:
SectionEnd
Section "Uninstall"
SectionEnd
'@
Set-Content -LiteralPath "$root\fixture.nsi" -Value $body -Encoding UTF8
& $makeNSIS /V2 "/DVERSION=0.2.1" "/DOUTPUT=$root" "$root\fixture.nsi"
if($LASTEXITCODE) {throw 'NSIS compilation failed'}
$app=Start-Process -FilePath "$destination\UnityRay.exe" -ArgumentList ('"'+$root+'\UnityRay-0.2.1-windows-x64-setup.exe"') -WindowStyle Hidden -PassThru
if(!$app.WaitForExit(17000) -or $app.ExitCode -ne 0) {throw 'Installer did not acknowledge handoff'}
for($i=0;$i -lt 100;$i++) {
    if(Test-Path -LiteralPath "$destination\reopened.txt") {Write-Output 'OK installer acknowledged, waited for process exit and restarted the isolated test app';return}
    Start-Sleep -Milliseconds 100
}
throw 'Installer did not relaunch the fixture'
