namespace ChatPlexMod_SteamMultiplayer.UI
{
    /// <summary>
    /// Shared formatting helpers for grades, ping colors, difficulty badges, status tags, and match result rows.
    /// </summary>
    internal static class ScoreFormatHelper
    {
        internal static string EscapeTMP(string p_Text)
        {
            if (string.IsNullOrEmpty(p_Text))
                return string.Empty;

            return Toolkit.UIStyles.EscapeTMP(p_Text);
        }

        internal static string GetDiffColor(int p_Diff)
        {
            switch ((BeatmapDifficulty)p_Diff)
            {
                case BeatmapDifficulty.Easy:       return "#3CB371";
                case BeatmapDifficulty.Normal:     return "#59B0F4";
                case BeatmapDifficulty.Hard:       return "#FF9800";
                case BeatmapDifficulty.Expert:     return "#FF4455";
                case BeatmapDifficulty.ExpertPlus: return "#B565FF";
                default:                           return "#FFFFFF";
            }
        }

        internal static string GetShortDiffCode(int p_Diff)
        {
            switch ((BeatmapDifficulty)p_Diff)
            {
                case BeatmapDifficulty.Easy:       return "E";
                case BeatmapDifficulty.Normal:     return "N";
                case BeatmapDifficulty.Hard:       return "H";
                case BeatmapDifficulty.Expert:     return "Ex";
                case BeatmapDifficulty.ExpertPlus: return "Ex+";
                default:                           return "?";
            }
        }

        internal static string FormatDiffBadge(int p_Diff)
            => $"<color={GetDiffColor(p_Diff)}>[{GetShortDiffCode(p_Diff)}]</color>";

        internal static string GetRankLabel(float p_Acc)
        {
            if (p_Acc >= 90f) return "SS";
            if (p_Acc >= 80f) return "S";
            if (p_Acc >= 65f) return "A";
            if (p_Acc >= 50f) return "B";
            if (p_Acc >= 35f) return "C";
            if (p_Acc >= 20f) return "D";
            return "E";
        }

        internal static string GetRankColor(int p_ZeroBasedIndex)
        {
            switch (p_ZeroBasedIndex)
            {
                case 0: return "#FFD700";
                case 1: return "#E0E0E0";
                case 2: return "#CD7F32";
                default: return "#AAAAAA";
            }
        }

        internal static string FormatPing(int p_PingMs)
        {
            if (p_PingMs < 0)
                return string.Empty;

            string l_Color = p_PingMs < 80 ? "#55FF55" : (p_PingMs < 150 ? "#FFCC44" : "#FF5555");
            return $"<color={l_Color}>{p_PingMs}ms</color>";
        }

        internal static string GetStatusTag(bool p_IsPaused, bool p_Quit, bool p_Failed, bool p_Finished, bool p_UseDoneForFinished = false)
        {
            if (p_Quit)
                return "<color=#FF8844>[QUIT]</color>";
            if (p_Failed)
                return "<color=#FF5555>[FAIL]</color>";
            if (p_Finished)
                return p_UseDoneForFinished ? "<color=#55FF55>[DONE]</color>" : "<color=#55FF55>[CLEAR]</color>";
            if (p_IsPaused)
                return "<color=#FFCC33>[PAUSED]</color>";
            return "<color=#55CCFF>[LIVE]</color>";
        }

        internal static string FormatComboTag(bool p_Failed, bool p_Quit, bool p_FullCombo, int p_Misses)
        {
            if (p_Failed || p_Quit)
                return string.Empty;
            return p_FullCombo ? " <color=#55FF55>FC</color>" : $" <color=#FFAA55>{p_Misses} {SMLoc.Pick("miss", "пром.")}</color>";
        }

        internal static string FormatScoreDelta(int p_ZeroBasedIndex, int p_TopScore, int p_Score)
        {
            if (p_ZeroBasedIndex > 0 && p_TopScore > p_Score)
                return $" <color=#FF9966>(-{p_TopScore - p_Score:N0})</color>";
            return string.Empty;
        }

        internal static string FormatResultLine(
            int p_Index,
            string p_Name,
            float p_Accuracy,
            int p_Score,
            int p_TopScore,
            int p_Combo,
            int p_Misses,
            bool p_FullCombo,
            bool p_IsPaused,
            bool p_Quit,
            bool p_Failed,
            bool p_Finished)
        {
            string l_Grade = GetRankLabel(p_Accuracy);
            string l_RankColor = GetRankColor(p_Index);
            string l_Prefix = $"#{p_Index + 1}";
            string l_Delta = FormatScoreDelta(p_Index, p_TopScore, p_Score);
            string l_ComboTag = FormatComboTag(p_Failed, p_Quit, p_FullCombo, p_Misses);
            string l_State = GetStatusTag(p_IsPaused, p_Quit, p_Failed, p_Finished, false);
            string l_SafeName = EscapeTMP(p_Name);
            return $"<color={l_RankColor}>{l_Prefix}</color> <b>{l_SafeName}</b> [{l_Grade}] {p_Accuracy:F1}%  {p_Score:N0}{l_Delta} ({p_Combo}x){l_ComboTag} {l_State}";
        }
    }
}
