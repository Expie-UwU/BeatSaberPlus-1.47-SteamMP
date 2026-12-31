# SteamMP Multiplayer v1.6.0 & Suite — Beat Saber 1.47.0

**Authors:** Expie-UwU, neon, hydrogen, helium

Open-source **standalone Steam P2P multiplayer mod** (`SteamMP_Multiplayer` v1.6.0 — **BeatMods / BSManager ready**, zero `ChatPlexSDK_BS` dependency) plus optional Unity 6 / URP utility modules and **Camera2** for **Beat Saber 1.47.0**.

> Utility modules and Camera2 port are based on open-source [BeatSaberPlus](https://github.com/hardcpp/BeatSaberPlus) by **hardcpp** and [Camera2](https://github.com/kinsi55/CS_BeatSaber_Camera2) by **kinsi55**.

## Standalone BeatMods-Ready Mod (`SteamMP_Multiplayer` v1.6.0)

| DLL | Version | BeatMods Dependencies | Description |
| :--- | :--- | :--- | :--- |
| `SteamMP_Multiplayer.dll` | `1.6.0` | `BSIPA ^4.3.0`, `BeatSaberMarkupLanguage ^1.14.0`, `SongCore ^3.17.0` | Standalone Steam P2P multiplayer: lobbies, 3D avatars, native sabers, BeatSaver auto-download, Free Difficulty/Modifiers, spectator mode, no-desync pause & native BSML menu integration |

### Optional Suite Modules

| DLL | Version | Description |
| :--- | :--- | :--- |
| `ChatPlexSDK_BS.dll` | `1.5.0` | Shared runtime for the optional suite modules below (not required by `SteamMP_Multiplayer`) |
| `SteamMP_GameTweaker.dll` | `1.5.0` | Menu/gameplay tweaks (lights, debris, clash effects, player settings, FPFC escape) |
| `SteamMP_NoteTweaker.dll` | `1.5.0` | Custom note & bomb visuals, colors, scales and 3D preview (`NoteControllerBase` 1.47.0 fix) |
| `SteamMP_MenuMusic.dll` | `1.5.0` | Background menu music player with floating controls, dB volume fix & DLC preview timeout |
| `SteamMP_SongChartVisualizer.dll` | `1.5.0` | In-game NPS chart overlay updated with URP 1.47.0 UI materials |
| `SteamMP_SongOverlay.dll` | `1.5.0` | WebSocket overlay server for stream tools with clean gameplay lifecycle & sRGB cover fix |
| `Camera2.dll` | `0.6.119` | Beat Saber 1.47.0 Unity 6 URP / RenderGraph port with optional `SteamMP_Multiplayer` bridge |

## Features

- **Steam Lobbies & P2P Co-op**: Create lobbies, invite Steam friends directly via Steam Overlay or join links, and play together without dedicated servers or VPNs.
- **Zero-GC Binary Sync & 3D Avatars**: Live head & hand pose synchronization in both the Menu lobby and during gameplay, plus synced avatar skins and compact binary packets.
- **Spectator Mode on Fail**: When `NoFail` is off and you fail while another player is still alive, you stay in the song spectating the living player until the match ends.
- **3-Panel Lobby UI (`EN` / `RU`)**:
  - **Left Panel**: 15 synced Beat Saber modifiers with official icons, `Total Score %` & `Max Rank`.
  - **Center Panel**: Song card with cover art, native Solo song picker integration (`SELECT` button), Mode/Difficulty cycling, **3-second cancellable countdown**, and client **Request Start** prompt for the Host.
  - **Right Panel**: Live player statuses, `[OLD VER]` protocol mismatch warning, and Last Match Results with letter grades (`SS`–`E`).
  - Integrated into the native Beat Saber / BSML `MODS` tab.
- **Hybrid Countdown & Lobby Audio**:
  - Rising `3 → 2 → 1` ticks from embedded CC0 1.0 **Chime** (`kalimba_note_03.wav`), cleanly resampled so overlapping audio never shifts pitch.
  - Match launch (`GO!`) reuses Beat Saber's own runtime `MultiplayerLobbyGong` directly from game memory (never bundled), with embedded CC0 `celesta_confirm_03.wav` fallback.
  - `Ready` uses Beat Saber's native `BasicUIAudioManager` click (`MenuClick0`), with embedded CC0 fallback.
  - `Cancel`, `Start Request`, `Join`, `Leave`, and `Chat` use embedded CC0 1.0 WAV cues. Zero copyrighted Beat Saber audio assets are distributed.
- **Version & Update Checks**: Flags incompatible friend protocol versions (`[OLD VER]`) in the lobby and checks GitHub Releases for newer versions.
- **In-Game HUD & Vanilla Player Setup**: Live scoreboard, under-track `a/n` rank indicator, and quick access to vanilla Beat Saber `Player Options / Environments / Colors`.
- **1.47.0 / URP Audited Utility Modules**: `GameTweaker`, `NoteTweaker`, `MenuMusic`, `SongChartVisualizer`, and `SongOverlay` audited and verified on Beat Saber 1.47.0 (Unity 6 / URP).
- **Camera2 1.47.0 URP Port**: Updated for Unity 6 URP & RenderGraph (`Camera2-1.47`), with optional reflection bridge to `SteamMP_Multiplayer`.

## Installation (BSManager — Recommended)

BSIPA is **no longer bundled** in this repository or releases — use official **BSIPA 4.3.8+** from BSManager / BeatMods:

1. In **BSManager**, select **Beat Saber 1.47.0**, open the **Mods** tab, and install official **BSIPA (4.3.8+)** (and optionally `SongCore`, `BSML`, `SiraUtil`).
2. Download **`BeatSaberPlus-1.47-SteamMP.zip`** (8 clean plugin DLLs, no `.pdb`, no BSIPA) from the [Releases](../../releases) page.
3. Import it as a local mod in **BSManager**: drag & drop **`BeatSaberPlus-1.47-SteamMP.zip`** onto the **Mods** tab (or click `⁝` → **Import mods**), **or** extract its `Plugins/` folder into your Beat Saber directory.
   > **Upgrading from an older release?** If updating manually, remove old `Plugins/BeatSaberPlus_*.dll` (and `.pdb`) files so they don't conflict with the renamed `SteamMP_*.dll` modules (`SteamMP_Multiplayer`, `SteamMP_GameTweaker`, `SteamMP_NoteTweaker`, `SteamMP_MenuMusic`, `SteamMP_SongChartVisualizer`, `SteamMP_SongOverlay`). `ChatPlexSDK_BS.dll`, `Camera2.dll`, and your `UserData/BeatSaberPlus/` settings remain unchanged.
4. Launch the game via Steam / BSManager.

## Credits & Licenses

- **Authors:** Expie-UwU, neon, hydrogen, helium
- Based on [BeatSaberPlus](https://github.com/hardcpp/BeatSaberPlus) by **hardcpp** and [Camera2](https://github.com/kinsi55/CS_BeatSaber_Camera2) by **kinsi55**. Original `LICENSE` files are preserved in their respective subdirectories.
- Lobby & countdown UI sound effects (**CC0 1.0 Public Domain**): [Click & Chime Free](https://github.com/DAJabonite/click-and-chime-free) by **Angelo Jabonite** (see `BeatSaberPlus-1.47/Modules/BeatSaberPlus_SteamMultiplayer/Resources/Audio/LICENSE-CC0.txt`).
