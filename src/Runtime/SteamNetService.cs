using System;
using System.Collections.Generic;
using System.Text;
using MSCLoader;
using Steamworks;

namespace ComputerAPI
{
    /// <summary>
    /// Zero-server Steamworks Lobby &amp; P2P data transport for ComputerAPI OSes.
    /// Uses distinct key 'capi_room' and P2P channel 10 so it never conflicts with other mods.
    /// </summary>
    internal sealed class SteamNetService : IVirtualNet, IDisposable
    {
        public const int DefaultDataChannel = 10;
        private const string DefaultLobbyKey = "capi_room";
        private const int MaxPacketSize = 4096;
        private const int MaxQueue = 256;

        private readonly Func<bool> _isNetworkAllowed;
        private readonly Func<ulong, bool> _extraPeerAllowed;

        private CSteamID _lobby = CSteamID.Nil;
        private bool _callbacksInit;
        private bool _busy;
        private int _maxMembers = 50;
        private string _activeLobbyKey = DefaultLobbyKey;
        private int _activeDataChannel = DefaultDataChannel;

        private Callback<LobbyChatMsg_t> _chatMsgCb;
        private Callback<P2PSessionRequest_t> _p2pReqCb;
        private CallResult<LobbyMatchList_t> _listResult;
        private CallResult<LobbyEnter_t> _enterResult;
        private CallResult<LobbyCreated_t> _createResult;

        private readonly byte[] _recvBuffer = new byte[MaxPacketSize];
        private readonly byte[] _chatBuffer = new byte[MaxPacketSize];
        private readonly Queue<NetTextMessage> _textQueue = new Queue<NetTextMessage>();
        private readonly Queue<NetPacket> _packetQueue = new Queue<NetPacket>();

        public string RoomTag { get; private set; }
        public string Status { get; private set; }

        public bool IsAvailable
        {
            get
            {
                try
                {
                    return SteamUser.GetSteamID().IsValid();
                }
                catch
                {
                    return false;
                }
            }
        }

        public ulong SelfId
        {
            get
            {
                try { return SteamUser.GetSteamID().m_SteamID; }
                catch { return 0UL; }
            }
        }

        public string SelfName
        {
            get
            {
                try { return SteamFriends.GetPersonaName(); }
                catch { return "Player"; }
            }
        }

        public bool InLobby => _lobby != CSteamID.Nil && _lobby.IsValid();
        public bool IsConnecting => _busy;
        public int MemberCount => InLobby ? SteamMatchmaking.GetNumLobbyMembers(_lobby) : 0;

        public SteamNetService(Func<bool> isNetworkAllowed, Func<ulong, bool> extraPeerAllowed)
        {
            _isNetworkAllowed = isNetworkAllowed;
            _extraPeerAllowed = extraPeerAllowed;
            Status = "Offline";
        }

        public bool IsMember(ulong steamId)
        {
            if (!InLobby) return false;
            int count = SteamMatchmaking.GetNumLobbyMembers(_lobby);
            for (int i = 0; i < count; i++)
            {
                if (SteamMatchmaking.GetLobbyMemberByIndex(_lobby, i).m_SteamID == steamId) return true;
            }
            return false;
        }

        private void EnsureCallbacks()
        {
            if (_callbacksInit) return;
            _callbacksInit = true;
            _chatMsgCb = Callback<LobbyChatMsg_t>.Create(OnLobbyChatMsg);
            _p2pReqCb = Callback<P2PSessionRequest_t>.Create(OnP2PRequest);
            _listResult = CallResult<LobbyMatchList_t>.Create(OnLobbyList);
            _enterResult = CallResult<LobbyEnter_t>.Create(OnLobbyEnter);
            _createResult = CallResult<LobbyCreated_t>.Create(OnLobbyCreated);
        }

        public void JoinLobby(string roomTag, int maxMembers = 50)
        {
            string tag = string.IsNullOrEmpty(roomTag) ? "capi_default" : roomTag.Trim().ToLowerInvariant();
            JoinLobbyCustom(DefaultLobbyKey, tag, maxMembers, DefaultDataChannel);
        }

        public void JoinLobbyCustom(string lobbyKey, string lobbyValue, int maxMembers = 50, int dataChannel = DefaultDataChannel)
        {
            if (_isNetworkAllowed != null && !_isNetworkAllowed())
            {
                Status = "Disabled in Mod Settings (Allow OS network access)";
                return;
            }
            if (!IsAvailable)
            {
                Status = "Steamworks unavailable";
                return;
            }
            if (InLobby || _busy) return;
            if (string.IsNullOrEmpty(lobbyKey) || string.IsNullOrEmpty(lobbyValue))
            {
                Status = "Invalid lobby filter";
                return;
            }

            EnsureCallbacks();
            _activeLobbyKey = lobbyKey;
            RoomTag = lobbyValue;
            _activeDataChannel = dataChannel;
            _maxMembers = Math.Max(2, Math.Min(250, maxMembers));
            _busy = true;
            Status = "Searching lobby...";

            SteamMatchmaking.AddRequestLobbyListStringFilter(_activeLobbyKey, RoomTag, ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
            SteamMatchmaking.AddRequestLobbyListFilterSlotsAvailable(1);
            _listResult.Set(SteamMatchmaking.RequestLobbyList());
        }

        public void LeaveLobby()
        {
            if (InLobby)
            {
                int count = SteamMatchmaking.GetNumLobbyMembers(_lobby);
                ulong self = SelfId;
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
            Status = "Offline";
            _textQueue.Clear();
            _packetQueue.Clear();
        }

        public NetMember[] GetMembers()
        {
            if (!InLobby) return new NetMember[0];
            ulong self = SelfId;
            int count = SteamMatchmaking.GetNumLobbyMembers(_lobby);
            NetMember[] arr = new NetMember[count];
            for (int i = 0; i < count; i++)
            {
                CSteamID sid = SteamMatchmaking.GetLobbyMemberByIndex(_lobby, i);
                arr[i] = new NetMember
                {
                    Id = sid.m_SteamID,
                    Name = SafePersonaName(sid),
                    Self = sid.m_SteamID == self
                };
            }
            return arr;
        }

        public bool SendText(string text)
        {
            if (!InLobby || string.IsNullOrEmpty(text)) return false;
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            if (bytes.Length > 2048) return false;
            return SteamMatchmaking.SendLobbyChatMsg(_lobby, bytes, bytes.Length);
        }

        public bool SendPacket(ulong targetSteamId, byte[] data, int length, bool reliable, int channel = DefaultDataChannel)
        {
            if (!InLobby || data == null || length <= 0 || length > MaxPacketSize) return false;
            EP2PSend mode = reliable ? EP2PSend.k_EP2PSendReliable : EP2PSend.k_EP2PSendUnreliableNoDelay;
            return SteamNetworking.SendP2PPacket(new CSteamID(targetSteamId), data, (uint)length, mode, channel);
        }

        public void BroadcastPacket(byte[] data, int length, bool reliable, int channel = DefaultDataChannel)
        {
            if (!InLobby || data == null || length <= 0 || length > MaxPacketSize) return;
            ulong self = SelfId;
            int count = SteamMatchmaking.GetNumLobbyMembers(_lobby);
            for (int i = 0; i < count; i++)
            {
                ulong id = SteamMatchmaking.GetLobbyMemberByIndex(_lobby, i).m_SteamID;
                if (id != self) SendPacket(id, data, length, reliable, channel);
            }
        }

        public NetTextMessage ReadTextMessage()
        {
            return _textQueue.Count > 0 ? _textQueue.Dequeue() : null;
        }

        public NetPacket ReadPacket()
        {
            return _packetQueue.Count > 0 ? _packetQueue.Dequeue() : null;
        }

        public void Poll()
        {
            if (!InLobby || _activeDataChannel < 0) return;
            uint available;
            int guard = 0;
            while (guard++ < 128 && SteamNetworking.IsP2PPacketAvailable(out available, _activeDataChannel))
            {
                uint read;
                CSteamID sender;
                if (!SteamNetworking.ReadP2PPacket(_recvBuffer, (uint)_recvBuffer.Length, out read, out sender, _activeDataChannel))
                {
                    break;
                }
                if (read == 0 || !IsMember(sender.m_SteamID)) continue;
                byte[] copy = new byte[read];
                Buffer.BlockCopy(_recvBuffer, 0, copy, 0, (int)read);
                if (_packetQueue.Count >= MaxQueue) _packetQueue.Dequeue();
                _packetQueue.Enqueue(new NetPacket
                {
                    SenderId = sender.m_SteamID,
                    Channel = _activeDataChannel,
                    Data = copy
                });
            }
        }

        private void OnP2PRequest(P2PSessionRequest_t req)
        {
            ulong remote = req.m_steamIDRemote.m_SteamID;
            if (IsMember(remote) || (_extraPeerAllowed != null && _extraPeerAllowed(remote)))
            {
                SteamNetworking.AcceptP2PSessionWithUser(req.m_steamIDRemote);
            }
        }

        private void OnLobbyList(LobbyMatchList_t r, bool ioFailure)
        {
            if (!_busy) return;
            if (ioFailure)
            {
                _busy = false;
                Status = "Failed to query lobbies";
                return;
            }

            CSteamID best = CSteamID.Nil;
            int bestCount = -1;
            for (int i = 0; i < r.m_nLobbiesMatching; i++)
            {
                CSteamID id = SteamMatchmaking.GetLobbyByIndex(i);
                int n = SteamMatchmaking.GetNumLobbyMembers(id);
                if (n > bestCount)
                {
                    best = id;
                    bestCount = n;
                }
            }

            if (best == CSteamID.Nil)
            {
                Status = "Creating lobby...";
                _createResult.Set(SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePublic, _maxMembers));
            }
            else
            {
                Status = "Joining lobby...";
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
            if (ioFailure || r.m_eResult != EResult.k_EResultOK)
            {
                _busy = false;
                Status = "Lobby create failed";
                return;
            }
            _lobby = new CSteamID(r.m_ulSteamIDLobby);
            SteamMatchmaking.SetLobbyData(_lobby, _activeLobbyKey, RoomTag);
            _busy = false;
            Status = "Online (" + MemberCount + ")";
            ModConsole.Print("[ComputerAPI] Joined Steam lobby '" + RoomTag + "'.");
        }

        private void OnLobbyEnter(LobbyEnter_t r, bool ioFailure)
        {
            if (!_busy)
            {
                if (!ioFailure) SteamMatchmaking.LeaveLobby(new CSteamID(r.m_ulSteamIDLobby));
                return;
            }
            if (ioFailure || r.m_EChatRoomEnterResponse != 1)
            {
                _busy = false;
                Status = "Lobby join failed";
                return;
            }
            _lobby = new CSteamID(r.m_ulSteamIDLobby);
            _busy = false;
            Status = "Online (" + MemberCount + ")";
            ModConsole.Print("[ComputerAPI] Entered Steam lobby '" + RoomTag + "' (" + MemberCount + " users).");
        }

        private void OnLobbyChatMsg(LobbyChatMsg_t msg)
        {
            if (!InLobby || msg.m_ulSteamIDLobby != _lobby.m_SteamID) return;
            CSteamID sender;
            EChatEntryType entryType;
            int len = SteamMatchmaking.GetLobbyChatEntry(_lobby, (int)msg.m_iChatID, out sender, _chatBuffer, _chatBuffer.Length, out entryType);
            if (len <= 0) return;

            string text = Encoding.UTF8.GetString(_chatBuffer, 0, len);
            if (_textQueue.Count >= MaxQueue) _textQueue.Dequeue();
            _textQueue.Enqueue(new NetTextMessage
            {
                SenderId = sender.m_SteamID,
                SenderName = SafePersonaName(sender),
                Text = text,
                Timestamp = DateTime.Now
            });
        }

        internal static string SafePersonaName(CSteamID sid)
        {
            try { return SteamFriends.GetFriendPersonaName(sid); }
            catch { return sid.m_SteamID.ToString(); }
        }

        public void Dispose()
        {
            LeaveLobby();
        }
    }
}
