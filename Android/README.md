# UnityRay for Android

This is the Android preview of the Windows Simple Mode client. It targets Android 16 and runs on Android 10 or newer with an up-to-date Android System WebView. Supported ABIs are arm64-v8a and x86_64. It has a separate application ID, local profile store and release signing identity.

## Install

Download [UnityRay 0.1.2 for Android](https://github.com/Gj4meZ/UnityRay/releases/download/android-v0.1.2/UnityRay-0.1.2-android.apk) on your phone and open the APK. If you already use the signed 0.1.0 or 0.1.1 build, install the update over it to keep your profiles.

## Connect

1. Open **Servers**. Paste an HTTPS subscription, share links, base64 feed or Xray outbound JSON and tap **Import**. **Add server** opens the same editor used on Windows. Only import profiles you trust.
2. Pick a server, choose **VPN (TUN)** or **Set Proxy**, then tap the power button. Android requests VPN permission for a tunnel. The app checks HTTPS through the local proxy and, for automatic tunnel DNS, checks a lookup of example.com. A failed check keeps the service active so traffic does not silently switch to the direct network. Tap the IP row to retry, or the power button to stop.
3. Open **Routing** in each mode to set application filters, destination rules and Iran Direct. **Apply** restarts a running session. The two modes remember their own rules.
4. Disconnect from Home or the foreground notification.

| Mode | Traffic handled |
| --- | --- |
| VPN (TUN) | Android VPN for all apps, only selected apps, or all except selected apps. The client itself stays outside the tunnel. |
| Set Proxy · All apps (default) | Android VPN covers all apps except UnityRay. It also advertises the local HTTP proxy to compatible apps. Other clients use the VPN routes automatically. |
| Set Proxy · Only selected apps / All except selected apps | The local listener stays available. The Android VPN uses the chosen application filter. |
| Set Proxy · Local proxy only | No VPN. Configure HTTP or SOCKS5 on 127.0.0.1, port 10808 by default, in each accepting app. |

On the first launch after upgrading from 0.1.0 or 0.1.1, Set Proxy switches to All apps. The previous package list remains available when selecting a filter. Subsequent changes are saved independently of VPN (TUN). Destination rules still apply. The [Android HTTP proxy setting](https://developer.android.com/reference/android/net/VpnService.Builder#setHttpProxy(android.net.ProxyInfo)) is a hint for compatible apps. The VPN handles traffic from clients that ignore it.

The local proxy is available in TUN mode as well. LAN sharing opens it on all IPv4 interfaces without authentication. Leave this off on untrusted networks. The Android VPN occupies the system VPN slot. Apps with the same Android UID share routing. The activity panel excludes ambiguous shared UIDs and retains identified packages for 90 seconds. You can pause it or type a package name in Routing if the app is missing.

Block, force proxy and direct rules take precedence in that order. Iran Direct uses the repository's bundled GeoIP and GeoSite files. Sniffing recognizes supported HTTP, TLS and QUIC names. Some connections only expose an IP. DNS and UDP behavior depends on the upstream. For games use a UDP-capable server. An HTTP upstream cannot transport arbitrary UDP.

## Security and diagnostics

- Local profiles and startup configuration are encrypted with an Android Keystore key. App backups and screenshots are disabled. Clearing app data or uninstalling removes the profiles.
- **Always-on VPN** uses the last saved VPN configuration. Connect in TUN mode first. Enable Always-on and optionally **Block connections without VPN** under [Android VPN settings](https://developer.android.com/develop/connectivity/vpn). Excluded apps can lose internet access with blocking enabled. Disable Always-on before changing to local proxy only.
- The local WebView loads bundled assets. JavaScript cannot navigate to external pages or fetch network resources directly. The app fetches HTTPS feeds directly outside the tunnel. Public IP checks use ipify with Amazon as a fallback before connecting and through the proxy afterwards. The IP option is on by default, including upgrades. Disable it in Settings to use a Google HTTPS connectivity check alone. For the local proxy these three health-check domains are routed through the server ahead of direct rules. Whoer opens in the external browser, which follows that browser's own route.
- **Automatic DNS** sends tunnel lookups to Cloudflare and Google over HTTPS in parallel through Xray for 1.1.1.1 or 8.8.8.8. Other configured IPs use DNS over TCP only on that resolver. **Original** preserves the previous UDP/TCP behavior. Android Private DNS and apps using their own resolvers can take different paths. See the [Xray DNS settings](https://xtls.github.io/en/config/dns.html) and [DNS outbound](https://xtls.github.io/en/config/outbounds/dns.html).
- **Gaming** sends five UDP DNS queries per candidate to 1.1.1.1. Ranking uses mean delay, variation and loss. Optional history contributes 15% for up to six hours on the same profile and core. Results describe the probe, not a game's actual network. Adaptive MTU uses an interface estimate at connection time.
- Xray handles VPN, routing, counters and local listeners in both modes. The optional sing-box upstream supports compatible VLESS and Trojan profiles. Xray supports additional protocols and raw outbound profiles. The client converts legacy single-server Windows JSON to the current Xray schema. Unsupported transports and multi-endpoint JSON may need manual editing.
- Windows Proxifier, Windows Firewall rules, browser-specific WebRTC filtering, the experimental Dual Path relay and automatic Windows installer and core updates are not included. The optional UDP limit covers all routed apps except UDP port 53. Android currently gets core and rule updates with a new APK.

## Build and verify on Windows

Use JDK 17, Gradle 8.13, Android SDK platform 36 and build tools 35.0.0. Set JAVA_HOME and ANDROID_HOME. Run these commands at the repository root.

```powershell
node --test Android/tests/config.cjs
.\Android\build.ps1 -Release
gradle -p Android lintRelease
```

The build script stages the pinned libraries before lint runs. Pass -Gradle with a path to gradle.bat if needed. Use -Offline to reuse verified downloads and cached Gradle dependencies. Without -Release the output is a debug APK.

The release artifact is dist/Android/UnityRay-0.1.2-android.apk. The first local release generates a signing key under Android/signing and protects its password using Windows DPAPI. Keep that directory private and back up the key and password securely. Future APK updates require the same signing identity. The password file is tied to the Windows account and machine. Never commit these files.

For an isolated emulator smoke test run `node Android/tests/echo.cjs` on the host. Import the sample link in that file on the emulator and connect in TUN mode. Run `echo UnityTest | nc -w 3 192.0.2.42 1443` in the emulator shell. The expected response is `vless-ok`. The fixture binds to host loopback, never forwards traffic and stops accepting connections after five minutes.

## Dependencies

The build verifies pinned SHA-256 digests for [AndroidLibXrayLite](https://github.com/2dust/AndroidLibXrayLite/tree/v26.12.22) and [sing-box](https://github.com/SagerNet/sing-box/tree/v1.14.11). It reuses repository UI assets, font notices and the offline Iran rules. Review each upstream license and corresponding source distribution obligations before redistributing the APK.
