using System;
using System.Collections.Generic;
using MSCLoader;
using Steamworks;
using UnityEngine;

namespace ComputerAPI
{
    /// <summary>
    /// Zero-server Steamworks P2P voice chat using 8 kHz mono IMA ADPCM (40 ms frames, 166 bytes/packet).
    /// Uses distinct key 'capi_voice' and P2P channel 11 so it never conflicts with other mods.
    /// </summary>
    internal sealed class SteamVoiceService : IVirtualVoice, IDisposable
    {
        public const int DefaultVoiceChannel = 11;
        private const string DefaultVoiceLobbyKey = "capi_voice";
        private const int SampleRate = 8000;
        private const int FrameSamples = 320;
        private const int HeaderSize = 6;
        private const int PacketSize = 166;
        private const byte DefaultPacketTag = 0xC1;
        private const float GateLevel = 0.02f;
        private const float GateHold = 0.4f;
        private const float TalkingShowTime = 0.3f;
        private const int MaxPacketsPerSecond = 40;

        private sealed class PeerPlayer
        {
            private readonly GameObject _go;
            private readonly AudioSource _source;
            private readonly object _lock = new object();
            private readonly float[] _ring;
            private int _readPos, _writePos, _count;
            private readonly int _maxDelay;

            public float Volume { set { if (_source != null) _source.volume = value; } }

            public PeerPlayer(ulong steamId, int rate)
            {
                _ring = new float[rate * 2];
                _maxDelay = rate / 2;
                _go = new GameObject("ComputerAPI_Voice_" + steamId);
                UnityEngine.Object.DontDestroyOnLoad(_go);
                _source = _go.AddComponent<AudioSource>();
                AudioClip clip = AudioClip.Create("CAPI_Voice_" + steamId, rate, 1, rate, true, OnAudioRead);
                _source.clip = clip;
                _source.loop = true;
                _source.spatialBlend = 0f;
                _source.Play();
            }

            public void Push(short[] samples, int length)
            {
                lock (_lock)
                {
                    for (int i = 0; i < length; i++)
                    {
                        float s = samples[i] / 32768f;
                        float abs = s < 0f ? -s : s;
                        if (abs > 0.6f)
                        {
                            float lim = 0.6f + (abs - 0.6f) * 0.25f;
                            s = s < 0f ? -lim : lim;
                        }
                        _ring[_writePos] = s;
                        _writePos = (_writePos + 1) % _ring.Length;
                        if (_count < _ring.Length) _count++;
                        else _readPos = (_readPos + 1) % _ring.Length;
                    }
                    while (_count > _maxDelay)
                    {
                        _readPos = (_readPos + 1) % _ring.Length;
                        _count--;
                    }
                }
            }

            private void OnAudioRead(float[] data)
            {
                lock (_lock)
                {
                    for (int i = 0; i < data.Length; i++)
                    {
                        if (_count > 0)
                        {
                            data[i] = _ring[_readPos];
                            _readPos = (_readPos + 1) % _ring.Length;
                            _count--;
                        }
                        else
                        {
                            data[i] = 0f;
                        }
                    }
                }
            }

            public void Destroy()
            {
                try
                {
                    if (_source != null) _source.Stop();
                    if (_go != null) UnityEngine.Object.Destroy(_go);
                }
                catch { }
            }
        }

        private readonly Func<bool> _isNetworkAllowed;
        private readonly Func<bool> _hasInputFocus;
        private readonly Func<ulong, bool> _extraPeerAllowed;

        private CSteamID _lobby = CSteamID.Nil;
        private bool _callbacksInit;
        private bool _busy;
        private int _maxMembers = 25;
        private string _activeLobbyKey = DefaultVoiceLobbyKey;
        private int _activeChannel = DefaultVoiceChannel;
        private byte _activePacketTag = DefaultPacketTag;

        private CallResult<LobbyMatchList_t> _listResult;
        private CallResult<LobbyEnter_t> _enterResult;
        private CallResult<LobbyCreated_t> _createResult;

        private AudioClip _micClip;
        private int _micFreq;
        private int _micReadPos;
        private float[] _micData = new float[0];
        private double _resampleStep;
        private double _resamplePos;
        private float _acc;
        private int _accCount;
        private readonly short[] _frame = new short[FrameSamples];
        private int _frameFill;
        private ushort _seq;
        private readonly AdpcmCodec.State _encoder = new AdpcmCodec.State();
        private readonly AdpcmCodec.State _decoder = new AdpcmCodec.State();
        private readonly byte[] _sendBuffer = new byte[PacketSize];
        private readonly byte[] _recvBuffer = new byte[512];
        private readonly short[] _decodeBuffer = new short[1024];

        private float _lastLoud = -99f;
        private float _lastSent = -99f;

        private readonly Dictionary<ulong, PeerPlayer> _players = new Dictionary<ulong, PeerPlayer>();
        private readonly Dictionary<ulong, float> _lastHeard = new Dictionary<ulong, float>();
        private readonly Dictionary<ulong, int> _packetCount = new Dictionary<ulong, int>();
        private readonly List<ulong> _gone = new List<ulong>();
        private int _packetSecond = -1;

        public string RoomTag { get; private set; }
        public string Status { get; private set; }
        public bool SelfMuted { get; set; }
        public bool PushToTalk { get; set; } = true;
        public KeyCode PushToTalkKey { get; set; } = KeyCode.V;
        public bool Transmitting { get; private set; }
        public float Volume { get; set; } = 0.8f;

        public bool HasMicrophone => _micClip != null;
        public bool InRoom => _lobby != CSteamID.Nil && _lobby.IsValid();
        public bool IsConnecting => _busy;
        public int MemberCount => InRoom ? SteamMatchmaking.GetNumLobbyMembers(_lobby) : 0;

        public bool IsAvailable
        {
            get
            {
                try { return SteamUser.GetSteamID().IsValid(); }
                catch { return false; }
            }
        }

        private ulong SelfId
        {
            get
            {
                try { return SteamUser.GetSteamID().m_SteamID; }
                catch { return 0UL; }
            }
        }

        public SteamVoiceService(Func<bool> isNetworkAllowed, Func<bool> hasInputFocus, Func<ulong, bool> extraPeerAllowed)
        {
            _isNetworkAllowed = isNetworkAllowed;
            _hasInputFocus = hasInputFocus;
            _extraPeerAllowed = extraPeerAllowed;
            Status = "Voice offline";
        }

        public bool IsMember(ulong steamId)
        {
            if (!InRoom) return false;
            int count = SteamMatchmaking.GetNumLobbyMembers(_lobby);
            for (int i = 0; i < count; i++)
            {
                if (SteamMatchmaking.GetLobbyMemberByIndex(_lobby, i).m_SteamID == steamId) return true;
            }
            return false;
        }

        public bool IsMemberTalking(ulong steamId)
        {
            if (steamId == SelfId) return Transmitting;
            float t;
            return _lastHeard.TryGetValue(steamId, out t) && (Time.realtimeSinceStartup - t < TalkingShowTime);
        }

        public NetMember[] GetMembers()
        {
            if (!InRoom) return new NetMember[0];
            ulong self = SelfId;
            int count = SteamMatchmaking.GetNumLobbyMembers(_lobby);
            NetMember[] arr = new NetMember[count];
            for (int i = 0; i < count; i++)
            {
                CSteamID sid = SteamMatchmaking.GetLobbyMemberByIndex(_lobby, i);
                arr[i] = new NetMember
                {
                    Id = sid.m_SteamID,
                    Name = SteamNetService.SafePersonaName(sid),
                    Self = sid.m_SteamID == self,
                    Talking = IsMemberTalking(sid.m_SteamID)
                };
            }
            return arr;
        }

        private void EnsureCallbacks()
        {
            if (_callbacksInit) return;
            _callbacksInit = true;
            _listResult = CallResult<LobbyMatchList_t>.Create(OnLobbyList);
            _enterResult = CallResult<LobbyEnter_t>.Create(OnLobbyEnter);
            _createResult = CallResult<LobbyCreated_t>.Create(OnLobbyCreated);
        }

        public void JoinRoom(string roomTag, int maxMembers = 25)
        {
            string tag = string.IsNullOrEmpty(roomTag) ? "capi_voice_default" : roomTag.Trim().ToLowerInvariant();
            JoinRoomCustom(DefaultVoiceLobbyKey, tag, maxMembers, DefaultVoiceChannel, DefaultPacketTag);
        }

        public void JoinRoomCustom(string lobbyKey, string lobbyValue, int maxMembers = 25, int voiceChannel = DefaultVoiceChannel, byte packetTag = DefaultPacketTag)
        {
            if (_isNetworkAllowed != null && !_isNetworkAllowed())
            {
                Status = "Disabled in Mod Settings";
                return;
            }
            if (!IsAvailable)
            {
                Status = "Steamworks unavailable";
                return;
            }
            if (InRoom || _busy) return;
            if (string.IsNullOrEmpty(lobbyKey) || string.IsNullOrEmpty(lobbyValue))
            {
                Status = "Invalid voice room filter";
                return;
            }

            EnsureCallbacks();
            _activeLobbyKey = lobbyKey;
            RoomTag = lobbyValue;
            _activeChannel = voiceChannel;
            _activePacketTag = packetTag;
            _maxMembers = Math.Max(2, Math.Min(30, maxMembers));
            _busy = true;
            Status = "Dialing voice...";

            SteamMatchmaking.AddRequestLobbyListStringFilter(_activeLobbyKey, RoomTag, ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
            SteamMatchmaking.AddRequestLobbyListFilterSlotsAvailable(1);
            _listResult.Set(SteamMatchmaking.RequestLobbyList());
        }

        public void LeaveRoom()
        {
            StopMic();
            if (InRoom)
            {
                ulong self = SelfId;
                int count = SteamMatchmaking.GetNumLobbyMembers(_lobby);
                for (int i = 0; i < count; i++)
                {
                    ulong id = SteamMatchmaking.GetLobbyMemberByIndex(_lobby, i).m_SteamID;
                    if (id != self && (_extraPeerAllowed == null || !_extraPeerAllowed(id)))
                    {
                        try { SteamNetworking.CloseP2PSessionWithUser(new CSteamID(id)); } catch { }
                    }
                }
                try { SteamMatchmaking.LeaveLobby(_lobby); } catch { }
            }
            _lobby = CSteamID.Nil;
            _busy = false;
            Transmitting = false;
            Status = "Voice offline";

            foreach (PeerPlayer p in _players.Values) p.Destroy();
            _players.Clear();
            _lastHeard.Clear();
        }

        public void Update()
        {
            if (!InRoom) return;

            bool focusOk = _hasInputFocus == null || _hasInputFocus();
            bool pttHeld = !PushToTalk || (focusOk && Input.GetKey(PushToTalkKey));
            bool send = !SelfMuted && pttHeld;
            ReadMic(send);
            Transmitting = send && HasMicrophone && (Time.realtimeSinceStartup - _lastSent < TalkingShowTime);

            PollPackets();

            if (_players.Count > 0)
            {
                _gone.Clear();
                foreach (ulong id in _players.Keys)
                {
                    if (!IsMember(id)) _gone.Add(id);
                }
                for (int i = 0; i < _gone.Count; i++)
                {
                    ulong id = _gone[i];
                    _players[id].Destroy();
                    _players.Remove(id);
                    _lastHeard.Remove(id);
                }
            }

            foreach (PeerPlayer p in _players.Values) p.Volume = Volume;
        }

        private void StartMic()
        {
            StopMic();
            if (Microphone.devices.Length == 0)
            {
                Status = "Listen-only (no mic)";
                return;
            }
            int minF, maxF;
            Microphone.GetDeviceCaps(null, out minF, out maxF);
            _micFreq = (minF == 0 && maxF == 0) ? 16000 : Mathf.Clamp(16000, minF, maxF);
            _micClip = Microphone.Start(null, true, 1, _micFreq);
            if (_micClip == null)
            {
                Status = "Mic start failed";
                return;
            }
            _micReadPos = 0;
            _resampleStep = (double)_micFreq / SampleRate;
            _resamplePos = 0.0;
            _acc = 0f;
            _accCount = 0;
            _frameFill = 0;
            _encoder.Reset();
            Status = "Voice connected";
        }

        private void StopMic()
        {
            if (_micClip != null)
            {
                try { Microphone.End(null); } catch { }
                _micClip = null;
            }
        }

        private void ReadMic(bool send)
        {
            if (_micClip == null) return;
            int pos = Microphone.GetPosition(null);
            if (pos < 0) return;

            int samples = _micClip.samples;
            int delta = pos - _micReadPos;
            if (delta < 0) delta += samples;
            if (delta == 0) return;

            if (!send)
            {
                _micReadPos = pos;
                _frameFill = 0;
                _acc = 0f;
                _accCount = 0;
                _resamplePos = 0.0;
                return;
            }

            if (_micData.Length != samples) _micData = new float[samples];
            _micClip.GetData(_micData, 0);
            int start = _micReadPos;
            _micReadPos = pos;

            for (int i = 0; i < delta; i++)
            {
                _acc += _micData[(start + i) % samples];
                _accCount++;
                _resamplePos++;
                if (_resamplePos >= _resampleStep)
                {
                    _resamplePos -= _resampleStep;
                    float v = _acc / _accCount;
                    _acc = 0f;
                    _accCount = 0;
                    if (v > 1f) v = 1f;
                    else if (v < -1f) v = -1f;
                    _frame[_frameFill++] = (short)(v * 32767f);
                    if (_frameFill == FrameSamples)
                    {
                        SendFrame();
                        _frameFill = 0;
                    }
                }
            }
        }

        private void SendFrame()
        {
            float now = Time.realtimeSinceStartup;
            if (!PushToTalk)
            {
                double sumSq = 0.0;
                for (int i = 0; i < FrameSamples; i++)
                {
                    double s = _frame[i] / 32768.0;
                    sumSq += s * s;
                }
                float rms = (float)Math.Sqrt(sumSq / FrameSamples);
                if (rms >= GateLevel) _lastLoud = now;
                if (now - _lastLoud > GateHold) return;
            }

            _lastSent = now;
            _sendBuffer[0] = _activePacketTag;
            _sendBuffer[1] = (byte)(_seq & 0xFF);
            _sendBuffer[2] = (byte)(_seq >> 8);
            _seq++;
            _sendBuffer[3] = (byte)(_encoder.Predictor & 0xFF);
            _sendBuffer[4] = (byte)((_encoder.Predictor >> 8) & 0xFF);
            _sendBuffer[5] = (byte)_encoder.Index;
            AdpcmCodec.Encode(_frame, FrameSamples, _sendBuffer, HeaderSize, _encoder);

            ulong self = SelfId;
            int count = SteamMatchmaking.GetNumLobbyMembers(_lobby);
            for (int i = 0; i < count; i++)
            {
                ulong id = SteamMatchmaking.GetLobbyMemberByIndex(_lobby, i).m_SteamID;
                if (id != self)
                {
                    SteamNetworking.SendP2PPacket(new CSteamID(id), _sendBuffer, PacketSize, EP2PSend.k_EP2PSendUnreliableNoDelay, _activeChannel);
                }
            }
        }

        private void PollPackets()
        {
            uint available;
            int guard = 0;
            while (guard++ < 128 && SteamNetworking.IsP2PPacketAvailable(out available, _activeChannel))
            {
                uint read;
                CSteamID sender;
                if (!SteamNetworking.ReadP2PPacket(_recvBuffer, (uint)_recvBuffer.Length, out read, out sender, _activeChannel)) break;
                if (read < HeaderSize + 2 || _recvBuffer[0] != _activePacketTag) continue;

                ulong id = sender.m_SteamID;
                if (!IsMember(id) || !AllowPacket(id)) continue;

                _decoder.Predictor = (short)(_recvBuffer[3] | (_recvBuffer[4] << 8));
                _decoder.Index = Math.Min((int)_recvBuffer[5], 88);
                int bytes = Math.Min((int)read - HeaderSize, _decodeBuffer.Length / 2);
                int decoded = AdpcmCodec.Decode(_recvBuffer, HeaderSize, bytes, _decodeBuffer, _decoder);

                PeerPlayer player;
                if (!_players.TryGetValue(id, out player))
                {
                    player = new PeerPlayer(id, SampleRate) { Volume = Volume };
                    _players[id] = player;
                }
                player.Push(_decodeBuffer, decoded);
                _lastHeard[id] = Time.realtimeSinceStartup;
            }
        }

        private bool AllowPacket(ulong id)
        {
            int sec = (int)Time.realtimeSinceStartup;
            if (sec != _packetSecond)
            {
                _packetSecond = sec;
                _packetCount.Clear();
            }
            int c;
            _packetCount.TryGetValue(id, out c);
            _packetCount[id] = c + 1;
            return c < MaxPacketsPerSecond;
        }

        private void OnLobbyList(LobbyMatchList_t r, bool ioFailure)
        {
            if (!_busy) return;
            if (ioFailure) { _busy = false; Status = "Voice query failed"; return; }

            CSteamID best = CSteamID.Nil;
            int bestCount = -1;
            for (int i = 0; i < r.m_nLobbiesMatching; i++)
            {
                CSteamID id = SteamMatchmaking.GetLobbyByIndex(i);
                int n = SteamMatchmaking.GetNumLobbyMembers(id);
                if (n > bestCount) { best = id; bestCount = n; }
            }

            if (best == CSteamID.Nil)
            {
                _createResult.Set(SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePublic, _maxMembers));
            }
            else if (bestCount >= _maxMembers)
            {
                _busy = false;
                Status = "Voice room full";
            }
            else
            {
                _enterResult.Set(SteamMatchmaking.JoinLobby(best));
            }
        }

        private void OnLobbyCreated(LobbyCreated_t r, bool ioFailure)
        {
            if (!_busy)
            {
                if (r.m_eResult == EResult.k_EResultOK) SteamMatchmaking.LeaveLobby(new CSteamID(r.m_ulSteamIDLobby));
                return;
            }
            if (ioFailure || r.m_eResult != EResult.k_EResultOK) { _busy = false; Status = "Voice create failed"; return; }
            _lobby = new CSteamID(r.m_ulSteamIDLobby);
            SteamMatchmaking.SetLobbyData(_lobby, _activeLobbyKey, RoomTag);
            _busy = false;
            StartMic();
        }

        private void OnLobbyEnter(LobbyEnter_t r, bool ioFailure)
        {
            if (!_busy)
            {
                if (!ioFailure) SteamMatchmaking.LeaveLobby(new CSteamID(r.m_ulSteamIDLobby));
                return;
            }
            if (ioFailure || r.m_EChatRoomEnterResponse != 1) { _busy = false; Status = "Voice join failed"; return; }
            _lobby = new CSteamID(r.m_ulSteamIDLobby);
            _busy = false;
            StartMic();
        }

        public void Dispose()
        {
            LeaveRoom();
        }
    }
}
