using System;
using UnityEngine;

namespace ComputerAPI
{
    /// <summary>
    /// Built-in reference OS demonstrating Framebuffer rendering, VFS, PC Speaker audio,
    /// modem status, virtual mouse/keyboard, and Kernel Panic isolation.
    /// Does NOT auto-boot: start with <c>startos</c> or press F7 at the 386 PC.
    /// </summary>
    internal sealed class MiniShellOS : VirtualOSBase
    {
        private readonly OSManifest _manifest = new OSManifest
        {
            Id = "minishell",
            Name = "MiniShell 3.1 (Demo OS)",
            Version = "0.1",
            Author = "ComputerAPI",
            Description = "Reference desktop built on ComputerAPI Framebuffer.",
            LaunchAlias = "minishell",
            RenderMode = OSRenderMode.Framebuffer,
            Width = 640,
            Height = 480,
            PointFilter = true,
            DiskQuotaMB = 16,
            PreInstalled = true,
            Source = OSPackageSource.BuiltIn
        };

        public override OSManifest Manifest => _manifest;

        private enum ActiveApp
        {
            None = 0,
            Notepad = 1,
            SysInfo = 2
        }

        private static readonly Color32 Teal = new Color32(0, 128, 128, 255);
        private static readonly Color32 Face = new Color32(192, 192, 192, 255);
        private static readonly Color32 Light = new Color32(255, 255, 255, 255);
        private static readonly Color32 Dark = new Color32(128, 128, 128, 255);
        private static readonly Color32 Navy = new Color32(0, 0, 128, 255);
        private static readonly Color32 Black = new Color32(0, 0, 0, 255);
        private static readonly Color32 Red = new Color32(180, 32, 32, 255);
        private static readonly Color32 Yellow = new Color32(220, 200, 80, 255);

        private const string NotesPath = "C:\\notes.txt";

        private ActiveApp _app = ActiveApp.SysInfo;
        private string _noteText = "Hello from ComputerAPI!\nType here and click Save.\n";
        private string _statusText = "Ready. F7 releases/captures mouse.";
        private bool _dirty = true;
        private float _lastClockSec = -1f;

        public override void OnBoot(IVirtualPC pc)
        {
            _app = ActiveApp.SysInfo;
            _statusText = "Ready. F7 toggles focus, Ctrl+Alt+Backspace exits.";
            if (pc.FS.Exists(NotesPath))
            {
                _noteText = pc.FS.ReadAllText(NotesPath);
            }
            pc.Audio.Beep(523f, 70);
            _dirty = true;
        }

        public override void OnUpdate(IVirtualPC pc, float deltaTime)
        {
            int sec = pc.Game.RealTime.Second;
            if (sec != (int)_lastClockSec)
            {
                _lastClockSec = sec;
                _dirty = true;
            }

            IVirtualInput inp = pc.Input;
            if (pc.HasInputFocus)
            {
                if (inp.LeftDown)
                {
                    HandleClick(pc, (int)inp.MouseX, (int)inp.MouseY);
                }

                if (_app == ActiveApp.Notepad)
                {
                    char ch;
                    while ((ch = inp.ReadChar()) != '\0')
                    {
                        HandleNoteChar(ch);
                    }
                }
                else
                {
                    inp.ClearBuffers();
                }

                _dirty = true;
            }

            if (_dirty)
            {
                Render(pc);
                _dirty = false;
            }
        }

        private void HandleNoteChar(char ch)
        {
            if (ch == '\b')
            {
                if (_noteText.Length > 0)
                {
                    _noteText = _noteText.Substring(0, _noteText.Length - 1);
                }
            }
            else if (ch == '\n' || (ch >= 32 && ch <= 126))
            {
                if (_noteText.Length < 600)
                {
                    _noteText += ch;
                }
            }
        }

        private void HandleClick(IVirtualPC pc, int mx, int my)
        {
            // Program Manager icons (left column)
            if (InRect(mx, my, 24, 52, 112, 34))
            {
                _app = ActiveApp.SysInfo;
                _statusText = "Opened System Info.";
            }
            else if (InRect(mx, my, 24, 96, 112, 34))
            {
                _app = ActiveApp.Notepad;
                _statusText = "Notepad active. Type to edit.";
            }
            else if (InRect(mx, my, 24, 140, 112, 34))
            {
                pc.Audio.Beep(660f, 80);
                _statusText = "PC Speaker Beep (660 Hz).";
            }
            else if (InRect(mx, my, 24, 184, 112, 34))
            {
                throw new InvalidOperationException("User triggered Kernel Panic demo test.");
            }
            else if (InRect(mx, my, 24, 228, 112, 34))
            {
                pc.Exit();
                return;
            }

            // Notepad Save button
            if (_app == ActiveApp.Notepad && InRect(mx, my, 174, 386, 84, 26))
            {
                pc.FS.WriteAllText(NotesPath, _noteText);
                _statusText = "Saved " + NotesPath + " (" + _noteText.Length + " bytes).";
                pc.Audio.Beep(880f, 50);
            }
            // Taskbar Exit button
            else if (InRect(mx, my, 8, 454, 72, 22))
            {
                pc.Exit();
            }
        }

        private void Render(IVirtualPC pc)
        {
            Framebuffer fb = pc.Screen.Framebuffer;
            if (fb == null) return;

            fb.Clear(Teal);

            // Top header bar
            fb.DrawBevelRect(0, 0, 640, 26, Navy, Light, Dark, false);
            fb.DrawText(10, 9, "MiniShell 3.1  -  ComputerAPI Reference OS", Light, 1);

            // Left Program Manager dock
            fb.DrawBevelRect(12, 36, 136, 400, Face, Light, Dark, false);
            fb.FillRect(16, 40, 128, 8, Navy);
            DrawButton(fb, 24, 52, 112, 34, "SysInfo", _app == ActiveApp.SysInfo);
            DrawButton(fb, 24, 96, 112, 34, "Notepad", _app == ActiveApp.Notepad);
            DrawButton(fb, 24, 140, 112, 34, "Beep", false);
            DrawButton(fb, 24, 184, 112, 34, "Test BSOD", false);
            DrawButton(fb, 24, 228, 112, 34, "Exit DOS", false);

            fb.DrawText(24, 290, "C:\\ drive", Black, 1);
            long usedKb = pc.FS.UsedBytes / 1024L;
            long quotaMb = pc.FS.QuotaBytes / (1024L * 1024L);
            fb.DrawText(24, 306, usedKb + " KB / " + quotaMb + " MB", Black, 1);

            // Main app window
            fb.DrawBevelRect(160, 36, 468, 400, Face, Light, Dark, false);
            fb.FillRect(164, 40, 460, 22, Navy);

            if (_app == ActiveApp.SysInfo)
            {
                fb.DrawText(172, 47, "System Information", Light, 1);
                int y = 76;
                fb.DrawText(176, y, "OS:         " + _manifest.Name, Black, 1); y += 18;
                fb.DrawText(176, y, "Render:     Framebuffer " + fb.Width + "x" + fb.Height, Black, 1); y += 18;
                fb.DrawText(176, y, "Modem:      " + (pc.Modem.Connected ? "CONNECTED" : "OFFLINE") +
                                    " (" + pc.Modem.Baud.ToString("F0") + " baud)", Black, 1); y += 18;
                fb.DrawText(176, y, "Phone bill: " + (pc.Modem.PhoneBillPaid ? "PAID" : "UNPAID"), Black, 1); y += 18;
                fb.DrawText(176, y, "Focus (F7): " + (pc.HasInputFocus ? "CAPTURED" : "RELEASED"), Black, 1); y += 18;
                fb.DrawText(176, y, "Game day:   " + pc.Game.GameDay + "  Money: " + pc.Game.PlayerMoney.ToString("F0"), Black, 1); y += 18;
                fb.DrawText(176, y, "Real time:  " + pc.Game.RealTime.ToString("HH:mm:ss"), Black, 1); y += 28;
                fb.DrawBevelRect(176, y, 434, 88, Light, Light, Dark, true);
                fb.DrawText(186, y + 12, "Commands in DOS (386API):", Navy, 1);
                fb.DrawText(186, y + 30, "  startos [id]     oslist", Black, 1);
                fb.DrawText(186, y + 46, "  osinstall <id>   osuninstall <id>", Black, 1);
                fb.DrawText(186, y + 62, "  osdefault <id>   osautorun on|off", Black, 1);
            }
            else if (_app == ActiveApp.Notepad)
            {
                fb.DrawText(172, 47, "Notepad - " + NotesPath, Light, 1);
                fb.DrawBevelRect(174, 70, 440, 306, Light, Light, Dark, true);
                DrawWrappedText(fb, 182, 80, _noteText + (pc.HasInputFocus ? "_" : ""), 52, Black);
                DrawButton(fb, 174, 386, 84, 26, "Save", false);
            }

            // Bottom taskbar
            fb.DrawBevelRect(0, 448, 640, 32, Face, Light, Dark, false);
            DrawButton(fb, 8, 454, 72, 22, "Exit", false);
            fb.DrawText(92, 461, _statusText, Black, 1);
            string clock = pc.Game.RealTime.ToString("HH:mm:ss");
            fb.DrawBevelRect(554, 454, 78, 22, Face, Light, Dark, true);
            fb.DrawText(562, 461, clock, Black, 1);

            if (pc.HasInputFocus)
            {
                fb.DrawCursor((int)pc.Input.MouseX, (int)pc.Input.MouseY);
            }

            fb.Present();
        }

        private static void DrawButton(Framebuffer fb, int x, int y, int w, int h, string label, bool pressed)
        {
            fb.DrawBevelRect(x, y, w, h, pressed ? Yellow : Face, Light, Dark, pressed);
            int tx = x + Math.Max(4, (w - label.Length * 8) / 2);
            int ty = y + Math.Max(4, (h - 8) / 2);
            fb.DrawText(tx, ty, label, Black, 1);
        }

        private static void DrawWrappedText(Framebuffer fb, int x, int y, string text, int maxCols, Color32 color)
        {
            int col = 0;
            int row = 0;
            for (int i = 0; i < text.Length && row < 28; i++)
            {
                char c = text[i];
                if (c == '\r') continue;
                if (c == '\n')
                {
                    col = 0;
                    row++;
                    continue;
                }
                if (col >= maxCols)
                {
                    col = 0;
                    row++;
                    if (row >= 28) break;
                }
                fb.DrawText(x + col * 8, y + row * 10, c.ToString(), color, 1);
                col++;
            }
        }

        private static bool InRect(int x, int y, int rx, int ry, int rw, int rh)
        {
            return x >= rx && y >= ry && x < rx + rw && y < ry + rh;
        }
    }
}
