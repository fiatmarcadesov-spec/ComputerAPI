using System;
using UnityEngine;

namespace ComputerAPI
{
    /// <summary>
    /// Contract implemented by every virtual OS hosted by ComputerAPI.
    /// </summary>
    public interface IVirtualOS
    {
        /// <summary>Static package metadata for this OS.</summary>
        OSManifest Manifest { get; }

        /// <summary>Called once when the OS is booted via <c>startos</c>, F7, or floppy.</summary>
        void OnBoot(IVirtualPC pc);

        /// <summary>Called every frame while this OS is running.</summary>
        void OnUpdate(IVirtualPC pc, float deltaTime);

        /// <summary>Called during IMGUI pass when <see cref="OSRenderMode.IMGUI"/> is active.</summary>
        void OnGUI(IVirtualPC pc);

        /// <summary>Called when the OS exits cleanly, the PC powers off, or emergency exit is triggered.</summary>
        void OnShutdown(IVirtualPC pc);

        /// <summary>Optional notification when a physical 386API diskette is inserted.</summary>
        void OnDisketteInserted(string diskExe, float sizeKb);

        /// <summary>Optional notification when a physical 386API diskette is ejected.</summary>
        void OnDisketteEjected(string diskExe);
    }

    /// <summary>
    /// Host context passed into a running virtual OS.
    /// </summary>
    public interface IVirtualPC
    {
        /// <summary>Screen surface (framebuffer, IMGUI RenderTexture, or native scene root).</summary>
        IVirtualScreen Screen { get; }

        /// <summary>Virtual cursor and keyboard input scoped to this OS.</summary>
        IVirtualInput Input { get; }

        /// <summary>Sandboxed virtual filesystem (C:\ for this OS and C:\Shared\).</summary>
        IVirtualFS FS { get; }

        /// <summary>PC speaker beep and 3D speaker audio playback.</summary>
        IVirtualAudio Audio { get; }

        /// <summary>Modem and phone line status from 386API.</summary>
        IModemInfo Modem { get; }

        /// <summary>Read-only game/PC state (power, player focus, clock).</summary>
        IGameInfo Game { get; }

        /// <summary>Zero-server Steamworks Lobby &amp; P2P networking (requires NetworkAllowed).</summary>
        IVirtualNet Net { get; }

        /// <summary>Zero-server Steamworks P2P voice chat using 8 kHz IMA ADPCM (requires NetworkAllowed).</summary>
        IVirtualVoice Voice { get; }

        /// <summary>Returns true if the player currently has F7 OS input focus captured.</summary>
        bool HasInputFocus { get; }

        /// <summary>True when running in allowed-network mode (off by default in settings).</summary>
        bool NetworkAllowed { get; }

        /// <summary>Read current text from the vanilla POS console TextMesh (may be empty).</summary>
        string GetDosConsoleText();

        /// <summary>Cleanly shuts down the OS and returns to the vanilla DOS prompt.</summary>
        void Exit();

        /// <summary>Exits the OS and runs a command line directly in vanilla DOS / 386API.</summary>
        bool ExecuteDosCommand(string commandLine);

        /// <summary>Releases F7 input capture without shutting down the OS.</summary>
        void ReleaseFocus();
    }

    /// <summary>
    /// Screen abstraction backed by a quad on Layer 14 (GUI) in front of COMPUTER/SYSTEM/Camera.
    /// </summary>
    public interface IVirtualScreen
    {
        /// <summary>Logical screen width in pixels.</summary>
        int Width { get; }

        /// <summary>Logical screen height in pixels.</summary>
        int Height { get; }

        /// <summary>Active render mode.</summary>
        OSRenderMode RenderMode { get; }

        /// <summary>Software framebuffer (non-null in <see cref="OSRenderMode.Framebuffer"/> mode).</summary>
        Framebuffer Framebuffer { get; }

        /// <summary>Active RenderTexture (non-null in <see cref="OSRenderMode.IMGUI"/> mode).</summary>
        RenderTexture RenderTexture { get; }

        /// <summary>Parent transform on Layer 14 (GUI) for <see cref="OSRenderMode.NativeScene"/> OSes.</summary>
        Transform SceneRoot { get; }

        /// <summary>Width of the camera frustum in world units at the OS plane (22.667 at 4:3).</summary>
        float WorldWidth { get; }

        /// <summary>Height of the camera frustum in world units at the OS plane (17.0).</summary>
        float WorldHeight { get; }

        /// <summary>Resizes the logical screen dimensions.</summary>
        void Resize(int width, int height, bool pointFilter);
    }

    /// <summary>
    /// Virtual mouse and keyboard input scoped to the active OS.
    /// </summary>
    public interface IVirtualInput
    {
        float MouseX { get; }
        float MouseY { get; }
        Vector2 MousePosition { get; }
        float ScrollDelta { get; }

        bool LeftDown { get; }
        bool LeftHeld { get; }
        bool LeftUp { get; }
        bool LeftDoubleClick { get; }

        bool RightDown { get; }
        bool RightHeld { get; }
        bool RightUp { get; }

        bool MiddleDown { get; }

        bool CtrlHeld { get; }
        bool ShiftHeld { get; }
        bool AltHeld { get; }

        bool GetKey(KeyCode key);
        bool GetKeyDown(KeyCode key);
        bool GetKeyUp(KeyCode key);

        /// <summary>Dequeues the next typed character, or '\0' if empty.</summary>
        char ReadChar();

        /// <summary>Dequeues the next queued KeyCode press, or <see cref="KeyCode.None"/> if empty.</summary>
        KeyCode ReadKey();

        /// <summary>Clears pending character and key queues.</summary>
        void ClearBuffers();
    }

    /// <summary>
    /// Sandboxed virtual filesystem rooted under Mods/Config/ComputerAPI/fs/.
    /// Supports <c>C:\</c> (private per-OS) and <c>C:\Shared\</c> (shared across OSes).
    /// </summary>
    public interface IVirtualFS
    {
        long QuotaBytes { get; }
        long UsedBytes { get; }

        bool Exists(string virtualPath);
        bool DirectoryExists(string virtualPath);
        void CreateDirectory(string virtualPath);
        string[] ListFiles(string virtualPath);
        string[] ListDirectories(string virtualPath);

        byte[] ReadAllBytes(string virtualPath);
        string ReadAllText(string virtualPath);
        void WriteAllBytes(string virtualPath, byte[] data);
        void WriteAllText(string virtualPath, string text);
        void Delete(string virtualPath);
    }

    /// <summary>
    /// Audio interface playing through the 386 PC speakers.
    /// </summary>
    public interface IVirtualAudio
    {
        /// <summary>Master volume multiplier (0..1) from ComputerAPI settings.</summary>
        float Volume { get; }

        /// <summary>Plays a square-wave PC speaker beep.</summary>
        void Beep(float frequencyHz, int durationMs);

        /// <summary>Plays an AudioClip through the PC speakers.</summary>
        void PlayClip(AudioClip clip, float volumeScale = 1f);

        /// <summary>Stops any currently playing speaker clip.</summary>
        void Stop();
    }

    /// <summary>
    /// Read-only view of the 386 PC modem state via 386API.
    /// </summary>
    public interface IModemInfo
    {
        bool IsAvailable { get; }
        bool Connected { get; }
        bool CordPluggedIn { get; }
        bool PhoneBillPaid { get; }
        float Baud { get; }
        float BytesPerSecond { get; }
        float GetDownloadTimeSeconds(int bytes);
    }

    /// <summary>
    /// Read-only view of the game and PC state.
    /// </summary>
    public interface IGameInfo
    {
        bool IsPoweredOn { get; }
        bool IsPlayerAtPC { get; }
        DateTime RealTime { get; }
        string GameDay { get; }
        float GameTimeHours { get; }
        float PlayerMoney { get; }
        bool DisketteInserted { get; }
        string DisketteExe { get; }
    }

    /// <summary>
    /// Member entry in a Steam lobby or voice room.
    /// </summary>
    public sealed class NetMember
    {
        public ulong Id;
        public string Name;
        public bool Self;
        public bool Talking;
    }

    /// <summary>
    /// Text message received from the active Steam lobby chat.
    /// </summary>
    public sealed class NetTextMessage
    {
        public ulong SenderId;
        public string SenderName;
        public string Text;
        public DateTime Timestamp;
    }

    /// <summary>
    /// Raw P2P packet received over SteamNetworking.
    /// </summary>
    public sealed class NetPacket
    {
        public ulong SenderId;
        public int Channel;
        public byte[] Data;
    }

    /// <summary>
    /// Zero-server Steamworks Lobby &amp; P2P networking interface.
    /// </summary>
    public interface IVirtualNet
    {
        bool IsAvailable { get; }
        ulong SelfId { get; }
        string SelfName { get; }
        bool InLobby { get; }
        bool IsConnecting { get; }
        string RoomTag { get; }
        int MemberCount { get; }
        string Status { get; }

        void JoinLobby(string roomTag, int maxMembers = 50);
        void JoinLobbyCustom(string lobbyKey, string lobbyValue, int maxMembers = 50, int dataChannel = 10);
        void LeaveLobby();
        NetMember[] GetMembers();

        bool SendText(string text);
        bool SendPacket(ulong targetSteamId, byte[] data, int length, bool reliable, int channel = 10);
        void BroadcastPacket(byte[] data, int length, bool reliable, int channel = 10);

        NetTextMessage ReadTextMessage();
        NetPacket ReadPacket();
    }

    /// <summary>
    /// Zero-server Steamworks P2P voice chat interface (8 kHz mono IMA ADPCM).
    /// </summary>
    public interface IVirtualVoice
    {
        bool IsAvailable { get; }
        bool InRoom { get; }
        bool IsConnecting { get; }
        string RoomTag { get; }
        int MemberCount { get; }
        string Status { get; }
        bool SelfMuted { get; set; }
        bool PushToTalk { get; set; }
        KeyCode PushToTalkKey { get; set; }
        bool Transmitting { get; }
        bool HasMicrophone { get; }
        float Volume { get; set; }

        void JoinRoom(string roomTag, int maxMembers = 25);
        void JoinRoomCustom(string lobbyKey, string lobbyValue, int maxMembers = 25, int voiceChannel = 11, byte packetTag = 0xC1);
        void LeaveRoom();
        bool IsMemberTalking(ulong steamId);
        NetMember[] GetMembers();
    }
}
