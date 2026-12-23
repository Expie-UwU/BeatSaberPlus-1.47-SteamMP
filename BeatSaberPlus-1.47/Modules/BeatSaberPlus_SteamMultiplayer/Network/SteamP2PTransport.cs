using Steamworks;
using System;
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

        private readonly SteamLobbyManager m_LobbyManager;
        private Callback<P2PSessionRequest_t> m_P2PSessionRequest;
        private Callback<P2PSessionConnectFail_t> m_P2PSessionConnectFail;
        private GameObject m_PumpObject;
        private byte[] m_RecvBuffer = new byte[16384];
        private bool m_Registered;

        internal event Action<CSteamID, PacketEnvelope> OnPacketReceived;
        internal event Action<CSteamID, byte[]> OnBinaryPacketReceived;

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
        }

        private void OnP2PSessionRequested(P2PSessionRequest_t p_Request)
        {
            if (m_LobbyManager.IsMember(p_Request.m_steamIDRemote))
            {
                SteamNetworking.AcceptP2PSessionWithUser(p_Request.m_steamIDRemote);
                Logger.Instance?.Info($"[SteamP2PTransport] Accepted P2P session from {p_Request.m_steamIDRemote}");
            }
        }

        public void SendToAll<T>(EPacketType p_Type, T p_Payload, bool p_Reliable = true)
        {
            if (!m_LobbyManager.IsInLobby)
                return;

            var l_Json = PacketEnvelope.Serialize(p_Type, p_Payload);
            var l_Bytes = Encoding.UTF8.GetBytes(l_Json);
            var l_LocalId = SteamUser.GetSteamID();
            var l_SendType = p_Reliable ? EP2PSend.k_EP2PSendReliable : EP2PSend.k_EP2PSendUnreliableNoDelay;

            foreach (var l_Member in m_LobbyManager.GetMembersSnapshot())
            {
                if (l_Member.SteamId == l_LocalId)
                    continue;

                SteamNetworking.SendP2PPacket(l_Member.SteamId, l_Bytes, (uint)l_Bytes.Length, l_SendType, Channel);
            }
        }

        public void SendTo<T>(CSteamID p_Target, EPacketType p_Type, T p_Payload, bool p_Reliable = true)
        {
            if (!m_LobbyManager.IsInLobby || p_Target == CSteamID.Nil)
                return;

            var l_Json = PacketEnvelope.Serialize(p_Type, p_Payload);
            var l_Bytes = Encoding.UTF8.GetBytes(l_Json);
            var l_SendType = p_Reliable ? EP2PSend.k_EP2PSendReliable : EP2PSend.k_EP2PSendUnreliableNoDelay;

            SteamNetworking.SendP2PPacket(p_Target, l_Bytes, (uint)l_Bytes.Length, l_SendType, Channel);
        }

        public void SendBinaryToAll(byte[] p_Data, bool p_Reliable = false)
        {
            if (!m_LobbyManager.IsInLobby || p_Data == null || p_Data.Length == 0)
                return;

            var l_LocalId = SteamUser.GetSteamID();
            var l_SendType = p_Reliable ? EP2PSend.k_EP2PSendReliable : EP2PSend.k_EP2PSendUnreliableNoDelay;

            foreach (var l_Member in m_LobbyManager.GetMembersSnapshot())
            {
                if (l_Member.SteamId == l_LocalId)
                    continue;

                SteamNetworking.SendP2PPacket(l_Member.SteamId, p_Data, (uint)p_Data.Length, l_SendType, BinaryChannel);
            }
        }

        private void Poll()
        {
            try
            {
                if (!EnsureInitialized())
                    return;

                SteamAPI.RunCallbacks();

                while (SteamNetworking.IsP2PPacketAvailable(out uint l_MsgSize, Channel))
                {
                    if (l_MsgSize == 0)
                        break;

                    if (l_MsgSize > m_RecvBuffer.Length)
                        m_RecvBuffer = new byte[l_MsgSize];

                    if (SteamNetworking.ReadP2PPacket(m_RecvBuffer, l_MsgSize, out uint l_ReadSize, out CSteamID l_RemoteId, Channel))
                    {
                        var l_Json = Encoding.UTF8.GetString(m_RecvBuffer, 0, (int)l_ReadSize);
                        var l_Envelope = PacketEnvelope.Deserialize(l_Json);
                        if (l_Envelope != null)
                            OnPacketReceived?.Invoke(l_RemoteId, l_Envelope);
                    }
                }

                while (SteamNetworking.IsP2PPacketAvailable(out uint l_BinSize, BinaryChannel))
                {
                    if (l_BinSize == 0)
                        break;

                    if (l_BinSize > m_RecvBuffer.Length)
                        m_RecvBuffer = new byte[l_BinSize];

                    if (SteamNetworking.ReadP2PPacket(m_RecvBuffer, l_BinSize, out uint l_ReadSize, out CSteamID l_RemoteId, BinaryChannel))
                    {
                        var l_Copy = new byte[l_ReadSize];
                        Buffer.BlockCopy(m_RecvBuffer, 0, l_Copy, 0, (int)l_ReadSize);
                        OnBinaryPacketReceived?.Invoke(l_RemoteId, l_Copy);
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
