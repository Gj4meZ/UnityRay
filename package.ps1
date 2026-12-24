param(
    [string]$MakeNSIS = "${env:ProgramFiles(x86)}\NSIS\makensis.exe",
    [switch]$InstallerOnly
)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$stage = Join-Path $PSScriptRoot ('.build\package-' + [guid]::NewGuid())
$payload = Join-Path $stage 'UnityRay'
& .\build.ps1 -Release -OutputDirectory $payload
if ($LASTEXITCODE) { throw 'Build failed' }
$version = [Reflection.AssemblyName]::GetAssemblyName("$payload\UnityRay.exe").Version.ToString(3)
$out = Join-Path $PSScriptRoot "dist\release-$version"
New-Item -ItemType Directory -Path $out | Out-Null
$files = Get-ChildItem -LiteralPath $payload -Recurse -File -Force
if ($files | Where-Object { $_.Name -match '^(profiles\.bin|subscriptions?\.)|\.(log|json|db|bak|tmp)$' }) {
    throw 'Unexpected runtime files in release'
}
# Remove only shipped files on uninstall. Keep user files and settings intact.
$remove = foreach ($file in $files) {
    'Delete "$INSTDIR\' + $file.FullName.Substring($payload.Length + 1) + '"'
}
$remove += foreach ($dir in (Get-ChildItem $payload -Recurse -Directory | Sort-Object FullName -Descending)) {
    'RMDir "$INSTDIR\' + $dir.FullName.Substring($payload.Length + 1) + '"'
}
Set-Content "$stage\remove.nsh" -Value $remove -Encoding ascii
& $MakeNSIS /V2 "/DVERSION=$version" "/DSTAGE=$stage" "/DOUTPUT=$out" .\installer.nsi
if ($LASTEXITCODE) { throw 'Installer build failed' }
if (!$InstallerOnly) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($payload,"$out\UnityRay-$version-windows-x64-portable.zip",[IO.Compression.CompressionLevel]::Optimal,$true)
}
Get-ChildItem -LiteralPath $out -File | Get-FileHash -Algorithm SHA256
