# Known issues and limitations

Only verified items. Remove an entry when it's fixed.

## Verified

- **Network tests run without real clients:** `NetworkSmokeTests` (PlayMode) start single-player Fusion sessions with bots and rebuild them as a host migration would, but prediction, latency and several connected clients are only checked by play-testing (see the network checklist in [testing](../technical/testing.md#network-checklist)).
- **Browser hosting:** a browser host always uses Photon's relay (no direct connection), so it may add latency for distant players. Quick play prefers Windows hosts, but a browser player who finds no room still hosts one.
- **Friends and parties:** there is no friends list or presence; playing together still goes through room codes, invite links and staying in the room between maps.
- **Statistics are local:** challenges and lifetime stats live in the profile on each device or browser; there is no server-side analytics or account sync.
- **Exclusive cosmetics are taken on trust:** the host accepts any exclusive hat or face a player registers (`Manager.RPC_Register`, `RPC_SetHat`, `RPC_SetFace`), since the Outbreak records that earn them are local to each player's profile. Only cosmetics are affected.
