# UnityRay

UnityRay is a Windows x64 VPN and proxy client that can switch between Xray and sing-box. It accepts HTTPS subscriptions, including PasarGuard links, and individual share links.

## Getting started

1. Install the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) if Windows does not already have it.
2. Build the client as described below, then open `UnityRay.exe`.
3. In **Cores**, download Xray and sing-box from their upstream GitHub releases. In **Routing**, select **Update from GitHub** to install the Iran rule sets before using **Iran Direct**.
4. Import your subscription, select a server, and connect.

| Mode | Behavior |
| --- | --- |
| Clear Proxy | Runs a loopback proxy at `127.0.0.1:10808` without enabling the Windows system proxy |
| Set Proxy | Enables the Windows system proxy for applications that honor it |
| VPN (TUN) | Routes traffic through a virtual network adapter and requests administrator access |
| Proxifier | Uses an installed copy of Proxifier 4 with a temporary session profile |

**Gaming** includes a separate TUN preset. **Live Ping** is an HTTPS delay measurement through the active core. With **Iran Direct** selected, Iran rules send matching traffic directly and send other traffic through the proxy.

## Privacy controls

- **Kill Switch** requires administrator access and uses Global Proxy while enabled. If traffic stays blocked after a disconnect, use **Release lock** in the dashboard.
- **WebRTC Limiter** restricts non-local UDP for detected browsers during the connection. Calls and QUIC may be affected. It does not cover every way a browser or application can disclose an IP address.

## Build from source

On Windows x64, run the following in PowerShell from the repository root.

```powershell
.\build.ps1
```

The script uses the .NET Framework 4.x C# compiler, fetches the pinned WebView2 SDK from NuGet when needed, and builds `UnityRay.exe` and `UnityEdgeGuard.exe`. Run the app from the repository folder so it can find `ui/` and `cores/`. The frontend is included as built files. To regenerate it, install Python and Beautiful Soup and run `python ui-tools/prepare.py`.

## Third-party components

[Xray-core](https://github.com/XTLS/Xray-core), [sing-box](https://github.com/SagerNet/sing-box), [Iran Xray rules](https://github.com/FDeghy/Iran-v2ray-rules), [Iran sing-box rules](https://github.com/Chocolate4U/Iran-sing-box-rules), and [Proxifier](https://www.proxifier.com/) are distributed separately under their own terms. See the notices in `ui/` for the bundled assets.
