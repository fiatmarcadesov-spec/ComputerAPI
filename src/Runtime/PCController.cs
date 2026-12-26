using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using MSCLoader;
using UnityEngine;

namespace ComputerAPI
{
    /// <summary>
    /// Host MonoBehaviour running the active virtual OS lifecycle, F7 focus capture,
    /// IMGUI RenderTexture redirection, and Kernel Panic isolation.
    /// </summary>
    internal sealed class PCController : MonoBehaviour, IVirtualPC
    {
        public IVirtualScreen Screen => _screen;
        public IVirtualInput Input => _input;
        public IVirtualFS FS => _activeFs;
        public IVirtualAudio Audio => _audio;
        public IModemInfo Modem => _modem;
        public IGameInfo Game => _game;
        public IVirtualNet Net => _net;
        public IVirtualVoice Voice => _voice;

        public bool HasInputFocus => _hasFocus;
        public bool NetworkAllowed => _allowNetwork;
        public bool IsRunning => _activeOs != null || _inPanic;
        public string ActiveOsId => _activeOs != null ? _activeOs.Manifest.Id : null;

        private readonly Dictionary<string, IVirtualOS> _packages = new Dictionary<string, IVirtualOS>(StringComparer.OrdinalIgnoreCase);

        private ScreenHost _screen;
        private VirtualInput _input;
        private VirtualAudio _audio;
        private ModemInfo _modem;
        private GameInfo _game;
        private SteamNetService _net;
        private SteamVoiceService _voice;
        private RegistryStore _registry;
        private VirtualFS _activeFs;

        private string _dataDir;
        private IVirtualOS _activeOs;
        private bool _hasFocus;
        private bool _inPanic;
        private bool _wasPoweredOn;
        private bool _cursorStateSaved;
        private CursorLockMode _prevLockMode;
        private bool _prevCursorVisible;
        private bool _deferSuspendPos;

        // Saved player camera / cursor / crosshair state while F7 focus is active
        private readonly List<BehaviourState> _disabledPlayerBehaviours = new List<BehaviourState>();
        private GameObject _crosshairGo;
        private bool _prevCrosshairActive;
        private bool _playerStateSaved;

        private struct BehaviourState
        {
            public Behaviour Behaviour;
            public bool WasEnabled;
        }

        private TextMesh _posConsoleText;
        private FsmString _posCommandVar;
        private FsmString _posExeVar;
        private PlayMakerFSM _posTyperFsm;
        private bool _posLookedUp;
        private float _nextAttachTry;
        private bool _prevDiskIn;
        private string _prevDiskExe = string.Empty;

        // Settings synced from ComputerAPIMod
        private float _mouseSpeed = 1f;
        private bool _flipImgui;
        private bool _allowNetwork;
        private KeyCode _enterKey = KeyCode.F7;
        private KeyCode _enterModifier = KeyCode.None;

        public void Initialize(string dataDir)
        {
            _dataDir = dataDir;
            _screen = new ScreenHost();
            _input = new VirtualInput();
            _audio = new VirtualAudio(gameObject);
            _modem = new ModemInfo();
            _game = new GameInfo(_screen);
            _net = new SteamNetService(() => _allowNetwork, id => _voice != null && _voice.IsMember(id));
            _voice = new SteamVoiceService(() => _allowNetwork, () => _hasFocus, id => _net != null && _net.IsMember(id));
            _registry = new RegistryStore(dataDir);

            I386Bridge.RegisterCoreCommands(this);
            _screen.TryAttach();
            LookupPosReferences();
        }

        public void SyncSettings(float inset, float mouseSpeed, float volume, bool flipImgui, bool allowNetwork, KeyCode enterKey, KeyCode enterModifier)
        {
            if (_screen != null) _screen.ApplyInset(inset);
            _mouseSpeed = mouseSpeed;
            if (_audio != null) _audio.Volume = volume;
            _flipImgui = flipImgui;
            _allowNetwork = allowNetwork;
            _enterKey = enterKey != KeyCode.None ? enterKey : KeyCode.F7;
            _enterModifier = enterModifier;
        }

        public void RegisterOS(IVirtualOS os)
        {
            if (os == null || os.Manifest == null)
            {
                throw new ArgumentNullException("os");
            }
            os.Manifest.Validate();
            string id = os.Manifest.Id;

            if (_packages.ContainsKey(id))
            {
                ModConsole.Warning("[ComputerAPI] Replacing already registered OS package '" + id + "'.");
            }

            _packages[id] = os;

            if (os.Manifest.PreInstalled && !_registry.IsInstalled(id))
            {
                _registry.Install(id);
            }

            I386Bridge.RegisterPackageMedia(os, this);
            ModConsole.Print("[ComputerAPI] Registered OS '" + id + "' (" + os.Manifest.Name + " v" + os.Manifest.Version + ").");
        }

        public bool BootOS(string osId, bool requireInstalled, bool captureFocus)
        {
            if (string.IsNullOrEmpty(osId))
            {
                osId = _registry.DefaultOsId;
            }
            if (string.IsNullOrEmpty(osId))
            {
                I386Bridge.WriteLine("No OS installed. Use 'oslist' or 'osinstall <id>'.");
                return false;
            }

            IVirtualOS os;
            if (!_packages.TryGetValue(osId, out os))
            {
                I386Bridge.WriteLine("OS not found: " + osId);
                return false;
            }

            if (requireInstalled && !_registry.IsInstalled(os.Manifest.Id))
            {
                I386Bridge.WriteLine("OS '" + os.Manifest.Id + "' is not installed. Run: osinstall " + os.Manifest.Id);
                return false;
            }

            if (!_screen.TryAttach())
            {
                I386Bridge.WriteLine("COMPUTER/SYSTEM/Camera not ready.");
                return false;
            }

            ShutdownInternal(false);
            LookupPosReferences();

            try
            {
                _activeFs = new VirtualFS(_dataDir, os.Manifest.Id, os.Manifest.DiskQuotaMB);
                _screen.ConfigureForOS(os.Manifest);
                _input.ResetCursor(_screen.Width, _screen.Height);
                _activeOs = os;
                _inPanic = false;
                _deferSuspendPos = true;

                if (captureFocus)
                {
                    SetFocus(true);
                }

                os.OnBoot(this);
                return true;
            }
            catch (Exception ex)
            {
                EnterPanic(os.Manifest.Id, ex);
                return false;
            }
        }

        public void Exit()
        {
            ShutdownInternal(true);
        }

        public bool ExecuteDosCommand(string commandLine)
        {
            if (string.IsNullOrEmpty(commandLine) || commandLine.Trim().Length == 0) return false;
            string cmd = commandLine.Trim();
            string exe = cmd.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)[0];

            LookupPosReferences();
            ShutdownInternal(false);

            if (_posCommandVar != null) _posCommandVar.Value = cmd;
            if (_posExeVar != null) _posExeVar.Value = exe;

            if (_posTyperFsm != null)
            {
                try
                {
                    if (_posTyperFsm.GetGlobalTransition("CAPI_RUN") == null)
                    {
                        _posTyperFsm.AddGlobalTransition("CAPI_RUN", "Software list");
                    }
                    _posTyperFsm.enabled = true;
                    _posTyperFsm.SendEvent("CAPI_RUN");
                    return true;
                }
                catch (Exception ex)
                {
                    ModConsole.Warning("[ComputerAPI] ExecuteDosCommand failed to trigger 'CAPI_RUN': " + ex.Message);
                }
            }
            return false;
        }

        public void ReleaseFocus()
        {
            SetFocus(false);
        }

        public string GetDosConsoleText()
        {
            LookupPosReferences();
            return _posConsoleText != null ? (_posConsoleText.text ?? string.Empty) : string.Empty;
        }

        internal void HandlePowerOff()
        {
            ShutdownInternal(false);
        }

        internal void HandlePowerOn()
        {
            // Never auto-boot unless user explicitly turned osautorun ON.
            if (!_registry.Autorun) return;
            if (!string.IsNullOrEmpty(_registry.DefaultOsId) && _registry.IsInstalled(_registry.DefaultOsId))
            {
                BootOS(_registry.DefaultOsId, true, false);
            }
        }

        internal void HandleStartOsCommand(string targetId)
        {
            if (string.IsNullOrEmpty(targetId))
            {
                string def = _registry.DefaultOsId;
                if (string.IsNullOrEmpty(def) || !_registry.IsInstalled(def))
                {
                    I386Bridge.WriteLine("No default OS. Use 'oslist' and 'osinstall <id>'.");
                    return;
                }
                BootOS(def, true, true);
                return;
            }

            BootOS(targetId, true, true);
        }

        internal void HandlePackageCommand(string osId)
        {
            if (!_registry.IsInstalled(osId))
            {
                _registry.Install(osId);
                I386Bridge.WriteLine("Installed OS: " + osId + ". Type 'startos " + osId + "' or press " + _enterKey + ".");
            }
            else
            {
                BootOS(osId, true, true);
            }
        }

        internal void HandleOsListCommand()
        {
            if (_packages.Count == 0)
            {
                I386Bridge.WriteLine("No OS packages registered.");
                return;
            }

            I386Bridge.WriteLine("Installed / available OS packages:");
            foreach (KeyValuePair<string, IVirtualOS> kv in _packages)
            {
                OSManifest m = kv.Value.Manifest;
                bool inst = _registry.IsInstalled(m.Id);
                bool def = string.Equals(_registry.DefaultOsId, m.Id, StringComparison.OrdinalIgnoreCase);
                string tag = inst ? (def ? "[DEFAULT]" : "[INSTALLED]") : "[AVAILABLE]";
                I386Bridge.WriteLine("  " + m.Id + " v" + m.Version + " " + tag + " - " + m.Name);
            }
            I386Bridge.WriteLine("Autorun: " + (_registry.Autorun ? "ON" : "OFF") + " | Key: " + _enterKey);
        }

        internal void HandleOsInstallCommand(string targetId)
        {
            if (string.IsNullOrEmpty(targetId))
            {
                I386Bridge.WriteLine("Usage: osinstall <id>");
                return;
            }
            IVirtualOS os;
            if (!_packages.TryGetValue(targetId, out os))
            {
                I386Bridge.WriteLine("Unknown OS package: " + targetId);
                return;
            }
            _registry.Install(os.Manifest.Id);
            I386Bridge.WriteLine("Installed '" + os.Manifest.Id + "'. Start with 'startos " + os.Manifest.Id + "' or " + _enterKey + ".");
        }

        internal void HandleOsUninstallCommand(string targetId)
        {
            if (string.IsNullOrEmpty(targetId))
            {
                I386Bridge.WriteLine("Usage: osuninstall <id>");
                return;
            }
            if (string.Equals(ActiveOsId, targetId, StringComparison.OrdinalIgnoreCase))
            {
                ShutdownInternal(false);
            }
            if (_registry.Uninstall(targetId))
            {
                I386Bridge.WriteLine("Uninstalled '" + targetId + "'.");
            }
            else
            {
                I386Bridge.WriteLine("OS not installed: " + targetId);
            }
        }

        internal void HandleOsDefaultCommand(string targetId)
        {
            if (string.IsNullOrEmpty(targetId))
            {
                I386Bridge.WriteLine("Default OS: " + (_registry.DefaultOsId ?? "(none)"));
                return;
            }
            if (!_registry.IsInstalled(targetId))
            {
                I386Bridge.WriteLine("OS is not installed: " + targetId);
                return;
            }
            _registry.SetDefault(targetId);
            I386Bridge.WriteLine("Default OS set to '" + targetId + "'.");
        }

        internal void HandleOsAutorunCommand(string mode)
        {
            if (string.IsNullOrEmpty(mode))
            {
                I386Bridge.WriteLine("Autorun is " + (_registry.Autorun ? "ON" : "OFF") + ". Usage: osautorun on|off");
                return;
            }
            string m = mode.Trim().ToLowerInvariant();
            if (m == "on" || m == "1" || m == "true")
            {
                _registry.SetAutorun(true);
                I386Bridge.WriteLine("OS autorun enabled.");
            }
            else if (m == "off" || m == "0" || m == "false")
            {
                _registry.SetAutorun(false);
                I386Bridge.WriteLine("OS autorun disabled (DOS boots normally).");
            }
            else
            {
                I386Bridge.WriteLine("Usage: osautorun on|off");
            }
        }

        private void Update()
        {
            if (_screen == null) return;

            if (!_screen.IsAttached)
            {
                _posLookedUp = false;
                if (_game != null) _game.ResetSceneLookups();
                if (Time.realtimeSinceStartup >= _nextAttachTry)
                {
                    _nextAttachTry = Time.realtimeSinceStartup + 1f;
                    _screen.TryAttach();
                    LookupPosReferences();
                }
                return;
            }

            bool poweredOn = _game.IsPoweredOn;
            if (_wasPoweredOn && !poweredOn)
            {
                HandlePowerOff();
            }
            else if (!_wasPoweredOn && poweredOn)
            {
                HandlePowerOn();
            }
            _wasPoweredOn = poweredOn;

            if (!poweredOn) return;

            bool atPc = _game.IsPlayerAtPC;

            // Handle panic recovery keys
            if (_inPanic)
            {
                if (UnityEngine.Input.GetKeyDown(KeyCode.Return) ||
                    UnityEngine.Input.GetKeyDown(KeyCode.KeypadEnter) ||
                    UnityEngine.Input.GetKeyDown(KeyCode.Escape))
                {
                    ShutdownInternal(true);
                }
                return;
            }

            // F7 enters the default OS (or toggles input focus if already running)
            if (atPc && IsEnterKeyPressed())
            {
                if (_activeOs == null)
                {
                    BootOS(_registry.DefaultOsId, true, true);
                }
                else
                {
                    SetFocus(!_hasFocus);
                }
                return;
            }

            if (_activeOs == null) return;

            // Auto-release capture if player leaves the PC
            if (!atPc && _hasFocus)
            {
                SetFocus(false);
            }

            // Suspend vanilla POS/TELEBBS renderers and Typer FSM once 386API command transition finishes
            if (_deferSuspendPos)
            {
                _deferSuspendPos = false;
                _screen.SetPosSuspended(true);
            }
            else if (_activeOs != null && !_inPanic)
            {
                _screen.SetPosSuspended(true);
            }

            if (_hasFocus && _input.EmergencyExitPressed())
            {
                ShutdownInternal(true);
                return;
            }

            // Keep game/OS cursor locked and hidden every frame while OS input focus is active
            if (_hasFocus)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
                if (_posCommandVar != null)
                {
                    _posCommandVar.Value = string.Empty;
                }
            }

            _input.Update(_hasFocus, _screen.Width, _screen.Height, _mouseSpeed);
            if (_net != null) _net.Poll();
            if (_voice != null) _voice.Update();

            // Notify OS on physical floppy insert/eject
            bool diskIn = _game.DisketteInserted;
            string diskExe = _game.DisketteExe;
            if (diskIn != _prevDiskIn || (diskIn && diskExe != _prevDiskExe))
            {
                if (_prevDiskIn && !diskIn)
                {
                    try { _activeOs.OnDisketteEjected(_prevDiskExe); } catch { }
                }
                if (diskIn)
                {
                    try { _activeOs.OnDisketteInserted(diskExe, 0f); } catch { }
                }
                _prevDiskIn = diskIn;
                _prevDiskExe = diskExe;
            }

            try
            {
                _activeOs.OnUpdate(this, Time.deltaTime);
            }
            catch (Exception ex)
            {
                EnterPanic(_activeOs.Manifest.Id, ex);
            }
        }

        private void OnGUI()
        {
            if (_activeOs == null || _inPanic || _screen == null) return;
            if (_screen.RenderMode != OSRenderMode.IMGUI || _screen.RenderTexture == null) return;
            if (Event.current == null || Event.current.type != EventType.Repaint) return;

            RenderTexture prevRt = RenderTexture.active;
            Matrix4x4 prevMatrix = GUI.matrix;
            try
            {
                RenderTexture.active = _screen.RenderTexture;
                GL.Clear(true, true, Color.black);

                float rw = _screen.RenderTexture.width;
                float rh = _screen.RenderTexture.height;
                float sx = rw / Mathf.Max(1f, _screen.Width);
                float sy = rh / Mathf.Max(1f, _screen.Height);

                GUI.matrix = _flipImgui
                    ? Matrix4x4.TRS(new Vector3(0f, rh, 0f), Quaternion.identity, new Vector3(sx, -sy, 1f))
                    : Matrix4x4.Scale(new Vector3(sx, sy, 1f));

                _activeOs.OnGUI(this);
            }
            catch (Exception ex)
            {
                EnterPanic(_activeOs.Manifest.Id, ex);
            }
            finally
            {
                GUI.matrix = prevMatrix;
                RenderTexture.active = prevRt;
            }
        }

        private void SetFocus(bool focused)
        {
            if (_hasFocus == focused) return;
            _hasFocus = focused;

            if (focused)
            {
                _prevLockMode = Cursor.lockState;
                _prevCursorVisible = Cursor.visible;
                _cursorStateSaved = true;
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
                LockPlayerCameraAndCursor(true);
                _input.ClearBuffers();
            }
            else
            {
                LockPlayerCameraAndCursor(false);
                if (_cursorStateSaved)
                {
                    Cursor.lockState = _prevLockMode;
                    Cursor.visible = _prevCursorVisible;
                    _cursorStateSaved = false;
                }
                _input.ClearBuffers();
            }
        }

        private void LockPlayerCameraAndCursor(bool locked)
        {
            if (locked)
            {
                if (_playerStateSaved) return;
                _playerStateSaved = true;
                _disabledPlayerBehaviours.Clear();

                GameObject playerGo = GameObject.Find("PLAYER");
                if (playerGo != null)
                {
                    DisableMouseLookOn(playerGo);

                    PlayMakerFSM[] fsms = playerGo.GetComponents<PlayMakerFSM>();
                    for (int i = 0; i < fsms.Length; i++)
                    {
                        if (fsms[i].FsmName == "Update Cursor")
                        {
                            _disabledPlayerBehaviours.Add(new BehaviourState { Behaviour = fsms[i], WasEnabled = fsms[i].enabled });
                            fsms[i].enabled = false;
                        }
                    }

                    Transform fpsCam = playerGo.transform.Find("Pivot/AnimPivot/Camera/FPSCamera");
                    if (fpsCam != null)
                    {
                        DisableMouseLookOn(fpsCam.gameObject);
                    }
                }

                _crosshairGo = GameObject.Find("GUI/Crosshair");
                if (_crosshairGo != null)
                {
                    _prevCrosshairActive = _crosshairGo.activeSelf;
                    _crosshairGo.SetActive(false);
                }
            }
            else
            {
                if (!_playerStateSaved) return;
                _playerStateSaved = false;

                for (int i = 0; i < _disabledPlayerBehaviours.Count; i++)
                {
                    BehaviourState st = _disabledPlayerBehaviours[i];
                    if (st.Behaviour != null)
                    {
                        st.Behaviour.enabled = st.WasEnabled;
                    }
                }
                _disabledPlayerBehaviours.Clear();

                if (_crosshairGo != null)
                {
                    _crosshairGo.SetActive(_prevCrosshairActive);
                    _crosshairGo = null;
                }
            }
        }

        private void DisableMouseLookOn(GameObject go)
        {
            MonoBehaviour[] mbs = go.GetComponents<MonoBehaviour>();
            for (int i = 0; i < mbs.Length; i++)
            {
                MonoBehaviour mb = mbs[i];
                if (mb == null) continue;
                string typeName = mb.GetType().Name;
                if (typeName.IndexOf("MouseLook", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _disabledPlayerBehaviours.Add(new BehaviourState { Behaviour = mb, WasEnabled = mb.enabled });
                    mb.enabled = false;
                }
            }
        }

        private void EnterPanic(string osId, Exception ex)
        {
            ModConsole.Error("[ComputerAPI] Kernel panic in OS '" + osId + "': " + ex);
            _inPanic = true;
            _activeOs = null;
            _activeFs = null;
            SetFocus(false);
            if (_screen != null)
            {
                _screen.ShowPanicScreen(osId, ex);
            }
        }

        private void ShutdownInternal(bool clearCommandLine)
        {
            IVirtualOS old = _activeOs;
            _activeOs = null;
            _inPanic = false;
            _deferSuspendPos = false;
            SetFocus(false);

            if (old != null)
            {
                try
                {
                    old.OnShutdown(this);
                }
                catch (Exception ex)
                {
                    ModConsole.Error("[ComputerAPI] Error in OnShutdown of '" + old.Manifest.Id + "': " + ex.Message);
                }
            }

            if (_audio != null) _audio.Stop();
            if (_voice != null) _voice.LeaveRoom();
            if (_net != null) _net.LeaveLobby();
            if (_screen != null) _screen.Hide();
            _activeFs = null;

            if (clearCommandLine && _posCommandVar != null)
            {
                _posCommandVar.Value = string.Empty;
            }
        }

        private void LookupPosReferences()
        {
            if (_posLookedUp) return;
            GameObject computerGo = GameObject.Find("COMPUTER");
            if (computerGo == null) return;

            Transform pos = computerGo.transform.Find("SYSTEM/POS");
            if (pos == null) return;

            _posLookedUp = true;

            Transform textTr = pos.Find("Text");
            if (textTr != null)
            {
                _posConsoleText = textTr.GetComponent<TextMesh>();
            }

            PlayMakerFSM[] fsms = pos.GetComponentsInChildren<PlayMakerFSM>(true);
            for (int i = 0; i < fsms.Length; i++)
            {
                PlayMakerFSM f = fsms[i];
                if (f.FsmName == "Typer" && f.gameObject.name == "Command")
                {
                    _posTyperFsm = f;
                }
                FsmString v = f.FsmVariables.FindFsmString("Command");
                if (v != null && (_posCommandVar == null || f.gameObject.name == "Command"))
                {
                    _posCommandVar = v;
                }
                FsmString ev = f.FsmVariables.FindFsmString("EXE");
                if (ev != null && (_posExeVar == null || f.gameObject.name == "Command"))
                {
                    _posExeVar = ev;
                }
            }
        }

        private bool IsEnterKeyPressed()
        {
            if (!UnityEngine.Input.GetKeyDown(_enterKey)) return false;
            if (_enterModifier == KeyCode.None) return true;
            return UnityEngine.Input.GetKey(_enterModifier);
        }

        private void OnDestroy()
        {
            ShutdownInternal(false);
            ComputerAPI.Detach(this);
            if (_voice != null) { _voice.Dispose(); _voice = null; }
            if (_net != null) { _net.Dispose(); _net = null; }
            if (_audio != null)
            {
                _audio.Dispose();
                _audio = null;
            }
            if (_screen != null)
            {
                _screen.Dispose();
                _screen = null;
            }
        }
    }
}
