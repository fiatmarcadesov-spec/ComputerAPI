# ComputerAPI SDK Reference

Namespace: `ComputerAPI`  
Target Framework: `.NET Framework 3.5` (`net35`)  
Dependencies: `UnityEngine.dll`, `MSCLoader.dll`, `PlayMaker.dll`, `Assembly-CSharp-firstpass.dll` (Steamworks.NET), `386PC.dll` (`386API`).

---

## 1. Registration Facade (`ComputerAPI.ComputerAPI`)

Safe to call before or after `ComputerAPIMod.OnLoad`:

| Member | Description |
| --- | --- |
| `bool IsReady` | True once `ComputerAPIMod` finishes `OnLoad`. |
| `bool IsRunning` | True while an OS or Kernel Panic screen is active. |
| `string ActiveOsId` | ID of the active OS, or `null`. |
| `void RegisterOS(IVirtualOS os)` | Registers an OS package (queues if called early). |
| `bool BootOS(string osId = null, bool requireInstalled = true, bool captureFocus = true)` | Boots an OS programmatically. |
| `void ShutdownOS()` | Cleanly shuts down the active OS and returns to DOS. |

---

## 2. `OSManifest`

| Field | Default | Notes |
| --- | --- | --- |
| `Id` | required | Lowercase `a-z`, `0-9`, `-`, `_`. Used for `startos <id>` and VFS folder. |
| `Name` | `Id` | Display name in `oslist`. |
| `Version` | `"1.0"` | Version string. |
| `Author` | `"Unknown"` | Author name. |
| `Description` | `""` | Short summary. |
| `LaunchAlias` | `null` | Optional external DOS command name (also used for floppy & BBS). |
| `RenderMode` | `Framebuffer` | `Framebuffer`, `IMGUI`, or `NativeScene`. |
| `Width` / `Height` | `640` / `480` | Clamped to `64..1280` × `64..1024`. |
| `PointFilter` | `true` | Nearest-neighbor crisp pixels when `true`. |
| `DiskQuotaMB` | `16` | Private `C:\` quota (`1..256` MB). |
| `PreInstalled` | `false` | Marks package installed on first load (never auto-boots). |
| `CreateDiskette` | `false` | Spawns a physical `386API` floppy diskette. |
| `DiskettePosition` | `(-10, 0.5, 0)` | World spawn position when no save data exists. |
| `DisketteEulerAngles` | `(270, 0, 0)` | World spawn rotation. |
| `DisketteTexture` | `null` | Optional `128×128` `Texture2D` label. |
| `AddToBBS` | `false` | Lists external command in `TeleBBS`. |
| `BBSSizeKB` | `320` | Reported size in KB for diskette / BBS. |

---

## 3. `IVirtualOS` Lifecycle

```csharp
public interface IVirtualOS
{
    OSManifest Manifest { get; }
    void OnBoot(IVirtualPC pc);
    void OnUpdate(IVirtualPC pc, float deltaTime);
    void OnGUI(IVirtualPC pc);          // Called only in OSRenderMode.IMGUI
    void OnShutdown(IVirtualPC pc);
    void OnDisketteInserted(string diskExe, float sizeKb);
    void OnDisketteEjected(string diskExe);
}
```

Or inherit from `VirtualOSBase` and override only what you need.

> **Error isolation:** Any unhandled exception in `OnBoot`, `OnUpdate`, or `OnGUI` is caught and displays a Kernel Panic (BSOD) screen where `ENTER` / `ESC` returns cleanly to DOS.

---

## 4. `IVirtualScreen` & `Framebuffer`

`ComputerAPI` attaches directly to `COMPUTER/SYSTEM/Camera` on Layer `14 (GUI)` (`orthographicSize = 8.5`, `640×480` `386_video.renderTexture`).

### `Framebuffer` Drawing API (top-left origin `(0, 0)`)

- `Clear(Color32 color)`
- `SetPixel(int x, int y, Color32 color)` / `GetPixel(int x, int y)`
- `FillRect(int x, int y, int w, int h, Color32 color)`
- `DrawRect(int x, int y, int w, int h, Color32 color)`
- `DrawBevelRect(int x, int y, int w, int h, Color32 fill, Color32 light, Color32 shadow, bool sunken)`
- `FillDitherRect(int x, int y, int w, int h, Color32 a, Color32 b)`
- `DrawXorWireframe(int x, int y, int w, int h, int thickness)`
- `DrawLine(int x0, int y0, int x1, int y1, Color32 color)`
- `DrawCircle(int cx, int cy, int radius, Color32 color, bool filled)`
- `DrawText(int x, int y, string text, Color32 color, int scale = 1)` — ASCII + Cyrillic (`А–Я`, `а–я`, `Ёё`) + Spanish (`á é í ó ú ü ñ Á É Í Ó Ú Ñ ¿ ¡`) + `▲ ▼ ◄ ►`
- `DrawTextBold(int x, int y, string text, Color32 color, int scale = 1)`
- `DrawCursor(int x, int y)`
- `Blit(int dstX, int dstY, int srcW, int srcH, Color32[] srcPixels, bool alphaTest)`
- `SetClipRect(int x, int y, int w, int h)` / `ResetClipRect()`
- `Present()` — uploads dirty buffer to GPU texture.

### `IMGUI` & `NativeScene`

- `OSRenderMode.IMGUI`: Override `OnGUI(IVirtualPC pc)`. `ComputerAPI` redirects `RenderTexture.active` to `pc.Screen.RenderTexture` and scales `GUI.matrix` automatically.
- `OSRenderMode.NativeScene`: Parent your sprites / `TextMesh` / 2D meshes under `pc.Screen.SceneRoot` (Layer `14`, view size `WorldWidth × WorldHeight` ≈ `22.67 × 17.0`).

---

## 5. `IVirtualInput`

- Cursor: `MouseX`, `MouseY`, `MousePosition`, `ScrollDelta`
- Buttons: `LeftDown`, `LeftHeld`, `LeftUp`, `LeftDoubleClick`, `RightDown`, `RightHeld`, `RightUp`, `MiddleDown`
- Modifiers: `CtrlHeld`, `ShiftHeld`, `AltHeld`
- Keyboard: `GetKey(KeyCode)`, `GetKeyDown(KeyCode)`, `GetKeyUp(KeyCode)`
- Queues: `ReadChar()` (respects OS layout via `Input.inputString`), `ReadKey()`, `ClearBuffers()`
- Focus key: **`F7`** (configurable) starts the default OS or toggles camera/cursor capture.
- Emergency exit: **`Ctrl+Alt+Backspace`**.

---

## 6. `IVirtualFS`

Sandboxed under `Mods/Config/ComputerAPI/Data/` (via `ModLoader.GetModSettingsFolder`):

- `C:\...` → private directory per OS (`fs/<osId>/`), enforced `DiskQuotaMB`.
- `C:\Shared\...` → shared directory across all OSes (`shared/`).
- Rejects `..` path traversal and unknown drive letters.

Methods: `Exists`, `DirectoryExists`, `CreateDirectory`, `ListFiles`, `ListDirectories`, `ReadAllBytes`, `ReadAllText`, `WriteAllBytes`, `WriteAllText`, `Delete`.

---

## 7. `IVirtualAudio`

Attached as a 3D `AudioSource` to `I386.Speakers` (falls back to non-spatial host object if unavailable):

- `Beep(float frequencyHz, int durationMs)` — square-wave PC speaker synthesis.
- `PlayClip(AudioClip clip, float volumeScale = 1f)`
- `Stop()`

---

## 8. `IVirtualNet` & `IVirtualVoice` (Steamworks P2P)

Both require the user to enable **`Allow OS network access`** in Mod Settings (defaults to `false`).  
Uses dedicated Steam lobby keys and P2P channels to avoid colliding with other mods (e.g., `Global Chat Revive`):

- Data/Chat: lobby key `capi_room`, P2P channel `10`
- Voice: lobby key `capi_voice`, P2P channel `11` (8 kHz mono IMA ADPCM, 320-sample / 40 ms frames, 166 bytes/packet, 40 pkt/s anti-flood cap, soft limiter)

### Text Chat & Custom Lobbies Example

```csharp
// Default ComputerAPI lobby (key: "capi_room", channel: 10)
pc.Net.JoinLobby("myos_chat", maxMembers: 50);

// Or join a custom lobby key/value (pass dataChannel = -1 to disable P2P data polling)
pc.Net.JoinLobbyCustom("custom_key", "custom_value", maxMembers: 250, dataChannel: 10);

// Send
pc.Net.SendText("Hello from 386!");

// Poll in OnUpdate
NetTextMessage msg;
while ((msg = pc.Net.ReadTextMessage()) != null)
{
    Debug.Log(msg.SenderName + ": " + msg.Text);
}
```

### Raw P2P Packet Example

```csharp
pc.Net.BroadcastPacket(payload, payload.Length, reliable: true);
NetPacket pkt;
while ((pkt = pc.Net.ReadPacket()) != null)
{
    // Handle pkt.SenderId and pkt.Data
}
```

### Voice Room Example

```csharp
pc.Voice.PushToTalk = true;
pc.Voice.PushToTalkKey = KeyCode.V;
pc.Voice.JoinRoom("myos_voice", maxMembers: 25);

// Or join a custom voice lobby/channel/packet tag
pc.Voice.JoinRoomCustom("custom_voice", "room_v1", maxMembers: 30, voiceChannel: 11, packetTag: 0xC1);
```

Both lobbies are automatically left on `pc.Exit()`, PC power-off, and mod unload.

---

## 9. Host Interop & Floppy Drive (`IGameInfo` / `IVirtualPC`)

- `pc.Game.DisketteInserted` — real `DisketteIn` state from `COMPUTER/Memory`.
- `pc.Game.DisketteExe` — real `DisketteContents` executable name of the inserted floppy.
- `pc.ExecuteDosCommand(string commandLine)` — cleanly exits the OS, resumes `POS`/`Typer`, and triggers `CAPI_RUN` into the `"Software list"` state so vanilla DOS / `386API` / floppy executables run immediately.
- `OnDisketteInserted` / `OnDisketteEjected` callbacks fire automatically on `IVirtualOS` when the player inserts or ejects a diskette.

---

## 10. DOS Commands (`386API`)

| Command | Description |
| --- | --- |
| `startos` | Boots default installed OS (and captures focus). |
| `startos <id>` | Boots a specific installed OS. |
| `oslist` | Lists registered/installed OS packages, default, autorun, and focus key. |
| `osinstall <id>` | Marks an OS package as installed. |
| `osuninstall <id>` | Uninstalls an OS package. |
| `osdefault <id>` | Sets the default OS launched by `startos` / `F7`. |
| `osautorun on\|off` | Optional auto-boot on PC power-on (default: `off`). |
