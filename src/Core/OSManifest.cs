using System;
using UnityEngine;

namespace ComputerAPI
{
    /// <summary>
    /// Rendering mode requested by a virtual OS.
    /// </summary>
    public enum OSRenderMode
    {
        /// <summary>Software pixel framebuffer (Texture2D with Color32[]) displayed on the 386 screen quad.</summary>
        Framebuffer = 0,
        /// <summary>Unity IMGUI rendered into a RenderTexture displayed on the 386 screen quad.</summary>
        IMGUI = 1,
        /// <summary>Direct Unity GameObjects/Sprites/TextMesh parented under Layer 14 (GUI) in front of COMPUTER/SYSTEM/Camera.</summary>
        NativeScene = 2
    }

    /// <summary>
    /// Origin from which an OS package was registered or installed.
    /// </summary>
    public enum OSPackageSource
    {
        BuiltIn = 0,
        Diskette = 1,
        BBS = 2,
        Plugin = 3
    }

    /// <summary>
    /// Metadata describing a virtual OS package registered with ComputerAPI.
    /// </summary>
    public sealed class OSManifest
    {
        /// <summary>Unique lowercase identifier (used with <c>startos &lt;id&gt;</c> and VFS folder name).</summary>
        public string Id;

        /// <summary>Human-readable display name.</summary>
        public string Name;

        /// <summary>Semantic or short version string (e.g. "1.0").</summary>
        public string Version = "1.0";

        /// <summary>Author name.</summary>
        public string Author = "Unknown";

        /// <summary>Short description shown in <c>oslist</c>.</summary>
        public string Description = string.Empty;

        /// <summary>Optional external DOS command alias (also used for diskette / BBS).</summary>
        public string LaunchAlias;

        /// <summary>Preferred rendering mode.</summary>
        public OSRenderMode RenderMode = OSRenderMode.Framebuffer;

        /// <summary>Virtual screen width in pixels (default 640).</summary>
        public int Width = 640;

        /// <summary>Virtual screen height in pixels (default 480).</summary>
        public int Height = 480;

        /// <summary>Use crisp nearest-neighbor pixel filtering (recommended for retro OSes).</summary>
        public bool PointFilter = true;

        /// <summary>Disk quota in megabytes for this OS's sandboxed C:\ drive.</summary>
        public int DiskQuotaMB = 16;

        /// <summary>If true, package is installed automatically on first run (still never auto-boots on PC power-on).</summary>
        public bool PreInstalled;

        /// <summary>Optional physical 386API diskette spawned in the world.</summary>
        public bool CreateDiskette;

        /// <summary>Default spawn position for the diskette when no save data exists.</summary>
        public Vector3 DiskettePosition = new Vector3(-10f, 0.5f, 0f);

        /// <summary>Default spawn rotation for the diskette when no save data exists.</summary>
        public Vector3 DisketteEulerAngles = new Vector3(270f, 0f, 0f);

        /// <summary>Optional 128x128 label texture for the diskette.</summary>
        public Texture2D DisketteTexture;

        /// <summary>Optional BBS listing via 386API TeleBBS.</summary>
        public bool AddToBBS;

        /// <summary>Download size shown in TeleBBS (in KB).</summary>
        public int BBSSizeKB = 320;

        /// <summary>Origin source label.</summary>
        public OSPackageSource Source = OSPackageSource.Plugin;

        internal void Validate()
        {
            if (Id == null || Id.Trim().Length == 0)
            {
                throw new ArgumentException("OSManifest.Id cannot be empty.");
            }
            Id = Id.Trim().ToLowerInvariant();
            for (int i = 0; i < Id.Length; i++)
            {
                char c = Id[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
                if (!ok)
                {
                    throw new ArgumentException("OSManifest.Id '" + Id + "' may only contain a-z, 0-9, '-' and '_'.");
                }
            }
            if (Name == null || Name.Trim().Length == 0)
            {
                Name = Id;
            }
            if (Width < 64) Width = 64;
            if (Width > 1280) Width = 1280;
            if (Height < 64) Height = 64;
            if (Height > 1024) Height = 1024;
            if (DiskQuotaMB < 1) DiskQuotaMB = 1;
            if (DiskQuotaMB > 256) DiskQuotaMB = 256;
            if (LaunchAlias != null)
            {
                LaunchAlias = LaunchAlias.Trim().ToLowerInvariant();
                if (LaunchAlias.Length == 0) LaunchAlias = null;
            }
        }
    }
}
