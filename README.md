# BeatSaberPlus 1.47.0 — Steam Multiplayer & Camera2

**Authors:** neon, hydrogen

Port and custom Steam P2P multiplayer fork for **Beat Saber 1.47.0** (Unity 6 / URP), including a URP-compatible port of **Camera2**.

## Features

- **Steam Lobbies & P2P Co-op**: Create lobbies, invite Steam friends directly via Steam Overlay or join links, and play together without dedicated servers or VPNs.
- **3D Remote Avatars**: Live head & hand pose synchronization in both the Menu lobby and during gameplay, plus synced avatar skins.
- **3-Panel BeatSaber+ Lobby UI**:
  - **Left Panel**: 15 synced Beat Saber modifiers with official icons, `Total Score %` & `Max Rank`.
  - **Center Panel**: Song card with cover art, native Solo song picker integration (`SELECT` button), Mode/Difficulty cycling, and a **3-second cancellable start countdown**.
  - **Right Panel**: Live player statuses and Last Match Results with letter grades (`SS`–`E`).
- **In-Game HUD**: Live scoreboard and under-track `a/n` rank indicator.
- **Vanilla Player Setup**: Quick access to vanilla Beat Saber `Player Options / Environments / Colors` from the lobby and behind the player.
- **Camera2 1.47.0 URP Port**: Updated for Unity 6 URP & RenderGraph (`Camera2-1.47`).

## Installation

1. Download **`BeatSaberPlus-1.47-SteamMP.zip`** from the [Releases](../../releases) page.
2. Extract the archive into your `Beat Saber` game directory (next to `Beat Saber.exe`).
3. Run `IPA.exe` once to patch BSIPA, then launch the game via Steam.

## Credits

- **Authors of SteamMultiplayer & 1.47.0 Port:** neon, hydrogen
- Based on [BeatSaberPlus](https://github.com/hardcpp/BeatSaberPlus) by **hardcpp** and [Camera2](https://github.com/kinsi55/CS_BeatSaber_Camera2) by **kinsi55**. Original `LICENSE` files are preserved in their respective subdirectories.
