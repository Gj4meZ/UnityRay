# UnityRay

UnityRay is a Windows x64 VPN and proxy client that can switch between Xray and sing-box. It accepts HTTPS subscriptions, including PasarGuard links, and individual share links.

## Getting started

1. Install the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) if Windows does not already have it.
2. Download the installer or portable ZIP from [Releases](https://github.com/Gj4meZ/UnityRay/releases/latest). Run the installer and open UnityRay from Start, or extract the entire ZIP and open UnityRay.exe. Both include Xray and sing-box. Both use the current Windows user's local settings.
3. **Iran Direct** can use the bundled GeoIP and GeoSite data on the first connection. Use **Routing → Update from GitHub** whenever you want to refresh the rules. A missing or incomplete update falls back to the bundled data.
4. On Home, press **Ctrl+V** to add a copied HTTPS subscription link, or import it from Subscriptions. Pasting while connected keeps the current server active.

| Mode | Behavior |
| --- | --- |
| Clear Proxy | Runs a loopback proxy at `127.0.0.1:10808` without enabling the Windows system proxy |
| Set Proxy | Enables the Windows system proxy for applications that honor it |
| VPN (TUN) | Routes traffic through a virtual network adapter and requests administrator access |
| Proxifier | Prefers installed Proxifier 4 and falls back to the bundled official Portable 3.42 trial. Automatically loads a temporary profile based on `cores/unityfier.ppx` |

**VPN (TUN), Gaming TUN and Proxifier** also temporarily set the Windows proxy to `127.0.0.1:10808` so browsers that follow system settings use HTTP CONNECT for HTTPS. This avoids relying on QUIC over UDP for those requests. Disconnecting normally restores previous proxy settings. Other applications can still use the tunnel or Proxifier.

**Gaming** includes a separate TUN preset. **Live Ping** is an HTTPS delay measurement through the active core. With **Iran Direct** selected, Iran rules send matching traffic directly and send other traffic through the proxy.

In **Simple Mode**, public IP and country are looked up via [ipwho.is](https://ipwhois.io/documentation). UnityRay uses the selected core while connected and the current Windows network while disconnected.

## Privacy controls

- **Kill Switch** requires administrator access and can be used with **Iran Direct**. Matching traffic still exits directly through the active core. If traffic stays blocked after a disconnect, use **Release lock** in the dashboard.
- **LAN sharing** is off by default. Enable it in **Settings → Network** on a trusted network to share the proxy on port `10808` or a custom port. Windows Firewall may need to allow incoming traffic on that port. Applying a LAN change while connected restarts the core.
- **WebRTC Limiter** restricts non-local UDP for detected browsers during the connection. Calls and QUIC may be affected. It does not cover every way a browser or application can disclose an IP address.

## Build from source

On Windows x64, run the following in PowerShell from the repository root.

```powershell
.\build.ps1
```

The script uses the .NET Framework 4.x C# compiler and fetches the pinned WebView2 SDK from NuGet when needed. It puts the app, UI, and dependencies in `dist/UnityRay/`. Keep that folder together when moving the build. Core updates are available from the **Cores** page.

The generated frontend is in `ui/`. To regenerate it from `ui-templates/`, install Python and Beautiful Soup and run `python ui-tools/prepare.py`.

For distribution, build into a fresh folder with `.\build.ps1 -Release -OutputDirectory dist/release`. Package that output folder only. Imported subscriptions are stored separately in the current user's local app data.

## Third-party components

- The core bundle contains the Windows x64 binaries for Xray-core and sing-box. Licenses are included beside the binaries. Corresponding source is available upstream for [Xray-core v26.11.9](https://github.com/XTLS/Xray-core/tree/v26.11.9) and [sing-box v1.14.10](https://github.com/SagerNet/sing-box/tree/v1.14.10).
- [Proxifier Portable 3.42](https://www.proxifier.com/download/legacy/) is the original vendor evaluation ZIP, included alongside the separate UnityRay profile. The [Proxifier license](https://www.proxifier.com/docs/win-v4/eula.html) applies.
- Iran rules come from [Iran-v2ray-rules](https://github.com/FDeghy/Iran-v2ray-rules) and [Iran-sing-box-rules](https://github.com/Chocolate4U/Iran-sing-box-rules). UI asset notices are in `ui/`.
