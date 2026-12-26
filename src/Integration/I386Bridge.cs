using System;
using System.Collections.Generic;
using I386API;
using MSCLoader;
using UnityEngine;

namespace ComputerAPI
{
    /// <summary>
    /// Integrates ComputerAPI with 386API (commands, physical diskettes, TeleBBS, power events, speakers).
    /// Must be called in OnLoad (after 386API's PreLoad).
    /// </summary>
    internal static class I386Bridge
    {
        private static I386 _boundI386;
        private static readonly HashSet<string> _registeredExternal = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static bool IsReady => I386.i386 != null;

        public static void RegisterCoreCommands(PCController controller)
        {
            if (!IsReady)
            {
                ModConsole.Warning("[ComputerAPI] 386API not initialized; DOS commands skipped (F7 still works).");
                return;
            }

            if (_boundI386 == I386.i386) return;
            _boundI386 = I386.i386;
            _registeredExternal.Clear();

            Command.CreateBuiltIn("startos", () =>
            {
                string[] args = I386.Args;
                string target = (args != null && args.Length > 1) ? args[1] : null;
                controller.HandleStartOsCommand(target);
                return true;
            }, null);

            Command.CreateBuiltIn("oslist", () =>
            {
                controller.HandleOsListCommand();
                return true;
            }, null);

            Command.CreateBuiltIn("osinstall", () =>
            {
                string[] args = I386.Args;
                string target = (args != null && args.Length > 1) ? args[1] : null;
                controller.HandleOsInstallCommand(target);
                return true;
            }, null);

            Command.CreateBuiltIn("osuninstall", () =>
            {
                string[] args = I386.Args;
                string target = (args != null && args.Length > 1) ? args[1] : null;
                controller.HandleOsUninstallCommand(target);
                return true;
            }, null);

            Command.CreateBuiltIn("osdefault", () =>
            {
                string[] args = I386.Args;
                string target = (args != null && args.Length > 1) ? args[1] : null;
                controller.HandleOsDefaultCommand(target);
                return true;
            }, null);

            Command.CreateBuiltIn("osautorun", () =>
            {
                string[] args = I386.Args;
                string mode = (args != null && args.Length > 1) ? args[1] : null;
                controller.HandleOsAutorunCommand(mode);
                return true;
            }, null);

            I386.OnTurnOff += controller.HandlePowerOff;
            I386.OnTurnOn += controller.HandlePowerOn;

            ModConsole.Print("[ComputerAPI] 386API commands registered: startos, oslist, osinstall, osuninstall, osdefault, osautorun.");
        }

        public static void RegisterPackageMedia(IVirtualOS os, PCController controller)
        {
            if (os == null || !IsReady) return;
            OSManifest m = os.Manifest;
            if (!m.CreateDiskette && !m.AddToBBS && string.IsNullOrEmpty(m.LaunchAlias)) return;

            string exe = !string.IsNullOrEmpty(m.LaunchAlias) ? m.LaunchAlias : m.Id;
            if (_registeredExternal.Contains(exe)) return;
            _registeredExternal.Add(exe);

            Command cmd = Command.Create(exe, () =>
            {
                controller.HandlePackageCommand(m.Id);
                return true;
            }, null);

            if (cmd == null) return;

            if (m.CreateDiskette)
            {
                Diskette disk = Diskette.Create(exe, m.DiskettePosition, m.DisketteEulerAngles);
                if (disk != null)
                {
                    disk.kb = m.BBSSizeKB;
                    if (m.DisketteTexture != null)
                    {
                        disk.SetTexture(m.DisketteTexture);
                    }
                }
            }

            if (m.AddToBBS)
            {
                BulletinBoardSystem.Add(exe, m.BBSSizeKB);
            }
        }

        public static void WriteLine(string text)
        {
            if (IsReady)
            {
                I386.POS_WriteNewLine(text ?? string.Empty);
            }
            else
            {
                ModConsole.Print("[ComputerAPI] " + (text ?? string.Empty));
            }
        }

        public static GameObject TryGetSpeakersObject()
        {
            if (!IsReady) return null;
            return I386.Speakers;
        }
    }
}
