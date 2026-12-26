using System;
using System.Collections.Generic;
using System.IO;
using MSCLoader;
using UnityEngine;

namespace ComputerAPI
{
    /// <summary>
    /// Public registration facade for third-party virtual OS mods.
    /// Safe to call before or after ComputerAPI finishes OnLoad.
    /// </summary>
    public static class ComputerAPI
    {
        private static PCController _controller;
        private static readonly List<IVirtualOS> _pending = new List<IVirtualOS>();

        /// <summary>True when ComputerAPI has finished initializing in OnLoad.</summary>
        public static bool IsReady => _controller != null;

        /// <summary>True when any virtual OS (or Kernel Panic screen) is currently displayed.</summary>
        public static bool IsRunning => _controller != null && _controller.IsRunning;

        /// <summary>ID of the currently running virtual OS, or null.</summary>
        public static string ActiveOsId => _controller != null ? _controller.ActiveOsId : null;

        /// <summary>Registers a virtual OS package with ComputerAPI.</summary>
        public static void RegisterOS(IVirtualOS os)
        {
            if (os == null) throw new ArgumentNullException("os");
            if (_controller != null)
            {
                _controller.RegisterOS(os);
            }
            else
            {
                _pending.Add(os);
            }
        }

        /// <summary>Starts an OS by ID (or the default OS when null).</summary>
        public static bool BootOS(string osId = null, bool requireInstalled = true, bool captureFocus = true)
        {
            if (_controller == null) return false;
            return _controller.BootOS(osId, requireInstalled, captureFocus);
        }

        /// <summary>Stops the active OS and returns to the vanilla DOS prompt.</summary>
        public static void ShutdownOS()
        {
            if (_controller != null) _controller.Exit();
        }

        internal static void Attach(PCController controller)
        {
            _controller = controller;
            for (int i = 0; i < _pending.Count; i++)
            {
                try
                {
                    _controller.RegisterOS(_pending[i]);
                }
                catch (Exception ex)
                {
                    ModConsole.Error("[ComputerAPI] Failed to register queued OS: " + ex.Message);
                }
            }
            _pending.Clear();
        }

        internal static void Detach(PCController controller)
        {
            if (_controller == controller)
            {
                _controller = null;
            }
        }
    }

    /// <summary>
    /// MSCLoader entry point for ComputerAPI.
    /// </summary>
    public sealed class ComputerAPIMod : Mod
    {
        public override string ID => "ComputerAPI";
        public override string Name => "Computer API";
        public override string Author => "ComputerAPI Team";
        public override string Version => "0.1.0";
        public override string Description => "Virtual OS runtime for the 386 PC (Framebuffer, IMGUI, SceneRoot, F7 capture, VFS, PC Speaker, 386API).";
        public override Game SupportedGames => Game.MyWinterCar;

        private SettingsSlider _crtInset;
        private SettingsSlider _mouseSpeed;
        private SettingsSlider _speakerVolume;
        private SettingsCheckBox _flipImgui;
        private SettingsCheckBox _allowNetwork;
        private SettingsKeybind _enterKey;

        private GameObject _hostGo;
        private PCController _controller;

        public override void ModSetup()
        {
            SetupFunction(Setup.OnLoad, OnLoad);
            SetupFunction(Setup.Update, OnUpdate);
            SetupFunction(Setup.ModSettings, ModSettings);
        }

        private void ModSettings()
        {
            Settings.AddHeader("Display");
            _crtInset = Settings.AddSlider("crt_inset", "CRT edge inset", 0f, 0.15f, 0.03f, null, 2);
            _flipImgui = Settings.AddCheckBox("flip_imgui", "Flip IMGUI Y axis", SystemInfo.graphicsDeviceVersion.StartsWith("Direct3D", StringComparison.OrdinalIgnoreCase));

            Settings.AddHeader("Input");
            _enterKey = Keybind.Add("enter_os_key", "Enter / toggle OS focus", KeyCode.F7);
            _mouseSpeed = Settings.AddSlider("mouse_speed", "Mouse speed", 0.2f, 3.0f, 1.0f, null, 1);

            Settings.AddHeader("Audio & Security");
            _speakerVolume = Settings.AddSlider("speaker_volume", "PC Speaker volume", 0f, 1f, 0.5f, null, 2);
            _allowNetwork = Settings.AddCheckBox("allow_network", "Allow OS network access", false);
        }

        private void OnLoad()
        {
            string dataDir = Path.Combine(ModLoader.GetModSettingsFolder(this), "Data");
            Directory.CreateDirectory(dataDir);

            if (_hostGo != null)
            {
                UnityEngine.Object.Destroy(_hostGo);
                _hostGo = null;
            }

            _hostGo = new GameObject("ComputerAPI_Host");
            UnityEngine.Object.DontDestroyOnLoad(_hostGo);
            _controller = _hostGo.AddComponent<PCController>();
            _controller.Initialize(dataDir);

            SyncSettings();

            ComputerAPI.Attach(_controller);
            ComputerAPI.RegisterOS(new MiniShellOS());

            ModConsole.Print("[ComputerAPI] Ready. PC boots into DOS by default; press F7 or type 'startos'.");
        }

        private void OnUpdate()
        {
            SyncSettings();
        }

        private void SyncSettings()
        {
            if (_controller == null) return;
            float inset = _crtInset != null ? _crtInset.GetValue() : 0.03f;
            float mouse = _mouseSpeed != null ? _mouseSpeed.GetValue() : 1.0f;
            float vol = _speakerVolume != null ? _speakerVolume.GetValue() : 0.5f;
            bool flip = _flipImgui != null && _flipImgui.GetValue();
            bool net = _allowNetwork != null && _allowNetwork.GetValue();
            KeyCode key = _enterKey != null ? _enterKey.GetKeyValue : KeyCode.F7;
            KeyCode mod = _enterKey != null ? _enterKey.GetModifierValue : KeyCode.None;
            _controller.SyncSettings(inset, mouse, vol, flip, net, key, mod);
        }
    }
}
