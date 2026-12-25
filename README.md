# BeatSaberPlus 1.47.0 — Steam Multiplayer & Camera2

**Authors:** neon, hydrogen

Port and custom Steam P2P multiplayer fork for **Beat Saber 1.47.0** (Unity 6 / URP), including a URP-compatible port of **Camera2**.

## Features

- **Steam Lobbies & P2P Co-op**: Create lobbies, invite Steam friends directly via Steam Overlay or join links, and play together without dedicated servers or VPNs.
- **3D Remote Avatars**: Live head & hand pose synchronization in both the Menu lobby and during gameplay, plus synced avatar skins.
- **Spectator Mode on Fail**: When `NoFail` is off and you fail while another player is alive, you stay in the song spectating the living player until the match ends.
- **3-Panel BeatSaber+ Lobby UI**:
  - **Left Panel**: 15 synced Beat Saber modifiers with official icons, `Total Score %` & `Max Rank`.
  - **Center Panel**: Song card with cover art, native Solo song picker integration (`SELECT` button), Mode/Difficulty cycling, **3-second cancellable countdown**, and client **Request Start** prompt for the Host.
  - **Right Panel**: Live player statuses and Last Match Results with letter grades (`SS`–`E`).
- **In-Game HUD**: Live scoreboard and under-track `a/n` rank indicator.
- **Vanilla Player Setup**: Quick access to vanilla Beat Saber `Player Options / Environments / Colors` from the lobby and behind the player.
- **Camera2 1.47.0 URP Port**: Updated for Unity 6 URP & RenderGraph (`Camera2-1.47`).

## Installation (BSManager — Recommended)

BSIPA is **no longer bundled** in this repository or releases — use official **BSIPA 4.3.8+** from BSManager / BeatMods:

1. In **BSManager**, select **Beat Saber 1.47.0**, open the **Mods** tab, and install official **BSIPA (4.3.8+)** (and optionally `SongCore`, `BSML`, `SiraUtil`).
2. Download **`BeatSaberPlus-1.47-SteamMP.zip`** (mods-only `Plugins/` archive) from the [Releases](../../releases) page.
3. Import it as a local mod in **BSManager**: drag & drop **`BeatSaberPlus-1.47-SteamMP.zip`** onto the **Mods** tab (or click `⁝` → **Import mods**), **or** extract its `Plugins/` folder into your Beat Saber directory.
   > **Upgrading from an older release?** If updating manually, remove old `Plugins/BeatSaberPlus_*.dll` (and `.pdb`) files so they don't conflict with the renamed `SteamMP_*.dll` modules (`SteamMP_Multiplayer`, `SteamMP_GameTweaker`, `SteamMP_NoteTweaker`, `SteamMP_MenuMusic`, `SteamMP_SongChartVisualizer`, `SteamMP_SongOverlay`). `ChatPlexSDK_BS.dll`, `Camera2.dll`, and your `UserData/BeatSaberPlus/` settings remain unchanged.
4. Launch the game via Steam / BSManager.

## Credits

- **Authors of SteamMultiplayer & 1.47.0 Port:** neon, hydrogen
- Based on [BeatSaberPlus](https://github.com/hardcpp/BeatSaberPlus) by **hardcpp** and [Camera2](https://github.com/kinsi55/CS_BeatSaber_Camera2) by **kinsi55**. Original `LICENSE` files are preserved in their respective subdirectories.
- Lobby & countdown UI sound effects (CC0 1.0 Public Domain): [Click & Chime Free](https://github.com/DAJabonite/click-and-chime-free) by **Angelo Jabonite**.
