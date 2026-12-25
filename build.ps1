param(
    [string]$OutputDirectory = 'dist/UnityRay',
    [switch]$Release
)

$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot

$cache = Join-Path $PSScriptRoot '.build'
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if ($Release -and (Test-Path -LiteralPath $output) -and (Get-ChildItem -LiteralPath $output -Force | Select-Object -First 1)) {
    throw 'Use an empty or new output directory for a release build.'
}
New-Item -ItemType Directory -Force -Path $cache,$output | Out-Null
$webViewFiles = @('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll')
if ($webViewFiles | Where-Object { -not (Test-Path -LiteralPath (Join-Path $cache $_) -PathType Leaf) }) {
    $version = '1.0.2903.40'
    $archive = Join-Path $cache "webview2-$version.zip"
    $package = Join-Path $cache "webview2-$version"
    Invoke-WebRequest -UseBasicParsing -Uri "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$version/microsoft.web.webview2.$version.nupkg" -OutFile $archive
    Expand-Archive -LiteralPath $archive -DestinationPath $package -Force
    Copy-Item -LiteralPath (Join-Path $package 'lib/net462/Microsoft.Web.WebView2.Core.dll') -Destination $cache
    Copy-Item -LiteralPath (Join-Path $package 'lib/net462/Microsoft.Web.WebView2.WinForms.dll') -Destination $cache
    Copy-Item -LiteralPath (Join-Path $package 'runtimes/win-x64/native/WebView2Loader.dll') -Destination $cache
}

Add-Type -AssemblyName System.Drawing
$icon = Join-Path $cache 'UnityRay.ico'
$logo = [Drawing.Image]::FromFile((Resolve-Path -LiteralPath 'ui/logo.png').Path)
$small = [Drawing.Bitmap]::new($logo, 256, 256)
$png = [IO.MemoryStream]::new()
try {
    $small.Save($png, [Drawing.Imaging.ImageFormat]::Png)
    $writer = [IO.BinaryWriter]::new([IO.File]::Create($icon))
    try {
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]1)
        $writer.Write([uint32]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$png.Length)
        $writer.Write([uint32]22)
        $writer.Write($png.ToArray())
    } finally { $writer.Dispose() }
} finally {
    $png.Dispose()
    $small.Dispose()
    $logo.Dispose()
}

$compiler = Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
& $compiler /nologo /platform:x64 /define:WATCHER "/out:$output/UnityEdgeGuard.exe" /r:System.Windows.Forms.dll ProxyGuard.cs NetworkEvents.cs NetworkProtection.cs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& $compiler /nologo "/r:$cache/Microsoft.Web.WebView2.Core.dll" "/r:$cache/Microsoft.Web.WebView2.WinForms.dll" /r:System.Security.dll /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.Web.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /codepage:65001 "/win32icon:$icon" "/resource:$icon,UnityEdge.ico" /target:winexe /platform:x64 "/out:$output/UnityRay.exe" UnityEdge.cs WindowsRelease.cs Gaming.cs GameTransport.cs DelayBatch.cs Profile.cs ServerEditor.cs XrayLinks.cs Cores.cs Iran.cs Traffic.cs AppUsage.cs SubscriptionRoutes.cs ProxifierSession.cs ProxyGuard.cs CoreLifetime.cs NetworkProtection.cs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

foreach ($dll in $webViewFiles) { Copy-Item -LiteralPath (Join-Path $cache $dll) -Destination $output }
$outputUi = Join-Path $output 'ui'
$outputFlags = Join-Path $outputUi 'flags'
New-Item -ItemType Directory -Path $outputUi,$outputFlags -Force | Out-Null
$uiFiles = @(
    'index.html', 'app.js', 'gaming.js', 'details.js', 'app.css', 'gaming.css', 'theme.css', 'logo.png',
    'server-editor.js', 'server-editor.css', 'activity.js', 'activity.css',
    'fira-mono-latin-400-normal.woff2', 'inter-latin-wght-normal.woff2', 'material-symbols-outlined.woff2',
    'FiraMono-LICENSE.txt', 'Flags-LICENSE.txt', 'Inter-LICENSE.txt', 'Symbols-LICENSE.txt',
    'WebView2-LICENSE.txt', 'WebView2-NOTICE.txt'
)
foreach ($name in $uiFiles) {
    Copy-Item -LiteralPath (Join-Path 'ui' $name) -Destination $outputUi
}
Get-ChildItem -LiteralPath 'ui/flags' -File -Filter '*.svg' | Copy-Item -Destination $outputFlags
$cores = Join-Path $output 'cores'
$proxifier = Join-Path $cores 'proxifier'
New-Item -ItemType Directory -Path "$proxifier/Proxifier PE/Profiles" -Force | Out-Null
if (-not (Test-Path -LiteralPath "$cores/xray.txt") -or -not (Test-Path -LiteralPath "$cores/sing-box.txt")) {
    Expand-Archive -LiteralPath 'cores/offline/cores-windows-x64.zip' -DestinationPath $cores -Force
}
Expand-Archive -LiteralPath 'cores/offline/iran-rules.zip' -DestinationPath "$cores/iran-bundled" -Force
if (-not (Test-Path -LiteralPath "$proxifier/Proxifier PE/Proxifier.exe")) {
    Expand-Archive -LiteralPath 'cores/offline/ProxifierPE342.zip' -DestinationPath $proxifier -Force
}
Copy-Item -LiteralPath 'cores/offline/proxifier-v3-template.ppx' -Destination "$proxifier/Proxifier PE/Profiles/Default.ppx"
Copy-Item -LiteralPath 'cores/unityfier.ppx' -Destination $cores
Write-Output "Built $output/UnityRay.exe"
