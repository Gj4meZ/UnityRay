# UnityRay UDP relay for Xray Gaming

The relay is optional. Run it on a server you control near the intended game region. A relay needs a reachable UDP port from both Xray exits, outbound access to approved game destinations and a clock synchronized with the clients. No panel credentials or subscription links are used.

## Setup

1. Install a supported Node.js LTS runtime. No npm dependencies are required. Run the server as an unprivileged user.
2. Generate a separate key for each deployment with `node -e "console.log(require('node:crypto').randomBytes(32).toString('base64'))"`. Keep it out of source control, logs and public releases. The server uses one key per UDP listener. Use separate listeners and keys for different users.
3. Save a private configuration file outside the repository. On Linux, restrict access to the service account. Replace the placeholder key with your values. The empty lists in this example enable authenticated probes only.

```json
{
  "bind": "0.0.0.0",
  "port": 42830,
  "key": "REPLACE_WITH_32_RANDOM_BYTES_AS_BASE64",
  "networks": [],
  "ports": []
}
```

4. Add only the game server CIDRs and UDP ports you are authorized to reach, for example `"networks": ["192.0.2.10/32"]` and `"ports": [27015, "27020-27030"]`. The example IP is reserved for documentation. Allow inbound UDP only from the required Xray exit addresses at the server firewall. Use an outbound firewall allowlist as well.
5. Start with `node relay/server.cjs /path/to/private-config.json`. Enter the server's reachable IP, UDP port and key in **Gaming → UDP relay & Dual Path**. For production, supervise the process and rotate keys as needed.
6. Select a game, enable **Dual Path**, save and run **Find best route** before connecting. Enable Gaming and connect from Home. Test the game outside a competitive match first.

## Behavior and limitations

- The relay uses AES-256-GCM datagrams. Each request carries a timestamp and stream and sequence identifiers. Both game paths need to support UDP forwarding. Probes test reachability to the relay only. Game traffic also needs to match both destination allowlists.
- For each active association and destination the relay keeps one outbound UDP socket. The first copy of a packet is forwarded and duplicate copies are discarded. The client also discards duplicate responses. Traffic can approach twice the normal game UDP usage during unstable periods. Connections can still break if both paths degrade, the relay restarts or the mapping expires.
- The client uses numeric IP destinations from the SOCKS5 UDP header. DNS names, fragmented SOCKS requests, packets over 2048 bytes including that header, and destinations outside the configured ranges are unsupported. Dual Path covers the selected executable's TUN UDP only. Its TCP connections use the primary Xray server and may have a different exit IP. Disable Dual Path for games requiring the same exit IP for both protocols.
- Each listener caps active destination mappings at 512, expires them after two idle minutes and accepts up to 4000 incoming packets per second. Restarting clears the in-memory replay and session state. Avoid sharing the key.
- The relay sees the destination and the game's own wire data after decapsulation. The operator should protect access and avoid logging payloads.

## Verification

From the repository on Windows, build with `./build.ps1 -OutputDirectory dist/UnityRay-0.2.0`, then run `./tests/offline.ps1`. The fixture launches a dedicated Xray process with loopback-only ports and a temporary local relay. The TUN config is validated without starting TUN. The fixture checks the game source port, reordering, both directions of duplicate suppression and updater integrity checks. `./tests/handoff.ps1` uses NSIS with a disposable test program under `.build` and skips installer registration and shortcuts.
