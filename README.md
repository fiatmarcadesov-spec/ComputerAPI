# ComputerAPI

![Version](https://img.shields.io/badge/version-0.1.0-blue)
![Target](https://img.shields.io/badge/.NET-3.5-512BD4)
![Game](https://img.shields.io/badge/My%20Winter%20Car-MSCLoader-informational)
![Dependency](https://img.shields.io/badge/386API-compatible-success)

A virtual OS runtime SDK for the **386 PC** in **My Winter Car** (MSCLoader, `.NET Framework 3.5`, Unity `5.0.0f4`).

Instead of every modder re-implementing screen overlays, camera locking, cursors, virtual storage, audio, or networking on top of the text-only `386API`, `ComputerAPI` provides a single native runtime attached directly to `COMPUTER/SYSTEM/Camera` (Layer 14 `GUI`).

## Screenshots

<!-- Drop your in-game screenshots or GIFs here after uploading to GitHub -->
> Screenshots coming soon (386 CRT display, `F7` cursor capture, demo OS & floppy diskette).

## Features

- **No auto-boot by default**: The 386 PC always boots into vanilla DOS/POS. Launch an OS explicitly with `startos [id]` or press **`F7`** at the PC (`osautorun on` is opt-in).
- **3 render modes** on `COMPUTER/SYSTEM/Camera` (`22.67 × 17` quad, Layer 14 `GUI`):
  - **Framebuffer** (`Texture2D` / `Color32[]`) with top-left coordinates, primitives, `SetClipRect`, `FillDitherRect`, `DrawXorWireframe`, `DrawTextBold`, `Blit`, and an embedded **8×8 ASCII + Cyrillic** bitmap font.
  - **IMGUI** (`OnOSGUI`) redirected into a dedicated `RenderTexture` with optional Y-flip setting.
  - **NativeScene** (`Transform` on Layer 14) for sprites/`TextMesh`/2D meshes.
- **Full `F7` input & camera isolation**: Locks both `MouseLook` components, disables `Update Cursor` FSM, hides `GUI/Crosshair`, and keeps the system cursor hidden while displaying the OS cursor. Emergency exit: **`Ctrl+Alt+Backspace`**.
- **DOS integration via `386API`**:
  - Built-in commands: `startos [id]`, `oslist`, `osinstall <id>`, `osuninstall <id>`, `osdefault <id>`, `osautorun on|off`.
  - Automatic external command, physical `Diskette.Create` (`128×128` label), and `TeleBBS` listing from `OSManifest`.
  - Suspends vanilla `POS`/`TELEBBS` renderers & `Typer` FSM while an OS is active so DOS text never bleeds through.
- **Sandboxed Virtual Filesystem (`IVirtualFS`)**: Private `C:\` per OS (with configurable MB quota) + shared `C:\Shared\`, path-traversal protected.
- **3D PC Speaker Audio (`IVirtualAudio`)**: Square-wave `Beep(freq, ms)` and `PlayClip` attached to `I386.Speakers`.
- **Zero-server Steamworks Networking & Voice (`IVirtualNet`, `IVirtualVoice`)**:
  - Public Steam lobbies (`capi_room`, channel `10`) for UTF-8 chat and raw P2P packets.
  - Separate Steam voice rooms (`capi_voice`, channel `11`) with **8 kHz mono IMA ADPCM** compression (166 bytes / 40 ms frame), Push-to-Talk or RMS noise gate, anti-flood limit, and per-peer streaming ring buffers.
  - Gated behind **`Allow OS network access`** (disabled by default in Mod Settings).
- **Crash isolation**: Unhandled exceptions in `OnBoot` / `OnUpdate` / `OnGUI` render a **Kernel Panic (BSOD)** screen instead of crashing the game.

## Installation (Players)

1. Install **MSCLoader** and **386API** (`386PC.dll`).
2. Copy `ComputerAPI.dll` (and optionally `ComputerAPI.xml`) into `My Winter Car\Mods\`.
3. Copy any OS mod (e.g., `Win31OS.dll`) into `My Winter Car\Mods\`.
4. Turn on the 386 PC, then type `oslist` / `startos` (or press **`F7`**).

## Mod Settings

| Setting | Default | Description |
| --- | --- | --- |
| `CRT edge inset` | `0.03` | Pulls screen edges inward so curved CRT bezels don't clip UI. |
| `Flip IMGUI Y axis` | Auto (D3D) | Vertical flip toggle for `OSRenderMode.IMGUI` OSes. |
| `Enter / toggle OS focus` | `F7` | Starts default OS or toggles mouse/keyboard capture. |
| `Mouse speed` | `1.0` | Virtual cursor sensitivity multiplier. |
| `PC Speaker volume` | `0.5` | Master volume for `Beep` / `PlayClip`. |
| `Allow OS network access` | `false` | Enables `IVirtualNet` / `IVirtualVoice` Steamworks lobbies. |

## Quick Start (OS Developers)

Reference `ComputerAPI.dll`, `UnityEngine.dll`, and `MSCLoader.dll` in a `net35` class library project. See [docs/API.md](docs/API.md) for the complete reference.

```csharp
using ComputerAPI;
using MSCLoader;
using UnityEngine;

public sealed class HelloOS : VirtualOSBase
{
    private readonly OSManifest _manifest = new OSManifest
    {
        Id = "hello",
        Name = "Hello OS",
        Version = "1.0",
        Author = "You",
        LaunchAlias = "hello",
        RenderMode = OSRenderMode.Framebuffer,
        Width = 640,
        Height = 480,
        PointFilter = true,
        PreInstalled = true,
        CreateDiskette = true,
        AddToBBS = true,
        BBSSizeKB = 128
    };

    public override OSManifest Manifest => _manifest;

    public override void OnBoot(IVirtualPC pc)
    {
        pc.Audio.Beep(523f, 80);
    }

    public override void OnUpdate(IVirtualPC pc, float dt)
    {
        Framebuffer fb = pc.Screen.Framebuffer;
        fb.Clear(new Color32(0, 0, 128, 255));
        fb.DrawTextBold(24, 24, "Hello from ComputerAPI!", new Color32(255, 255, 255, 255));
        if (pc.HasInputFocus)
        {
            fb.DrawCursor((int)pc.Input.MouseX, (int)pc.Input.MouseY);
            if (pc.Input.GetKeyDown(KeyCode.Escape)) pc.Exit();
        }
        fb.Present();
    }
}

public sealed class HelloOSMod : Mod
{
    public override string ID => "HelloOS";
    public override string Name => "Hello OS";
    public override string Author => "You";
    public override string Version => "1.0";
    public override Game SupportedGames => Game.MyWinterCar;

    public override void ModSetup()
    {
        SetupFunction(Setup.OnLoad, () => ComputerAPI.ComputerAPI.RegisterOS(new HelloOS()));
    }
}
```

## Building from Source

```powershell
dotnet build ComputerAPI.csproj -c Release
```

Outputs `bin\Release\net35\ComputerAPI.dll` and `ComputerAPI.xml`.

## Project Layout

- `src/Core/` — `OSManifest`, public interfaces (`IVirtualOS`, `IVirtualPC`, `IVirtualScreen`, `IVirtualInput`, `IVirtualFS`, `IVirtualAudio`, `IVirtualNet`, `IVirtualVoice`), `Framebuffer`, `BitmapFont8x8`.
- `src/Runtime/` — `ScreenHost`, `VirtualInput`, `VirtualFS`, `VirtualAudio`, `SteamNetService`, `SteamVoiceService`, `AdpcmCodec`, `ModemInfo`, `GameInfo`, `RegistryStore`, `PCController`.
- `src/Integration/` — `I386Bridge` (`386API` commands, diskettes, BBS, power events).
- `src/Demo/` — `MiniShellOS` built-in reference desktop.
- `docs/API.md` — full SDK documentation.

## Showcase Demo OS: Win31OS

A full demonstration OS (**`Win31OS.dll`** — Windows 3.1-style 640×480 16-color VGA desktop with MDI Program Manager, wireframe move/resize, Minesweeper, Paintbrush, Game Maker, Steam P2P chat/voice, and `RU / EN / ES` switching) is attached to **Releases** alongside `ComputerAPI.dll` as a standalone showcase mod.

This repository itself stays strictly focused on the **`ComputerAPI` SDK**.

## Credits

- **[tommojphillips/386API](https://github.com/tommojphillips/386API)** — DOS command hooks, physical floppy diskettes, `TeleBBS`, modem state, and PC speaker anchor.
- **Global Chat Revive** — inspired the zero-server Steamworks Lobby + IMA ADPCM voice design; `ComputerAPI` exposes `JoinLobbyCustom` / `JoinRoomCustom` for optional interoperability.

## License

MIT License

Copyright (c) 2026 fittan99

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
