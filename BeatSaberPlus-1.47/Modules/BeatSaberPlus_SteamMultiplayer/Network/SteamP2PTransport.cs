using Steamworks;
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.Network
{
    /// <summary>
    /// Handles Steam P2P session acceptance and packet send/receive.
    /// </summary>
    internal class SteamP2PTransport
    {
        private const int Channel = 0;
        private const int BinaryChannel = 1;
        private const uint MaxJsonPacketSize = 262144;
        private const uint MaxBinaryPacketSize = 4096;
        private const int MaxPacketsPerFrame = 128;

        private readonly SteamLobbyManager m_LobbyManager;
        private Callback<P2PSessionRequest_t> m_P2PSessionRequest;
        private Callback<P2PSessionConnectFail_t> m_P2PSessionConnectFail;
        private GameObject m_PumpObject;
        private byte[] m_RecvBuffer = new byte[16384];
        private byte[] m_BinaryRecvBuffer = new byte[256];
        private readonly List<CSteamID> m_PeerScratch = new List<CSteamID>(16);
        private bool m_Registered;

        internal event Action<CSteamID, PacketEnvelope> OnPacketReceived;
        internal event Action<CSteamID, byte[], int> OnBinaryPacketReceived;

        private class SteamPump : MonoBehaviour
        {
            internal Action OnUpdate;
            private void Update() => OnUpdate?.Invoke();
        }

        public SteamP2PTransport(SteamLobbyManager p_LobbyManager)
        {
            m_LobbyManager = p_LobbyManager;
        }

        public void Initialize()
        {
            if (m_PumpObject == null)
            {
                m_PumpObject = new GameObject("BSPlus_SteamMultiplayer_Pump");
                GameObject.DontDestroyOnLoad(m_PumpObject);
                var l_Pump = m_PumpObject.AddComponent<SteamPump>();
                l_Pump.OnUpdate = Poll;
            }

            EnsureInitialized();
        }

        public bool EnsureInitialized()
        {
            if (m_Registered)
                return true;

            try
            {
                if (!SteamAPI.IsSteamRunning())
                    return false;

                try { SteamUser.GetSteamID(); }
                catch (InvalidOperationException)
                {
                    if (!SteamAPI.Init())
                        return false;
                }

                SteamNetworking.AllowP2PPacketRelay(true);
                m_P2PSessionRequest = Callback<P2PSessionRequest_t>.Create(OnP2PSessionRequested);
                m_P2PSessionConnectFail = Callback<P2PSessionConnectFail_t>.Create(OnP2PSessionConnectFail);
                m_Registered = true;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void Shutdown()
        {
            if (m_PumpObject != null)
            {
                GameObject.Destroy(m_PumpObject);
                m_PumpObject = null;
            }

            m_P2PSessionRequest?.Dispose();
            m_P2PSessionRequest = null;
            m_P2PSessionConnectFail?.Dispose();
            m_P2PSessionConnectFail = null;
            m_Registered = false;
        }

        private void OnP2PSessionConnectFail(P2PSessionConnectFail_t p_Callback)
        {
            Logger.Instance?.Warning($"[SteamP2PTransport] P2P session connect failed for {p_Callback.m_steamIDRemote}: {(EP2PSessionError)p_Callback.m_eP2PSessionError}");
            if (SteamAPI.IsSteamRunning())
                SteamNetworking.CloseP2PSessionWithUser(p_Callback.m_steamIDRemote);
        }

        private void OnP2PSessionRequested(P2PSessionRequest_t p_Request)
        {
            bool l_Allowed = m_LobbyManager.IsMember(p_Request.m_steamIDRemote);

            // Fallback check directly against SteamMatchmaking to avoid join race before LobbyChatUpdate populates m_Members
            if (!l_Allowed && m_LobbyManager.IsInLobby && SteamAPI.IsSteamRunning())
            {
                var l_LobbyId = m_LobbyManager.LobbyId;
                int l_Count = SteamMatchmaking.GetNumLobbyMembers(l_LobbyId);
                for (int l_I = 0; l_I < l_Count; ++l_I)
                {
                    if (SteamMatchmaking.GetLobbyMemberByIndex(l_LobbyId, l_I) == p_Request.m_steamIDRemote)
                    {
                        l_Allowed = true;
                        break;
                    }
                }
            }

            if (l_Allowed)
            {
                SteamNetworking.AcceptP2PSessionWithUser(p_Request.m_steamIDRemote);
                Logger.Instance?.Info($"[SteamP2PTransport] Accepted P2P session from {p_Request.m_steamIDRemote}");
            }
        }

        public void SendToAll<T>(EPacketType p_Type, T p_Payload, bool p_Reliable = true)
        {
            if (!m_LobbyManager.IsInLobby || !SteamAPI.IsSteamRunning())
                return;

            var l_Json = PacketEnvelope.Serialize(p_Type, p_Payload);
            var l_Bytes = Encoding.UTF8.GetBytes(l_Json);
            var l_SendType = p_Reliable ? EP2PSend.k_EP2PSendReliable : EP2PSend.k_EP2PSendUnreliableNoDelay;

            m_LobbyManager.CopyPeerSteamIds(m_PeerScratch);
            for (int l_I = 0; l_I < m_PeerScratch.Count; ++l_I)
                SteamNetworking.SendP2PPacket(m_PeerScratch[l_I], l_Bytes, (uint)l_Bytes.Length, l_SendType, Channel);
        }

        public void SendTo<T>(CSteamID p_Target, EPacketType p_Type, T p_Payload, bool p_Reliable = true)
        {
            if (!m_LobbyManager.IsInLobby || p_Target == CSteamID.Nil || !SteamAPI.IsSteamRunning())
                return;

            var l_Json = PacketEnvelope.Serialize(p_Type, p_Payload);
            var l_Bytes = Encoding.UTF8.GetBytes(l_Json);
            var l_SendType = p_Reliable ? EP2PSend.k_EP2PSendReliable : EP2PSend.k_EP2PSendUnreliableNoDelay;

            SteamNetworking.SendP2PPacket(p_Target, l_Bytes, (uint)l_Bytes.Length, l_SendType, Channel);
        }

        public void SendBinaryToAll(byte[] p_Data, bool p_Reliable = false)
        {
            if (p_Data == null || p_Data.Length == 0)
                return;

            SendBinaryToAll(p_Data, p_Data.Length, p_Reliable);
        }

        public void SendBinaryToAll(byte[] p_Data, int p_Length, bool p_Reliable = false)
        {
            if (!m_LobbyManager.IsInLobby || !SteamAPI.IsSteamRunning() || p_Data == null || p_Length <= 0 || p_Length > p_Data.Length)
                return;

            var l_SendType = p_Reliable ? EP2PSend.k_EP2PSendReliable : EP2PSend.k_EP2PSendUnreliableNoDelay;

            m_LobbyManager.CopyPeerSteamIds(m_PeerScratch);
            for (int l_I = 0; l_I < m_PeerScratch.Count; ++l_I)
                SteamNetworking.SendP2PPacket(m_PeerScratch[l_I], p_Data, (uint)p_Length, l_SendType, BinaryChannel);
        }

        public void SendBinaryTo(CSteamID p_Target, byte[] p_Data, int p_Length, bool p_Reliable = false)
        {
            if (!m_LobbyManager.IsInLobby || !SteamAPI.IsSteamRunning() || p_Target == CSteamID.Nil || p_Data == null || p_Length <= 0 || p_Length > p_Data.Length)
                return;

            var l_SendType = p_Reliable ? EP2PSend.k_EP2PSendReliable : EP2PSend.k_EP2PSendUnreliableNoDelay;
            SteamNetworking.SendP2PPacket(p_Target, p_Data, (uint)p_Length, l_SendType, BinaryChannel);
        }

        private void Poll()
        {
            try
            {
                if (!EnsureInitialized())
                    return;

                SteamAPI.RunCallbacks();

                int l_JsonRead = 0;
                while (l_JsonRead < MaxPacketsPerFrame && SteamNetworking.IsP2PPacketAvailable(out uint l_MsgSize, Channel))
                {
                    if (l_MsgSize == 0)
                    {
                        if (!SteamNetworking.ReadP2PPacket(m_RecvBuffer, (uint)m_RecvBuffer.Length, out _, out _, Channel))
                            break;
                        ++l_JsonRead;
                        continue;
                    }

                    if (l_MsgSize > MaxJsonPacketSize)
                    {
                        if (!SteamNetworking.ReadP2PPacket(m_RecvBuffer, (uint)m_RecvBuffer.Length, out _, out CSteamID l_DropId, Channel))
                            break;
                        Logger.Instance?.Warning($"[SteamP2PTransport.Poll] Dropped oversized channel 0 packet ({l_MsgSize} bytes) from {l_DropId}");
                        ++l_JsonRead;
                        continue;
                    }

                    if (l_MsgSize > m_RecvBuffer.Length)
                        m_RecvBuffer = new byte[l_MsgSize];

                    if (SteamNetworking.ReadP2PPacket(m_RecvBuffer, l_MsgSize, out uint l_ReadSize, out CSteamID l_RemoteId, Channel))
                    {
                        ++l_JsonRead;
                        try
                        {
                            var l_Json = Encoding.UTF8.GetString(m_RecvBuffer, 0, (int)l_ReadSize);
                            var l_Envelope = PacketEnvelope.Deserialize(l_Json);
                            if (l_Envelope != null)
                                OnPacketReceived?.Invoke(l_RemoteId, l_Envelope);
                        }
                        catch (Exception l_PktEx)
                        {
                            Logger.Instance?.Warning($"[SteamP2PTransport.Poll] Channel 0 packet error from {l_RemoteId}: {l_PktEx.Message}");
                        }
                    }
                    else
                    {
                        break;
                    }
                }

                int l_BinRead = 0;
                while (l_BinRead < MaxPacketsPerFrame && SteamNetworking.IsP2PPacketAvailable(out uint l_BinSize, BinaryChannel))
                {
                    if (l_BinSize == 0)
                    {
                        if (!SteamNetworking.ReadP2PPacket(m_BinaryRecvBuffer, (uint)m_BinaryRecvBuffer.Length, out _, out _, BinaryChannel))
                            break;
                        ++l_BinRead;
                        continue;
                    }

                    if (l_BinSize > MaxBinaryPacketSize)
                    {
                        if (!SteamNetworking.ReadP2PPacket(m_BinaryRecvBuffer, (uint)m_BinaryRecvBuffer.Length, out _, out CSteamID l_DropId, BinaryChannel))
                            break;
                        Logger.Instance?.Warning($"[SteamP2PTransport.Poll] Dropped oversized channel 1 packet ({l_BinSize} bytes) from {l_DropId}");
                        ++l_BinRead;
                        continue;
                    }

                    if (l_BinSize > m_BinaryRecvBuffer.Length)
                        m_BinaryRecvBuffer = new byte[l_BinSize];

                    if (SteamNetworking.ReadP2PPacket(m_BinaryRecvBuffer, l_BinSize, out uint l_ReadSize, out CSteamID l_RemoteId, BinaryChannel))
                    {
                        ++l_BinRead;
                        try
                        {
                            OnBinaryPacketReceived?.Invoke(l_RemoteId, m_BinaryRecvBuffer, (int)l_ReadSize);
                        }
                        catch (Exception l_BinEx)
                        {
                            Logger.Instance?.Warning($"[SteamP2PTransport.Poll] Channel 1 binary packet error from {l_RemoteId}: {l_BinEx.Message}");
                        }
                    }
                    else
                    {
                        break;
                    }
                }

                m_LobbyManager?.TickCountdown();
            }
            catch (Exception l_Ex)
            {
                Logger.Instance?.Error("[SteamP2PTransport.Poll] Error:");
                Logger.Instance?.Error(l_Ex);
            }
        }
    }
}
