# UnityRay

UnityRay is a VPN and proxy client for Windows x64 and Android. It supports Xray and sing-box, HTTPS subscriptions and individual share links.

**Android 10+** · [Download the Android preview](https://github.com/Gj4meZ/UnityRay/releases/tag/android-v0.1.2) or read the [Android guide](Android/README.md) for app routing and build instructions. The preview brings the Windows Simple Mode interface to arm64-v8a and x86_64 devices.

## Getting started on Windows

1. Install the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) if Windows does not already have it.
2. Download the Windows x64 installer from [Releases](https://github.com/Gj4meZ/UnityRay/releases/latest), run it, and open UnityRay from Start. The installer includes Xray and sing-box and uses the current Windows user's local settings.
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

## Network activity

On the dashboard, open **Options** in Simple Mode to see **Network activity**. Apps remain selectable for 60 seconds after their last observation. Hover over the list or focus a row with the keyboard to keep it in place. **Pause list** holds the current entries while speeds continue updating. The history clears when the session changes.

Select an app with **+ Proxifier** to review its executable path and save a VPN or Direct rule. Select an existing rule to change or remove it. These are the same application rules shown in **Routing** and used by UnityRay's temporary Proxifier profile. They apply on the next connection unless you check **Reconnect now**. Saving a rule does not change connection mode.

The monitor can include both direct and proxied traffic. A live VPN, Direct or Mixed label appears only when the core supplies that information. If a path is unavailable, choose the executable under **Routing**. The app monitor sleeps in Proxifier mode.

## Editing servers

Open **Servers** and select the pencil on a row, or use **Add server** for a standalone entry in **Subscriptions**. The address is the connection destination. Set **Host** and **SNI** separately if the transport and TLS handshake need different names. Choose the network and security type to see the applicable fields. ALPN accepts comma-separated values.

The selected core checks the configuration locally before saving. This checks syntax and core compatibility without testing remote connectivity. **Save & reconnect** restarts the active connection. Disconnect Gaming or release an active network lock before editing a protected session.

Edits stay in the encrypted local profile store. **Restore original** removes a local override. Subscription refresh matches the original server and preserves field changes. If a match is missing or ambiguous, the old subscription stays in place. **Xray JSON** stores a single complete outbound override, including its credentials, and requires Xray. Keep raw JSON private. UnityRay still manages routing, listeners and the runtime outbound tag.

## Gaming with Xray

1. Disconnect, choose **Xray** and open **Gaming**. Select **Add game** for a dedicated route or use **All apps** to keep normal application and Iran rules. A conflicting Direct rule must be changed before pinning a game.
2. Optionally enter part of a server name as a region filter and choose a network profile. Save and click **Find best route**. A scan runs in batches of up to 15. It scores UDP reply delay, jitter, tail latency, spikes and missing replies. Local history can contribute up to 15% of the ranking. Turn learning off or clear history to discard those records.
3. Enable **Gaming** and connect from Home. Game-specific routes use the selected executable's full path. The default route remains available to other programs. A route selection is scoped to the network and six-hour time window where it was measured. Run the test again after changing networks or subscriptions.

The default test sends small DNS questions through each candidate to 1.1.1.1. Resolver filtering or throttling can cause missing replies. These measurements describe the probe destination. Check the game's own telemetry for actual match latency. Adaptive MTU uses an adapter estimate by default. An optional [UDP relay](relay/README.md) enables padded packet tests, a short load sample, and Dual Path for one selected game's UDP. This is an experimental feature and requires a separately deployed relay. It cannot guarantee packet delivery or reduce every player's ping.

## Windows updates

The sidebar checks the latest 30 GitHub releases at startup and periodically. Click **Ready** for a manual check, or **Update Available** to download the newest compatible stable Windows installer. Simple Mode exposes the same action in the menu. The installer must follow the `vX.Y.Z` tag and `UnityRay-X.Y.Z-windows-x64-setup.exe` naming convention. GitHub must report the size and SHA-256 digest.

The client verifies the download and starts a cancellable five-second countdown. When the installer acknowledges the handoff, the app exits, ends the connection and restarts after installation. The app opens disconnected. Use this repository's current installer script for future releases so the handoff is supported.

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
