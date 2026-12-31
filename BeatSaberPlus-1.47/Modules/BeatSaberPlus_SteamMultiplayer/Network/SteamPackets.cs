using BeatSaber.BeatAvatarSDK;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace ChatPlexMod_SteamMultiplayer.Network
{
    internal enum ESoundCue
    {
        PlayerJoined,
        PlayerLeft,
        ReadyChanged,
        StartRequest,
        ChatMessage,
        CountdownTick,
        CountdownGo,
        CountdownCancel
    }

    internal enum EPacketType
    {
        ReadyState = 1,
        SongSelect = 2,
        StartSong = 3,
        ScoreUpdate = 4,
        SongFinished = 5,
        AvatarPose = 6,
        AvatarSkin = 7,
        Ping = 8,
        Countdown = 9,
        MapLoaded = 10,
        LaunchGo = 11,
        StartRequest = 12,
        PlayerPause = 13,
        ChatMessage = 14,
        KickPlayer = 15,
        SceneReady = 16,
        AudioStartGo = 17,
        SpectateSyncRequest = 18,
        SpectateSyncResponse = 19,
        SessionStandings = 20
    }

    internal class PingPacket
    {
        public long SentUtcMs { get; set; }
        public bool IsPong { get; set; }
    }

    internal class PlayerPausePacket
    {
        public bool Paused { get; set; }
    }

    internal class ChatMessagePacket
    {
        public string SenderName { get; set; }
        public string Text { get; set; }
    }

    internal class KickPlayerPacket
    {
        public string Reason { get; set; }
    }

    internal class StartRequestPacket
    {
        public string SenderName { get; set; }
        public string LevelId { get; set; }
        public string SongName { get; set; }
    }

    internal class SceneReadyPacket
    {
        public long MatchId { get; set; }
    }

    internal class AudioStartGoPacket
    {
        public long MatchId { get; set; }
        public int DelayMs { get; set; }
    }

    internal class SpectateSyncRequestPacket
    {
        public ulong PreferredTargetSteamId { get; set; }
    }

    internal class SpectateSyncResponsePacket
    {
        public bool Accepted { get; set; }
        public string RejectReason { get; set; }
        public string LevelId { get; set; }
        public string SongName { get; set; }
        public string CharacteristicSerializedName { get; set; }
        public int Difficulty { get; set; }
        public bool FreeDifficulty { get; set; }
        public bool FreeModifiers { get; set; }
        public RoomModifiers Modifiers { get; set; }
        public float CurrentSongTime { get; set; }
        public float SongLength { get; set; }
        public float SongSpeedMul { get; set; } = 1.0f;
        public ulong TargetSteamId { get; set; }
        public long MatchId { get; set; }
    }

    internal class SessionPlayerStats
    {
        public ulong SteamId { get; set; }
        public string Name { get; set; }
        public int Points { get; set; }
        public int Wins { get; set; }
        public int MatchesPlayed { get; set; }
        public long TotalScore { get; set; }
        public float AvgAccuracy { get; set; }
        public float AccuracySum { get; set; }
        public int BestCombo { get; set; }
        public int FullCombos { get; set; }

        public SessionPlayerStats Clone() => new SessionPlayerStats
        {
            SteamId = SteamId,
            Name = Name,
            Points = Points,
            Wins = Wins,
            MatchesPlayed = MatchesPlayed,
            TotalScore = TotalScore,
            AvgAccuracy = AvgAccuracy,
            AccuracySum = AccuracySum,
            BestCombo = BestCombo,
            FullCombos = FullCombos
        };
    }

    internal class SessionStandingsPacket
    {
        public long LastAwardedMatchId { get; set; }
        public List<SessionPlayerStats> Standings { get; set; }
    }

    internal class PacketEnvelope
    {
        public EPacketType Type { get; set; }
        public string Payload { get; set; }

        public static string Serialize<T>(EPacketType p_Type, T p_Payload)
            => JsonConvert.SerializeObject(new PacketEnvelope
            {
                Type = p_Type,
                Payload = JsonConvert.SerializeObject(p_Payload)
            });

        public static PacketEnvelope Deserialize(string p_Json)
            => JsonConvert.DeserializeObject<PacketEnvelope>(p_Json);
    }

    internal class RoomModifiers
    {
        public bool NoFail { get; set; }
        public bool InstaFail { get; set; }
        public bool BatteryLives { get; set; }
        public bool NoBombs { get; set; }
        public bool NoObstacles { get; set; }
        public bool NoArrows { get; set; }
        public bool GhostNotes { get; set; }
        public bool DisappearingArrows { get; set; }
        public bool SmallCubes { get; set; }
        public bool StrictAngles { get; set; }
        public bool ProMode { get; set; }
        public bool ZenMode { get; set; }
        public int SongSpeed { get; set; } // 0 = Normal, 1 = Faster, 2 = Slower, 3 = SuperFast

        public RoomModifiers Clone() => new RoomModifiers
        {
            NoFail = NoFail,
            InstaFail = InstaFail,
            BatteryLives = BatteryLives,
            NoBombs = NoBombs,
            NoObstacles = NoObstacles,
            NoArrows = NoArrows,
            GhostNotes = GhostNotes,
            DisappearingArrows = DisappearingArrows,
            SmallCubes = SmallCubes,
            StrictAngles = StrictAngles,
            ProMode = ProMode,
            ZenMode = ZenMode,
            SongSpeed = SongSpeed
        };

        public static RoomModifiers FromGameplayModifiers(GameplayModifiers p_Mods)
        {
            if (p_Mods == null)
                return new RoomModifiers();

            int l_Speed = 0;
            if (p_Mods.songSpeed == GameplayModifiers.SongSpeed.Faster) l_Speed = 1;
            else if (p_Mods.songSpeed == GameplayModifiers.SongSpeed.Slower) l_Speed = 2;
            else if (p_Mods.songSpeed == GameplayModifiers.SongSpeed.SuperFast) l_Speed = 3;

            bool l_Battery = p_Mods.energyType == GameplayModifiers.EnergyType.Battery;
            return new RoomModifiers
            {
                NoFail = p_Mods.noFailOn0Energy && !p_Mods.instaFail && !l_Battery,
                InstaFail = p_Mods.instaFail,
                BatteryLives = l_Battery,
                NoBombs = p_Mods.noBombs,
                NoObstacles = p_Mods.enabledObstacleType == GameplayModifiers.EnabledObstacleType.NoObstacles,
                NoArrows = p_Mods.noArrows,
                GhostNotes = p_Mods.ghostNotes,
                DisappearingArrows = p_Mods.disappearingArrows,
                SmallCubes = p_Mods.smallCubes,
                StrictAngles = p_Mods.strictAngles,
                ProMode = p_Mods.proMode,
                ZenMode = p_Mods.zenMode,
                SongSpeed = l_Speed
            };
        }

        public float GetSongSpeedMultiplier()
        {
            switch (SongSpeed)
            {
                case 1: return 1.2f;
                case 2: return 0.85f;
                case 3: return 1.5f;
                default: return 1.0f;
            }
        }

        public string SpeedLabel => SongSpeed == 1 ? "Faster" : (SongSpeed == 2 ? "Slower" : (SongSpeed == 3 ? "SuperFast" : "Normal"));

        public int GetTotalScorePercent()
        {
            if (ZenMode)
                return 0;

            float l_Mult = 1.0f;
            if (NoBombs)            l_Mult -= 0.10f;
            if (NoObstacles)        l_Mult -= 0.05f;
            if (NoArrows)           l_Mult -= 0.30f;
            if (GhostNotes)         l_Mult += 0.11f;
            if (DisappearingArrows) l_Mult += 0.07f;

            if (SongSpeed == 1)      l_Mult += 0.08f;
            else if (SongSpeed == 2) l_Mult -= 0.30f;
            else if (SongSpeed == 3) l_Mult += 0.10f;

            return Mathf.Max(0, Mathf.RoundToInt(l_Mult * 100f));
        }

        public string GetMaxRank()
        {
            if (ZenMode)
                return "-";

            int l_Pct = GetTotalScorePercent();
            if (l_Pct >= 90) return "SS";
            if (l_Pct >= 80) return "S";
            if (l_Pct >= 65) return "A";
            if (l_Pct >= 50) return "B";
            if (l_Pct >= 35) return "C";
            if (l_Pct >= 20) return "D";
            return "E";
        }

        public string GetSummaryText()
        {
            var l_Parts = new List<string>();
            if (NoFail)             l_Parts.Add("NoFail");
            if (InstaFail)          l_Parts.Add("1 Life");
            if (BatteryLives)       l_Parts.Add("4 Lives");
            if (NoBombs)            l_Parts.Add("NoBombs");
            if (NoObstacles)        l_Parts.Add("NoWalls");
            if (NoArrows)           l_Parts.Add("NoArrows");
            if (GhostNotes)         l_Parts.Add("Ghost");
            if (DisappearingArrows) l_Parts.Add("Disappear");
            if (SmallCubes)         l_Parts.Add("Small");
            if (StrictAngles)       l_Parts.Add("Strict");
            if (ProMode)            l_Parts.Add("Pro");
            if (ZenMode)            l_Parts.Add("Zen");
            if (SongSpeed != 0)     l_Parts.Add(SpeedLabel);

            return l_Parts.Count == 0
                ? "Modifiers: None (100%)"
                : $"Modifiers ({GetTotalScorePercent()}%): {string.Join(" | ", l_Parts)}";
        }

        public GameplayModifiers ToGameplayModifiers()
        {
            var l_Speed = GameplayModifiers.SongSpeed.Normal;
            if (SongSpeed == 1) l_Speed = GameplayModifiers.SongSpeed.Faster;
            else if (SongSpeed == 2) l_Speed = GameplayModifiers.SongSpeed.Slower;
            else if (SongSpeed == 3) l_Speed = GameplayModifiers.SongSpeed.SuperFast;

            var l_Energy = BatteryLives
                ? GameplayModifiers.EnergyType.Battery
                : GameplayModifiers.EnergyType.Bar;

            return new GameplayModifiers(
                energyType: l_Energy,
                noFailOn0Energy: NoFail && !InstaFail && !BatteryLives,
                instaFail: InstaFail,
                failOnSaberClash: false,
                enabledObstacleType: NoObstacles ? GameplayModifiers.EnabledObstacleType.NoObstacles : GameplayModifiers.EnabledObstacleType.All,
                noBombs: NoBombs,
                fastNotes: false,
                strictAngles: StrictAngles,
                disappearingArrows: DisappearingArrows,
                songSpeed: l_Speed,
                noArrows: NoArrows,
                ghostNotes: GhostNotes,
                proMode: ProMode,
                zenMode: ZenMode,
                smallCubes: SmallCubes
            );
        }
    }

    internal class ReadyStatePacket
    {
        public bool Ready { get; set; }
        public bool HasSong { get; set; } = true;
        public bool InGame { get; set; }
        public int SelectedDifficulty { get; set; } = -1;
        public bool HasMissingRequirements { get; set; }
        public string[] MissingRequirements { get; set; }
        public string ModVersion { get; set; }
        public int ProtocolVersion { get; set; }
    }

    internal class SongSelectPacket
    {
        public string LevelId { get; set; }
        public string SongName { get; set; }
        public string CharacteristicSerializedName { get; set; }
        public int Difficulty { get; set; }
        public bool FreeDifficulty { get; set; }
        public bool FreeModifiers { get; set; }
        public string[] Requirements { get; set; }
        public RoomModifiers Modifiers { get; set; }
    }

    internal class StartSongPacket
    {
        public string LevelId { get; set; }
        public string SongName { get; set; }
        public string CharacteristicSerializedName { get; set; }
        public int Difficulty { get; set; }
        public bool FreeDifficulty { get; set; }
        public bool FreeModifiers { get; set; }
        public long StartTimestampUtcMs { get; set; }
        public RoomModifiers Modifiers { get; set; }
        public bool SkipBarrier { get; set; }
    }

    internal class ScoreUpdatePacket
    {
        public int Score { get; set; }
        public int Combo { get; set; }
        public float Accuracy { get; set; }
        public int Misses { get; set; }
        public bool FullCombo { get; set; } = true;
        public bool Failed { get; set; }
        public bool Finished { get; set; }
    }

    internal class SongFinishedPacket
    {
        public int FinalScore { get; set; }
        public int MaxCombo { get; set; }
        public float Accuracy { get; set; }
        public int Misses { get; set; }
        public bool FullCombo { get; set; }
        public bool Cleared { get; set; }
        public bool Quit { get; set; }
    }

    internal class CountdownPacket
    {
        public bool Active { get; set; }
        public int SecondsLeft { get; set; }
        public string Reason { get; set; }
    }

    internal class MapLoadedPacket
    {
        public long MatchId { get; set; }
    }

    internal class LaunchGoPacket
    {
        public long MatchId { get; set; }
    }

    internal class AvatarPosePacket
    {
        public float hx { get; set; }
        public float hy { get; set; }
        public float hz { get; set; }
        public float hrx { get; set; }
        public float hry { get; set; }
        public float hrz { get; set; }
        public float hrw { get; set; }

        public float lx { get; set; }
        public float ly { get; set; }
        public float lz { get; set; }
        public float lrx { get; set; }
        public float lry { get; set; }
        public float lrz { get; set; }
        public float lrw { get; set; }

        public float rx { get; set; }
        public float ry { get; set; }
        public float rz { get; set; }
        public float rrx { get; set; }
        public float rry { get; set; }
        public float rrz { get; set; }
        public float rrw { get; set; }

        /// <summary>
        /// Sender monotonic timestamp in seconds (Time.realtimeSinceStartup). 0 when received from legacy 85B peers.
        /// </summary>
        public float t { get; set; }
    }

    internal static class BinaryPacketCodec
    {
        public const byte TagAvatarPose = 1;
        public const byte TagScoreUpdate = 2;
        public const byte TagSongTimeSync = 3;

        public const int AvatarPoseLegacySize = 85;
        public const int AvatarPoseSize = 89;
        public const int ScoreUpdateLegacySize = 19;
        public const int ScoreUpdateSize = 20;
        public const int SongTimeSyncSize = 9;

        [StructLayout(LayoutKind.Explicit)]
        private struct FloatIntUnion
        {
            [FieldOffset(0)] public float FloatValue;
            [FieldOffset(0)] public int IntValue;
        }

        private static void WriteInt32LE(byte[] p_Buf, int p_Offset, int p_Value)
        {
            p_Buf[p_Offset]     = (byte)p_Value;
            p_Buf[p_Offset + 1] = (byte)(p_Value >> 8);
            p_Buf[p_Offset + 2] = (byte)(p_Value >> 16);
            p_Buf[p_Offset + 3] = (byte)(p_Value >> 24);
        }

        private static int ReadInt32LE(byte[] p_Buf, int p_Offset)
            => p_Buf[p_Offset]
             | (p_Buf[p_Offset + 1] << 8)
             | (p_Buf[p_Offset + 2] << 16)
             | (p_Buf[p_Offset + 3] << 24);

        private static void WriteSingleLE(byte[] p_Buf, int p_Offset, float p_Value)
        {
            var l_Union = new FloatIntUnion { FloatValue = p_Value };
            WriteInt32LE(p_Buf, p_Offset, l_Union.IntValue);
        }

        private static float ReadSingleLE(byte[] p_Buf, int p_Offset)
        {
            var l_Union = new FloatIntUnion { IntValue = ReadInt32LE(p_Buf, p_Offset) };
            return l_Union.FloatValue;
        }

        public static int WriteAvatarPose(AvatarPosePacket p_Pose, byte[] p_Buffer)
        {
            if (p_Pose == null || p_Buffer == null || p_Buffer.Length < AvatarPoseSize)
                return 0;

            p_Buffer[0] = TagAvatarPose;
            WriteSingleLE(p_Buffer, 1, p_Pose.hx);
            WriteSingleLE(p_Buffer, 5, p_Pose.hy);
            WriteSingleLE(p_Buffer, 9, p_Pose.hz);
            WriteSingleLE(p_Buffer, 13, p_Pose.hrx);
            WriteSingleLE(p_Buffer, 17, p_Pose.hry);
            WriteSingleLE(p_Buffer, 21, p_Pose.hrz);
            WriteSingleLE(p_Buffer, 25, p_Pose.hrw);

            WriteSingleLE(p_Buffer, 29, p_Pose.lx);
            WriteSingleLE(p_Buffer, 33, p_Pose.ly);
            WriteSingleLE(p_Buffer, 37, p_Pose.lz);
            WriteSingleLE(p_Buffer, 41, p_Pose.lrx);
            WriteSingleLE(p_Buffer, 45, p_Pose.lry);
            WriteSingleLE(p_Buffer, 49, p_Pose.lrz);
            WriteSingleLE(p_Buffer, 53, p_Pose.lrw);

            WriteSingleLE(p_Buffer, 57, p_Pose.rx);
            WriteSingleLE(p_Buffer, 61, p_Pose.ry);
            WriteSingleLE(p_Buffer, 65, p_Pose.rz);
            WriteSingleLE(p_Buffer, 69, p_Pose.rrx);
            WriteSingleLE(p_Buffer, 73, p_Pose.rry);
            WriteSingleLE(p_Buffer, 77, p_Pose.rrz);
            WriteSingleLE(p_Buffer, 81, p_Pose.rrw);
            WriteSingleLE(p_Buffer, 85, p_Pose.t);
            return AvatarPoseSize;
        }

        public static bool TryReadAvatarPose(byte[] p_Data, int p_Length, AvatarPosePacket p_Target)
        {
            if (p_Data == null || p_Target == null || p_Length < AvatarPoseLegacySize || p_Data.Length < AvatarPoseLegacySize || p_Data[0] != TagAvatarPose)
                return false;

            p_Target.hx  = ReadSingleLE(p_Data, 1);
            p_Target.hy  = ReadSingleLE(p_Data, 5);
            p_Target.hz  = ReadSingleLE(p_Data, 9);
            p_Target.hrx = ReadSingleLE(p_Data, 13);
            p_Target.hry = ReadSingleLE(p_Data, 17);
            p_Target.hrz = ReadSingleLE(p_Data, 21);
            p_Target.hrw = ReadSingleLE(p_Data, 25);

            p_Target.lx  = ReadSingleLE(p_Data, 29);
            p_Target.ly  = ReadSingleLE(p_Data, 33);
            p_Target.lz  = ReadSingleLE(p_Data, 37);
            p_Target.lrx = ReadSingleLE(p_Data, 41);
            p_Target.lry = ReadSingleLE(p_Data, 45);
            p_Target.lrz = ReadSingleLE(p_Data, 49);
            p_Target.lrw = ReadSingleLE(p_Data, 53);

            p_Target.rx  = ReadSingleLE(p_Data, 57);
            p_Target.ry  = ReadSingleLE(p_Data, 61);
            p_Target.rz  = ReadSingleLE(p_Data, 65);
            p_Target.rrx = ReadSingleLE(p_Data, 69);
            p_Target.rry = ReadSingleLE(p_Data, 73);
            p_Target.rrz = ReadSingleLE(p_Data, 77);
            p_Target.rrw = ReadSingleLE(p_Data, 81);
            p_Target.t   = (p_Length >= AvatarPoseSize && p_Data.Length >= AvatarPoseSize)
                ? ReadSingleLE(p_Data, 85)
                : 0f;
            return true;
        }

        public static int WriteScoreUpdate(int p_Score, int p_Combo, float p_Accuracy, int p_Misses, bool p_FullCombo, bool p_Failed, bool p_Finished, byte[] p_Buffer)
        {
            if (p_Buffer == null || p_Buffer.Length < ScoreUpdateSize)
                return 0;

            p_Buffer[0] = TagScoreUpdate;
            WriteInt32LE(p_Buffer, 1, p_Score);
            WriteInt32LE(p_Buffer, 5, p_Combo);
            WriteSingleLE(p_Buffer, 9, p_Accuracy);
            WriteInt32LE(p_Buffer, 13, p_Misses);
            p_Buffer[17] = p_FullCombo ? (byte)1 : (byte)0;
            p_Buffer[18] = p_Failed ? (byte)1 : (byte)0;
            p_Buffer[19] = p_Finished ? (byte)1 : (byte)0;
            return ScoreUpdateSize;
        }

        public static bool TryReadScoreUpdate(byte[] p_Data, int p_Length, out int p_Score, out int p_Combo, out float p_Accuracy, out int p_Misses, out bool p_FullCombo, out bool p_Failed, out bool p_Finished)
        {
            p_Score = 0;
            p_Combo = 0;
            p_Accuracy = 0f;
            p_Misses = 0;
            p_FullCombo = false;
            p_Failed = false;
            p_Finished = false;

            if (p_Data == null || p_Length < ScoreUpdateLegacySize || p_Data.Length < ScoreUpdateLegacySize || p_Data[0] != TagScoreUpdate)
                return false;

            p_Score     = ReadInt32LE(p_Data, 1);
            p_Combo     = ReadInt32LE(p_Data, 5);
            p_Accuracy  = ReadSingleLE(p_Data, 9);
            p_Misses    = ReadInt32LE(p_Data, 13);
            p_FullCombo = p_Data[17] != 0;
            p_Failed    = p_Data[18] != 0;
            p_Finished  = p_Length >= ScoreUpdateSize && p_Data.Length >= ScoreUpdateSize && p_Data[19] != 0;
            return true;
        }

        public static int WriteSongTimeSync(float p_SongTime, float p_TimeScale, byte[] p_Buffer)
        {
            if (p_Buffer == null || p_Buffer.Length < SongTimeSyncSize)
                return 0;

            p_Buffer[0] = TagSongTimeSync;
            WriteSingleLE(p_Buffer, 1, p_SongTime);
            WriteSingleLE(p_Buffer, 5, p_TimeScale);
            return SongTimeSyncSize;
        }

        public static bool TryReadSongTimeSync(byte[] p_Data, int p_Length, out float p_SongTime, out float p_TimeScale)
        {
            p_SongTime = 0f;
            p_TimeScale = 1f;

            if (p_Data == null || p_Length < SongTimeSyncSize || p_Data.Length < SongTimeSyncSize || p_Data[0] != TagSongTimeSync)
                return false;

            p_SongTime  = ReadSingleLE(p_Data, 1);
            p_TimeScale = ReadSingleLE(p_Data, 5);
            return true;
        }

        public static byte[] SerializeAvatarPose(AvatarPosePacket p_Pose)
        {
            var l_Buffer = new byte[AvatarPoseSize];
            WriteAvatarPose(p_Pose, l_Buffer);
            return l_Buffer;
        }

        public static AvatarPosePacket DeserializeAvatarPose(byte[] p_Data, int p_Length = -1)
        {
            if (p_Data == null)
                return null;
            int l_Len = p_Length >= 0 ? p_Length : p_Data.Length;
            var l_Pose = new AvatarPosePacket();
            return TryReadAvatarPose(p_Data, l_Len, l_Pose) ? l_Pose : null;
        }

        public static byte[] SerializeScoreUpdate(ScoreUpdatePacket p_Score)
        {
            if (p_Score == null)
                return null;
            var l_Buffer = new byte[ScoreUpdateSize];
            WriteScoreUpdate(p_Score.Score, p_Score.Combo, p_Score.Accuracy, p_Score.Misses, p_Score.FullCombo, p_Score.Failed, p_Score.Finished, l_Buffer);
            return l_Buffer;
        }

        public static ScoreUpdatePacket DeserializeScoreUpdate(byte[] p_Data, int p_Length = -1)
        {
            if (p_Data == null)
                return null;
            int l_Len = p_Length >= 0 ? p_Length : p_Data.Length;
            if (!TryReadScoreUpdate(p_Data, l_Len, out var l_Score, out var l_Combo, out var l_Acc, out var l_Misses, out var l_FC, out var l_Failed, out var l_Finished))
                return null;

            return new ScoreUpdatePacket
            {
                Score = l_Score,
                Combo = l_Combo,
                Accuracy = l_Acc,
                Misses = l_Misses,
                FullCombo = l_FC,
                Failed = l_Failed,
                Finished = l_Finished
            };
        }
    }

    internal class AvatarSkinPacket
    {
        public string headTopId { get; set; }
        public string glassesId { get; set; }
        public string facialHairId { get; set; }
        public string handsId { get; set; }
        public string clothesId { get; set; }
        public string eyesId { get; set; }
        public string mouthId { get; set; }
        public string skinColorId { get; set; }

        public float[] headTopPrimaryColor { get; set; }
        public float[] headTopSecondaryColor { get; set; }
        public float[] glassesColor { get; set; }
        public float[] facialHairColor { get; set; }
        public float[] handsColor { get; set; }
        public float[] clothesPrimaryColor { get; set; }
        public float[] clothesSecondaryColor { get; set; }
        public float[] clothesDetailColor { get; set; }
        public float[] leftSaberColor { get; set; }
        public float[] rightSaberColor { get; set; }

        public static float[] ToArr(Color c) => new[] { c.r, c.g, c.b, c.a };
        public static Color ToColor(float[] a, Color fallback)
            => (a != null && a.Length >= 4) ? new Color(a[0], a[1], a[2], a[3]) : fallback;

        public static AvatarSkinPacket FromAvatarData(AvatarData d)
        {
            if (d == null) return null;
            return new AvatarSkinPacket
            {
                headTopId = d.headTopId,
                glassesId = d.glassesId,
                facialHairId = d.facialHairId,
                handsId = d.handsId,
                clothesId = d.clothesId,
                eyesId = d.eyesId,
                mouthId = d.mouthId,
                skinColorId = d.skinColorId,
                headTopPrimaryColor = ToArr(d.headTopPrimaryColor),
                headTopSecondaryColor = ToArr(d.headTopSecondaryColor),
                glassesColor = ToArr(d.glassesColor),
                facialHairColor = ToArr(d.facialHairColor),
                handsColor = ToArr(d.handsColor),
                clothesPrimaryColor = ToArr(d.clothesPrimaryColor),
                clothesSecondaryColor = ToArr(d.clothesSecondaryColor),
                clothesDetailColor = ToArr(d.clothesDetailColor)
            };
        }

        public static AvatarSkinPacket FromSaveData(AvatarSaveData d)
        {
            if (d == null) return null;
            return new AvatarSkinPacket
            {
                headTopId = d.headTopId,
                glassesId = d.glassesId,
                facialHairId = d.facialHairId,
                handsId = d.handsId,
                clothesId = d.clothesId,
                eyesId = d.eyesId,
                mouthId = d.mouthId,
                skinColorId = d.skinColorId,
                headTopPrimaryColor = ToArr(d.headTopPrimaryColor),
                headTopSecondaryColor = ToArr(d.headTopSecondaryColor),
                glassesColor = ToArr(d.glassesColor),
                facialHairColor = ToArr(d.facialHairColor),
                handsColor = ToArr(d.handsColor),
                clothesPrimaryColor = ToArr(d.clothesPrimaryColor),
                clothesSecondaryColor = ToArr(d.clothesSecondaryColor),
                clothesDetailColor = ToArr(d.clothesDetailColor)
            };
        }

        public AvatarData ToAvatarData()
            => new AvatarData(
                headTopId ?? string.Empty,
                ToColor(headTopPrimaryColor, Color.white),
                ToColor(headTopSecondaryColor, Color.gray),
                glassesId ?? string.Empty,
                ToColor(glassesColor, Color.black),
                facialHairId ?? string.Empty,
                ToColor(facialHairColor, Color.black),
                handsId ?? string.Empty,
                ToColor(handsColor, Color.white),
                clothesId ?? string.Empty,
                ToColor(clothesPrimaryColor, new Color(0.25f, 0.55f, 0.95f, 1f)),
                ToColor(clothesSecondaryColor, new Color(0.15f, 0.25f, 0.45f, 1f)),
                ToColor(clothesDetailColor, Color.white),
                skinColorId ?? string.Empty,
                eyesId ?? string.Empty,
                mouthId ?? string.Empty
            );
    }
}
