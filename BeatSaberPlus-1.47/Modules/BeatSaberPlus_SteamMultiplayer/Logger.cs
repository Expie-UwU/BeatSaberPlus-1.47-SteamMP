using System;

namespace ChatPlexMod_SteamMultiplayer
{
    /// <summary>
    /// Standalone logger wrapper backed by BSIPA's IPA.Logging.Logger.
    /// </summary>
    internal sealed class ModLogger
    {
        private readonly IPA.Logging.Logger m_Inner;

        internal ModLogger(IPA.Logging.Logger p_Logger)
        {
            m_Inner = p_Logger;
        }

        internal void Debug(string p_Message) => m_Inner?.Debug(p_Message);
        internal void Debug(Exception p_Ex) => m_Inner?.Debug(p_Ex);
        internal void Info(string p_Message) => m_Inner?.Info(p_Message);
        internal void Info(Exception p_Ex) => m_Inner?.Info(p_Ex);
        internal void Warning(string p_Message) => m_Inner?.Warn(p_Message);
        internal void Warning(Exception p_Ex) => m_Inner?.Warn(p_Ex);
        internal void Error(string p_Message) => m_Inner?.Error(p_Message);
        internal void Error(Exception p_Ex) => m_Inner?.Error(p_Ex);
        internal void Critical(string p_Message) => m_Inner?.Critical(p_Message);
        internal void Critical(Exception p_Ex) => m_Inner?.Critical(p_Ex);
    }

    /// <summary>
    /// Module logger holder.
    /// </summary>
    internal static class Logger
    {
        internal static ModLogger Instance;
    }
}
