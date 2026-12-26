using System;
using HutongGames.PlayMaker;
using I386API;
using UnityEngine;

namespace ComputerAPI
{
    internal sealed class GameInfo : IGameInfo
    {
        private readonly ScreenHost _screen;
        private FsmBool _playerComputer;
        private FsmFloat _playerMoney;
        private FsmInt _globalDay;
        private FsmFloat _timeOfDay;
        private FsmBool _disketteIn;
        private FsmString _disketteContents;
        private bool _varsLookedUp;
        private bool _diskVarsLookedUp;

        private static readonly string[] DayNames = new string[]
        {
            "?", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"
        };

        public GameInfo(ScreenHost screen)
        {
            _screen = screen;
        }

        private void EnsureVars()
        {
            if (_varsLookedUp) return;
            _varsLookedUp = true;

            PlayMakerGlobals globals = PlayMakerGlobals.Instance;
            if (globals == null || globals.Variables == null) return;

            _playerComputer = globals.Variables.FindFsmBool("PlayerComputer");
            _playerMoney = globals.Variables.FindFsmFloat("PlayerMoney");
            _globalDay = globals.Variables.FindFsmInt("GlobalDay");
            _timeOfDay = globals.Variables.FindFsmFloat("GlobalTime");
        }

        public bool IsPoweredOn
        {
            get
            {
                if (_screen != null && _screen.SystemCamera != null)
                {
                    return _screen.SystemCamera.gameObject.activeInHierarchy;
                }
                return false;
            }
        }

        public bool IsPlayerAtPC
        {
            get
            {
                EnsureVars();
                if (_playerComputer != null) return _playerComputer.Value;
                if (I386.i386 != null) return I386.PlayerControl;
                return false;
            }
        }

        public DateTime RealTime => DateTime.Now;

        public string GameDay
        {
            get
            {
                EnsureVars();
                if (_globalDay == null) return "?";
                int d = _globalDay.Value;
                if (d >= 1 && d <= 7) return DayNames[d];
                return d.ToString();
            }
        }

        public float GameTimeHours
        {
            get
            {
                EnsureVars();
                return _timeOfDay != null ? _timeOfDay.Value : 0f;
            }
        }

        public void ResetSceneLookups()
        {
            _diskVarsLookedUp = false;
            _disketteIn = null;
            _disketteContents = null;
        }

        private void EnsureDiskVars()
        {
            if (_diskVarsLookedUp) return;
            GameObject comp = GameObject.Find("COMPUTER");
            if (comp == null) return;
            _diskVarsLookedUp = true;

            PlayMakerFSM[] fsms = comp.GetComponentsInChildren<PlayMakerFSM>(true);
            for (int i = 0; i < fsms.Length; i++)
            {
                if (_disketteIn == null)
                {
                    FsmBool b = fsms[i].FsmVariables.FindFsmBool("DisketteIn");
                    if (b != null) _disketteIn = b;
                }
                if (_disketteContents == null)
                {
                    FsmString s = fsms[i].FsmVariables.FindFsmString("DisketteContents");
                    if (s != null) _disketteContents = s;
                }
                if (_disketteIn != null && _disketteContents != null) break;
            }
        }

        public bool DisketteInserted
        {
            get
            {
                EnsureDiskVars();
                return _disketteIn != null && _disketteIn.Value;
            }
        }

        public string DisketteExe
        {
            get
            {
                EnsureDiskVars();
                return _disketteContents != null ? (_disketteContents.Value ?? string.Empty) : string.Empty;
            }
        }

        public float PlayerMoney
        {
            get
            {
                EnsureVars();
                return _playerMoney != null ? _playerMoney.Value : 0f;
            }
        }
    }
}
