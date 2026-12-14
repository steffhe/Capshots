# Known issues and limitations

Only verified items. Remove an entry when it's fixed.

## Verified

- **Offline Unity tests:** `NetworkSmokeTests` (PlayMode) start single-player Fusion sessions with bots and rebuild them as a host migration would, but prediction, latency and several connected clients are only checked by play-testing (see the network checklist in [testing](../technical/testing.md#network-checklist)).
- **Browser hosting:** a browser host always uses Photon's relay (no direct connection), so it may add latency for distant players. Quick play prefers Windows hosts, but a browser player who finds no room still hosts one.
- **Friends and parties:** Friends supports presence and joining a room. A single room holds the squad between maps. See [friends and presence](../gameplay/ui-audio-visuals.md#friends-and-presence).
- **No server-side statistics:** challenges and lifetime stats live in the profile, synced between devices by `CloudProfile`; there are no global leaderboards, and the opt-in `Telemetry` only sends anonymous reports.
- **Exclusive cosmetics are taken on trust:** the host accepts any exclusive cap or face a player registers (`Manager.RPC_Register`, `RPC_SetHat`, `RPC_SetFace`; `LobbyRoom` likewise), and the player level that unlocks the rest is sent on trust too. Cloud profiles don't change this: each client writes its own Cloud Save data and `ProfileMerge` only raises progress, so an edited local profile uploads itself, and since matches are player-hosted no trusted server sees an Outbreak run being won. Real verification would need a dedicated server or server-run (Cloud Code) match results. Only cosmetics are affected.
