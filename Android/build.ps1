param([string]$Gradle = 'gradle', [switch]$Offline, [switch]$Release)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
$dir = '../.build/android-deps'
New-Item -Force -ItemType Directory $dir | Out-Null
function Get-CoreAsset($source, $hash) {
    $path = Join-Path $dir (Split-Path $source -Leaf)
    if (!(Test-Path $path) -or (Get-FileHash $path).Hash -ne $hash) {
        if ($Offline) { throw "Missing or invalid $path" }
        curl.exe -fsSL --retry 4 --retry-all-errors "https://github.com/$source" -o "$path.partial"
        if ($LASTEXITCODE -or (Get-FileHash "$path.partial").Hash -ne $hash) { throw "Invalid download for $path" }
        Move-Item -LiteralPath "$path.partial" -Destination $path -Force
    }
}
Get-CoreAsset '2dust/AndroidLibXrayLite/releases/download/v26.12.22/libv2ray.aar' '6dd2e2a0d7a07713790b96109020667594db920153c5a0e924a7dbfa166330e0'
Get-CoreAsset 'SagerNet/sing-box/releases/download/v1.14.11/sing-box-1.14.11-android-arm64.tar.gz' '04aa5868820357d39117ae30ac895651338947fa8d4b1c200206ece192258406'
Get-CoreAsset 'SagerNet/sing-box/releases/download/v1.14.11/sing-box-1.14.11-android-amd64.tar.gz' '7b19a2b181be2aca66cb909ec45516b61f7057b08554487fab1d0328a0fd56da'
$task = if ($Release) { 'assembleRelease' } else { 'assembleDebug' }
$options = @($task, '--console=plain')
if ($Offline) { $options += '--offline' }
& $Gradle @options
if ($LASTEXITCODE) { throw 'Android build failed' }
New-Item -Force -ItemType Directory '../dist/Android' | Out-Null
$target = '../dist/Android/UnityRay-0.1.2-android.apk'
if (!$Release) {
    $target = '../dist/Android/UnityRay-debug.apk'
    Copy-Item 'build/outputs/apk/debug/UnityRay-debug.apk' $target
} else {
    # Keep the install identity local. Never put signing secrets on a command line.
    $ks = 'signing/mobile.p12'
    $sealed = 'signing/password.dpapi'
    $signer = Join-Path $env:ANDROID_HOME 'build-tools/35.0.0/apksigner.bat'
    if (!(Test-Path $ks) -and !(Test-Path $sealed)) {
        New-Item -Force -ItemType Directory signing | Out-Null
        $random = [byte[]]::new(32)
        [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($random)
        $env:UNITYRAY_SIGN_PW = [Convert]::ToBase64String($random)
        ConvertTo-SecureString $env:UNITYRAY_SIGN_PW -AsPlainText -Force | ConvertFrom-SecureString | Set-Content $sealed
        & "$env:JAVA_HOME/bin/keytool.exe" -genkeypair -keystore $ks -storetype PKCS12 -alias unityray -keyalg RSA -keysize 3072 -validity 10000 -dname 'CN=UnityRay Android local build' -storepass:env UNITYRAY_SIGN_PW
        if ($LASTEXITCODE) { throw 'Unable to generate local signing key' }
    } else {
        $pw = Get-Content $sealed | ConvertTo-SecureString
        $env:UNITYRAY_SIGN_PW = [System.Net.NetworkCredential]::new('', $pw).Password
    }
    & $signer sign --ks $ks --ks-pass env:UNITYRAY_SIGN_PW --out $target 'build/outputs/apk/release/UnityRay-release-unsigned.apk'
    if ($LASTEXITCODE) { throw 'APK signing failed' }
    & $signer verify --verbose $target
    if ($LASTEXITCODE) { throw 'APK signature check failed' }
}
Get-FileHash $target
} finally {
    if ($Release) { $env:UNITYRAY_SIGN_PW = $null }
    Pop-Location
}
