# SteamMP Multiplayer v1.6.1 & Suite — Beat Saber 1.47.0

**Authors:** Expie-UwU, neon, hydrogen, helium

Open-source **standalone Steam P2P multiplayer mod** (`SteamMP_Multiplayer` v1.6.1 — **BeatMods / BSManager ready**, zero `ChatPlexSDK_BS` dependency) plus optional Unity 6 / URP utility modules for **Beat Saber 1.47.0**, bundled alongside official **[Camera2 v0.7.0-beta+1.47.0](https://github.com/kinsi55/CS_BeatSaber_Camera2/releases/tag/v0.7.0-beta)** by **kinsi55**.

> Utility modules are based on open-source [BeatSaberPlus](https://github.com/hardcpp/BeatSaberPlus) by **hardcpp**. `Camera2` in release bundles is the official upstream build from [kinsi55/CS_BeatSaber_Camera2](https://github.com/kinsi55/CS_BeatSaber_Camera2/releases/tag/v0.7.0-beta) (our temporary 1.47.0 fork is retired now that upstream supports 1.47.0 natively).

## Standalone BeatMods-Ready Mod (`SteamMP_Multiplayer` v1.6.1)

| DLL | Version | BeatMods Dependencies | Description |
| :--- | :--- | :--- | :--- |
| `SteamMP_Multiplayer.dll` | `1.6.1` | `BSIPA ^4.3.0`, `BeatSaberMarkupLanguage ^1.14.0`, `SongCore ^3.17.0` | Standalone Steam P2P multiplayer: lobbies, 60 Hz 3D avatars, native sabers, BeatSaver auto-download, Free Difficulty/Modifiers, post-fail spectator mode, always-on non-blocking pause & native BSML menu integration |

### Optional Suite Modules & Recommended Camera Mod

| DLL | Version | Description |
| :--- | :--- | :--- |
| `ChatPlexSDK_BS.dll` | `1.5.0` | Shared runtime for the optional suite modules below (not required by `SteamMP_Multiplayer`) |
| `SteamMP_GameTweaker.dll` | `1.5.0` | Menu/gameplay tweaks (lights, debris, clash effects, player settings, FPFC escape) |
| `SteamMP_NoteTweaker.dll` | `1.5.0` | Custom note & bomb visuals, colors, scales and 3D preview (`NoteControllerBase` 1.47.0 fix) |
| `SteamMP_MenuMusic.dll` | `1.5.0` | Background menu music player with floating controls, dB volume fix & DLC preview timeout |
| `SteamMP_SongChartVisualizer.dll` | `1.5.0` | In-game NPS chart overlay updated with URP 1.47.0 UI materials |
| `SteamMP_SongOverlay.dll` | `1.5.0` | WebSocket overlay server for stream tools with clean gameplay lifecycle & sRGB cover fix |
| `Camera2.dll` (upstream) | `0.7.0-beta+1.47.0` | Official [kinsi55/CS_BeatSaber_Camera2](https://github.com/kinsi55/CS_BeatSaber_Camera2/releases/tag/v0.7.0-beta) for Beat Saber 1.47.0 (Unity 6 URP / RenderGraph, Follower mode, Spout2, automatic `playerSpace` spectator tracking) |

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
- **In-Game Rank HUD & Clean Visuals**: Compact top `a/n` rank indicator (no intrusive in-game scoreboard overlay), dimmed low-glare player podiums, translucent lobby panels with non-overlapping 3D avatar arcs, and quick access to vanilla Beat Saber `Player Options / Environments / Colors`.
- **1.47.0 / URP Audited Utility Modules**: `GameTweaker`, `NoteTweaker`, `MenuMusic`, `SongChartVisualizer`, and `SongOverlay` audited and verified on Beat Saber 1.47.0 (Unity 6 / URP).
- **Official Camera2 `v0.7.0-beta+1.47.0` Compatibility**: Works seamlessly alongside Kinsi55's official Unity 6 / URP `Camera2` (`playerSpace` tracking automatically follows `SteamMP` spectator camera presets).

## Installation (BSManager — Recommended)

BSIPA is **no longer bundled** in this repository or releases — use official **BSIPA 4.3.8+** from BSManager / BeatMods:

1. In **BSManager**, select **Beat Saber 1.47.0**, open the **Mods** tab, and install official **BSIPA (4.3.8+)**, **BSML (1.14.0+)**, and **SongCore (3.17.0+)**.
2. Choose one of the archives from the [Releases](../../releases) page:
   - **`SteamMP_Multiplayer-1.6.1-bs1.47.0-*.zip`** — standalone `SteamMP_Multiplayer.dll` only (BeatMods-ready, zero `ChatPlexSDK_BS`).
   - **`BeatSaberPlus-1.47-SteamMP.zip`** — full optional suite + official **`Camera2 v0.7.0-beta+1.47.0`** (8 clean plugin DLLs, ready for BSManager drag & drop).
   - **`BeatSaberPlus-1.47-SteamMP-FriendFull.zip`** — all-in-one friend pack (deps + suite + official **`Camera2 v0.7.0-beta+1.47.0`**) with **`Install_Update_RemoveOldFork.bat`**, which automatically removes any old `Camera2` fork / legacy `BeatSaberPlus_*.dll` files and copies fresh plugins.
   - **`Camera2-0.7.0-beta+1.47.0.dll`** — official upstream `Camera2` binary by **kinsi55** (place in `Plugins/Camera2.dll`).
3. Import the zip via **BSManager** (drag & drop onto the **Mods** tab or `⁝` → **Import mods**), **or** extract into your Beat Saber directory (or run `Install_Update_RemoveOldFork.bat` from the FriendFull archive).
4. Launch the game via Steam / BSManager.

## Credits & Licenses

- **Authors:** Expie-UwU, neon, hydrogen, helium
- Based on [BeatSaberPlus](https://github.com/hardcpp/BeatSaberPlus) by **hardcpp** and [Camera2](https://github.com/kinsi55/CS_BeatSaber_Camera2) by **kinsi55**. Original `LICENSE` files are preserved in their respective subdirectories.
- Lobby & countdown UI sound effects (**CC0 1.0 Public Domain**): [Click & Chime Free](https://github.com/DAJabonite/click-and-chime-free) by **Angelo Jabonite** (see `BeatSaberPlus-1.47/Modules/BeatSaberPlus_SteamMultiplayer/Resources/Audio/LICENSE-CC0.txt`).
