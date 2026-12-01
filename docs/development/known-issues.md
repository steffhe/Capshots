# Known issues and limitations

Only verified items. Remove an entry when it's fixed.

## Verified

- **No automated network or PlayMode tests:** networking, prediction and host migration are only checked by play-testing (see the network checklist in [testing](../technical/testing.md#network-checklist)).
- **Browser hosting:** a browser host always uses Photon's relay (no direct connection), so it may add latency for distant players. Quick play prefers Windows hosts, but a browser player who finds no room still hosts one.
- **Rejoin after host migration:** a departed player's score is kept only by the host they left; after a migration a rejoining player starts on 0.
- **Friends and parties:** there is no friends list or presence; playing together still goes through room codes, invite links and staying in the room between maps.
- **Statistics are local:** challenges and lifetime stats live in the profile on each device or browser; there is no server-side analytics or account sync.

## Unverified / worth checking

- `Assets/AngeloMaN87/Prototype Map` is credited as no longer used by the Prototype map; whether any scene still references it hasn't been checked.
