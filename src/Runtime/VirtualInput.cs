using System;
using System.Collections.Generic;
using UnityEngine;

namespace ComputerAPI
{
    /// <summary>
    /// Scoped virtual mouse and keyboard input while the player is focused inside an OS (F7).
    /// </summary>
    internal sealed class VirtualInput : IVirtualInput
    {
        public float MouseX { get; private set; }
        public float MouseY { get; private set; }
        public Vector2 MousePosition => new Vector2(MouseX, MouseY);
        public float ScrollDelta { get; private set; }

        public bool LeftDown { get; private set; }
        public bool LeftHeld { get; private set; }
        public bool LeftUp { get; private set; }
        public bool LeftDoubleClick { get; private set; }

        public bool RightDown { get; private set; }
        public bool RightHeld { get; private set; }
        public bool RightUp { get; private set; }

        public bool MiddleDown { get; private set; }

        public bool CtrlHeld { get; private set; }
        public bool ShiftHeld { get; private set; }
        public bool AltHeld { get; private set; }

        private readonly Queue<char> _charQueue = new Queue<char>();
        private readonly Queue<KeyCode> _keyQueue = new Queue<KeyCode>();
        private readonly KeyCode[] _allKeys;

        private float _lastClickTime = -10f;
        private Vector2 _lastClickPos;
        private bool _active;

        public VirtualInput()
        {
            _allKeys = (KeyCode[])Enum.GetValues(typeof(KeyCode));
        }

        public void ResetCursor(int width, int height)
        {
            MouseX = width * 0.5f;
            MouseY = height * 0.5f;
            ClearBuffers();
            ClearFrameFlags();
        }

        public void ClearBuffers()
        {
            _charQueue.Clear();
            _keyQueue.Clear();
        }

        public void ClearFrameFlags()
        {
            ScrollDelta = 0f;
            LeftDown = false;
            LeftUp = false;
            LeftDoubleClick = false;
            RightDown = false;
            RightUp = false;
            MiddleDown = false;
            if (!_active)
            {
                LeftHeld = false;
                RightHeld = false;
                CtrlHeld = false;
                ShiftHeld = false;
                AltHeld = false;
            }
        }

        public void Update(bool captured, int width, int height, float mouseSpeed)
        {
            _active = captured;
            ClearFrameFlags();
            if (!captured)
            {
                return;
            }

            float sens = 10f * Mathf.Max(0.1f, mouseSpeed);
            float dx = Input.GetAxis("Mouse X") * sens;
            float dy = -Input.GetAxis("Mouse Y") * sens;

            MouseX = Mathf.Clamp(MouseX + dx, 0f, Math.Max(0, width - 1));
            MouseY = Mathf.Clamp(MouseY + dy, 0f, Math.Max(0, height - 1));

            ScrollDelta = Input.GetAxis("Mouse ScrollWheel");

            LeftDown = Input.GetMouseButtonDown(0);
            LeftHeld = Input.GetMouseButton(0);
            LeftUp = Input.GetMouseButtonUp(0);

            if (LeftDown)
            {
                float now = Time.realtimeSinceStartup;
                Vector2 pos = MousePosition;
                if (now - _lastClickTime < 0.42f && (pos - _lastClickPos).magnitude < 6f)
                {
                    LeftDoubleClick = true;
                    _lastClickTime = -10f;
                }
                else
                {
                    _lastClickTime = now;
                    _lastClickPos = pos;
                }
            }

            RightDown = Input.GetMouseButtonDown(1);
            RightHeld = Input.GetMouseButton(1);
            RightUp = Input.GetMouseButtonUp(1);
            MiddleDown = Input.GetMouseButtonDown(2);

            CtrlHeld = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            ShiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            AltHeld = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);

            string typed = Input.inputString;
            if (!string.IsNullOrEmpty(typed))
            {
                for (int i = 0; i < typed.Length; i++)
                {
                    char c = typed[i];
                    if (c == '\r') c = '\n';
                    _charQueue.Enqueue(c);
                }
            }

            for (int i = 0; i < _allKeys.Length; i++)
            {
                KeyCode k = _allKeys[i];
                if (k == KeyCode.None) continue;
                if (Input.GetKeyDown(k))
                {
                    _keyQueue.Enqueue(k);
                }
            }
        }

        public bool EmergencyExitPressed()
        {
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            return ctrl && alt && Input.GetKeyDown(KeyCode.Backspace);
        }

        public bool GetKey(KeyCode key) => _active && Input.GetKey(key);
        public bool GetKeyDown(KeyCode key) => _active && Input.GetKeyDown(key);
        public bool GetKeyUp(KeyCode key) => _active && Input.GetKeyUp(key);

        public char ReadChar()
        {
            return _charQueue.Count > 0 ? _charQueue.Dequeue() : '\0';
        }

        public KeyCode ReadKey()
        {
            return _keyQueue.Count > 0 ? _keyQueue.Dequeue() : KeyCode.None;
        }
    }
}
