$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot

$webViewFiles = @('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll')
if ($webViewFiles | Where-Object { -not (Test-Path -LiteralPath $_ -PathType Leaf) }) {
    $cache = Join-Path $PSScriptRoot '.build'
    New-Item -ItemType Directory -Path $cache -Force | Out-Null
    $version = '1.0.2903.40'
    $archive = Join-Path $cache "webview2-$version.zip"
    $package = Join-Path $cache "webview2-$version"
    Invoke-WebRequest -UseBasicParsing -Uri "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$version/microsoft.web.webview2.$version.nupkg" -OutFile $archive
    Expand-Archive -LiteralPath $archive -DestinationPath $package -Force
    Copy-Item -LiteralPath (Join-Path $package 'lib/net462/Microsoft.Web.WebView2.Core.dll') -Destination .
    Copy-Item -LiteralPath (Join-Path $package 'lib/net462/Microsoft.Web.WebView2.WinForms.dll') -Destination .
    Copy-Item -LiteralPath (Join-Path $package 'runtimes/win-x64/native/WebView2Loader.dll') -Destination .
}

& C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /platform:x64 /define:WATCHER /out:UnityEdgeGuard.exe /r:System.Windows.Forms.dll ProxyGuard.cs NetworkEvents.cs NetworkProtection.cs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /r:Microsoft.Web.WebView2.Core.dll /r:Microsoft.Web.WebView2.WinForms.dll /r:System.Security.dll /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.Web.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /codepage:65001 /win32icon:UnityEdge.ico /resource:UnityEdge.ico /target:winexe /platform:x64 /out:UnityRay.exe UnityEdge.cs DelayBatch.cs Profile.cs XrayLinks.cs Cores.cs Iran.cs Traffic.cs AppUsage.cs SubscriptionRoutes.cs ProxifierSession.cs ProxyGuard.cs CoreLifetime.cs NetworkProtection.cs
exit $LASTEXITCODE
