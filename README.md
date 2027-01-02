<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/brand/10_horizontal_transparent_white.png">
    <img src="docs/brand/11_horizontal_transparent_navy.png" alt="Capshots" width="640">
  </picture>
</p>

# Capshots

Capshots (formerly MultiplayerFPS) is a small online multiplayer first-person shooter made in Unity, started from Welton King's YouTube tutorial series. Every player is a little hovering drone wearing a cap, carrying one energy gun that transforms between four forms. Knock caps off with headshots, fight bots or friends, and play in the browser or on Windows.

Networking uses [Photon Fusion](https://www.photonengine.com/fusion) in Host mode: one player hosts and decides hits and scores, with lag compensation so shots count where they landed on the shooter's screen. Photon's cloud handles matchmaking and relaying, so nobody needs to run a server.

## Play

**In your browser:** [steffhe.github.io/Capshots](https://steffhe.github.io/Capshots/) (Chrome, Edge or Firefox on desktop; phones and tablets get touch controls). Click the game to lock the mouse; **Esc** releases it and opens the pause menu. A controller works after you press a button on it with the game open.

**On Windows:** download the installer (`Capshots-<version>-Setup.exe`, when available) from the [latest release](https://github.com/steffhe/Capshots/releases/latest). It lets you choose where to install, and the Capshots launcher keeps the game up to date. Alternatively, download the portable Windows ZIP, extract it and run `Capshots.exe`.

Pick a username, then **Quick play**, create a room, join one from the list, type a friend's 4-letter room code, or open an invite link. **Practice** plays offline against bots. Browser and Windows players on the same release can play together.

## Features

- **Online multiplayer** (Photon Fusion, Host mode): room list, quick play (starts a room with bots if none is open), room codes and invite links, a ready-up lobby for created rooms, host migration so a match survives the host leaving, and a Rejoin button if your connection drops or you refresh the page mid-match.
- **Eight competitive modes:** Free For All, Team Deathmatch, Cap Grab (a kill drops the victim's cap; grab it to score), Team Cap Grab, Domination (teams hold points A, B and C to score), Gun Game (climb through the gun forms, two kills each), Golden Cap (hold the one golden cap to score) and Cap Heist (steal the enemy team's cap and bring it home).
- **Co-op / Outbreak:** take on 13 objectives in Operation Patient Zero on Containment 09, or survive ten waves or go Endless on Test Site 07 and Office. Play solo, with bot squadmates or with up to four people online. [Mode details](docs/gameplay/match-and-modes.md#outbreak-foundation).
- **Friends:** add a friend by tag, see their activity and join an available room from the Friends tab.
- **Room options:** map, mode, bots and their skill, max players, and winning by kills (up to 50) or by time (1–20 minutes).
- **Bots:** up to 7, Easy/Normal/Hard, with personalities (balanced, rusher, sniper, grenadier). They play by the same rules as people and make room when people join.
- **One transforming energy gun:** shotgun, machine gun, pistol and sniper rifle forms sharing one self-refilling energy cell, each best at its own range, with headshot multipliers, damage falloff, aim-down-sights and a sniper scope.
- **Sticky plasma grenade:** cook it, throw it; it sticks to enemies. Recharges after 15 seconds.
- **Movement:** sprint, jump, crouch and slide.
- **Fair play touches:** smart spawns away from enemies, 3 s spawn protection, health regeneration, simultaneous kills trade.
- **Maps:** Orbit, Downtown, Lunar Outpost, Office (breakable glass walls around a courtyard garden) and Test Site 07 (a 1950s desert test town). Vote for the next map after each match.
- **Progression:** XP and levels saved to your profile, three daily challenges and a weekly one, lifetime stats, kill streaks and multi-kills, match awards and a results screen. 37 hats and 19 drone faces unlock as you level up (**Customize**).
- **Feedback and presentation:** hit markers, cap shot bursts, kill feed, damage direction, death cam and killer spectating, a directed map camera, ragdolls, and sounds and music generated in code.
- **Settings:** field of view, mouse and stick sensitivity, volumes, graphics quality, key rebinding, invert Y, hold or toggle sprint, camera effects (screen shake and speed FOV), FPS counter and a colour-blind palette.
- **Input:** keyboard and mouse, gamepads (with light aim assist), and touch controls on phones and tablets. Text chat; any player can be muted from the pause menu's **Players** list, where the host can also remove them.

## Controls

Keyboard and mouse bindings can be changed in **Settings** (main menu or pause menu).

| Action | Keyboard / mouse | Gamepad |
| --- | --- | --- |
| Move | `W` `A` `S` `D` / arrow keys | Left stick |
| Look | Mouse | Right stick |
| Shoot | Left mouse button | Right trigger |
| Aim | Right mouse button | Left trigger |
| Swap energy cell | `R` | X / Square |
| Plasma grenade (hold to cook, release to throw) | `G` | Y / Triangle |
| Change gun form | `1` shotgun, `2` machine gun, `3` pistol, `4` sniper / mouse wheel | Bumpers |
| Sprint | `Shift` (hold, or toggle in settings) | Left stick press (toggles) |
| Jump | `Space` | A / Cross |
| Crouch (slides while sprinting) | `Left Ctrl` or `C` (only `C` in the browser) | B / Circle |
| Slide only | – | D-pad right |
| Snatch cap / shove | `E` | Right stick press |
| Scoreboard | Hold `Tab` | View / Select |
| Chat | `T` or `Enter` | – |
| Pause | `Esc` | Menu / Start |
| Ready up (in a lobby) | `F` | D-pad up (View in the squad hangar lobby) |
| Ping (Outbreak) | `Q` / middle mouse | D-pad left |
| Emote: tap for your favourite, hold for all | `B` | D-pad down (lobby and awards screen: right stick press) |

**Touch (phones and tablets, held sideways):** drag on the lower left to move (push far forward to sprint), drag anywhere else to look. On-screen buttons: FIRE, AIM (toggle), JUMP, CROUCH (slides while sprinting), RELOAD, NADE, SWAP, SCORE and pause, plus EMOTE when nobody is shooting and PING in Outbreak. A connected keyboard and mouse also work.

## Getting started (from source)

1. Install [Unity](https://unity.com/download) **6000.6.9f1** (Unity 6).
2. Clone the repository:
   ```bash
   git clone https://github.com/steffhe/Capshots.git
   ```
3. Open the folder in Unity Hub with that editor version.
4. Open `Assets/Scenes/Menu.unity` and press Play. **Practice** works offline.
5. Online play uses the Photon App ID in `Assets/Photon/Fusion/Resources/PhotonAppSettings.asset`. If you fork the project, create your own free Photon **Fusion** app and put its App ID there.
6. To test multiplayer, build a player (**File → Build Profiles**) and run it next to the editor: host in one, join with the room code in the other.

Run the automated tests from **Window → General → Test Runner → EditMode → Run All**. Details: [Unity setup, builds and releases](docs/technical/unity-setup.md).

## Development

- Gameplay code is in `Assets/Scripts/`; pure, testable rules are in `Assets/Scripts/Core/` with tests in `Assets/Tests/EditMode/`.
- The host is authoritative: read the [networking guide](docs/networking/fusion.md) before changing players, weapons or the match.
- Add the `test build` label to a project pull request for a WebGL artifact from GitHub Actions. Pushing a `v*` tag publishes a release and the browser version.
- Follow the [coding standards](docs/technical/coding-standards.md) and update the docs with behaviour changes.

## Documentation

- [Documentation index](docs/README.md)
- [Architecture overview](docs/architecture/overview.md)
- [Networking (Photon Fusion)](docs/networking/fusion.md)
- [Gameplay systems](docs/README.md): player, weapons, match and modes, bots, maps, UI and audio
- [Unity setup, CI and releases](docs/technical/unity-setup.md) · [Testing](docs/technical/testing.md)

## Credits

- Tutorial: Welton King's YouTube series on making a multiplayer FPS in Unity
- Networking: Photon Fusion by Exit Games
- Assets: Robot Kyle, SimplePoly Town Pack and Unity Starter Assets
- Fonts: Barlow by the Barlow Project Authors ([SIL Open Font License](Assets/Resources/Fonts/OFL.txt)); Jura by Daniel Johnson remains in the legacy menu scene.
