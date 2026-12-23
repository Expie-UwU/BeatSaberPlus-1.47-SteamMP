using BeatSaber.BeatAvatarSDK;
using Newtonsoft.Json;
using System;
using System.IO;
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
        CountdownTick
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
        KickPlayer = 15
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
            var l_Parts = new System.Collections.Generic.List<string>();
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
    }

    internal class SongSelectPacket
    {
        public string LevelId { get; set; }
        public string SongName { get; set; }
        public string CharacteristicSerializedName { get; set; }
        public int Difficulty { get; set; }
        public RoomModifiers Modifiers { get; set; }
    }

    internal class StartSongPacket
    {
        public string LevelId { get; set; }
        public string SongName { get; set; }
        public string CharacteristicSerializedName { get; set; }
        public int Difficulty { get; set; }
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
    }

    internal static class BinaryPacketCodec
    {
        public const byte TagAvatarPose = 1;
        public const byte TagScoreUpdate = 2;
        public const int AvatarPoseSize = 85;
        public const int ScoreUpdateSize = 19;

        public static byte[] SerializeAvatarPose(AvatarPosePacket p_Pose)
        {
            var l_Buffer = new byte[AvatarPoseSize];
            using (var l_Stream = new MemoryStream(l_Buffer, true))
            using (var l_Writer = new BinaryWriter(l_Stream))
            {
                l_Writer.Write(TagAvatarPose);
                l_Writer.Write(p_Pose.hx);
                l_Writer.Write(p_Pose.hy);
                l_Writer.Write(p_Pose.hz);
                l_Writer.Write(p_Pose.hrx);
                l_Writer.Write(p_Pose.hry);
                l_Writer.Write(p_Pose.hrz);
                l_Writer.Write(p_Pose.hrw);

                l_Writer.Write(p_Pose.lx);
                l_Writer.Write(p_Pose.ly);
                l_Writer.Write(p_Pose.lz);
                l_Writer.Write(p_Pose.lrx);
                l_Writer.Write(p_Pose.lry);
                l_Writer.Write(p_Pose.lrz);
                l_Writer.Write(p_Pose.lrw);

                l_Writer.Write(p_Pose.rx);
                l_Writer.Write(p_Pose.ry);
                l_Writer.Write(p_Pose.rz);
                l_Writer.Write(p_Pose.rrx);
                l_Writer.Write(p_Pose.rry);
                l_Writer.Write(p_Pose.rrz);
                l_Writer.Write(p_Pose.rrw);
            }
            return l_Buffer;
        }

        public static AvatarPosePacket DeserializeAvatarPose(byte[] p_Data)
        {
            if (p_Data == null || p_Data.Length < AvatarPoseSize || p_Data[0] != TagAvatarPose)
                return null;

            using (var l_Stream = new MemoryStream(p_Data, false))
            using (var l_Reader = new BinaryReader(l_Stream))
            {
                l_Reader.ReadByte();
                return new AvatarPosePacket
                {
                    hx = l_Reader.ReadSingle(),
                    hy = l_Reader.ReadSingle(),
                    hz = l_Reader.ReadSingle(),
                    hrx = l_Reader.ReadSingle(),
                    hry = l_Reader.ReadSingle(),
                    hrz = l_Reader.ReadSingle(),
                    hrw = l_Reader.ReadSingle(),

                    lx = l_Reader.ReadSingle(),
                    ly = l_Reader.ReadSingle(),
                    lz = l_Reader.ReadSingle(),
                    lrx = l_Reader.ReadSingle(),
                    lry = l_Reader.ReadSingle(),
                    lrz = l_Reader.ReadSingle(),
                    lrw = l_Reader.ReadSingle(),

                    rx = l_Reader.ReadSingle(),
                    ry = l_Reader.ReadSingle(),
                    rz = l_Reader.ReadSingle(),
                    rrx = l_Reader.ReadSingle(),
                    rry = l_Reader.ReadSingle(),
                    rrz = l_Reader.ReadSingle(),
                    rrw = l_Reader.ReadSingle()
                };
            }
        }

        public static byte[] SerializeScoreUpdate(ScoreUpdatePacket p_Score)
        {
            var l_Buffer = new byte[ScoreUpdateSize];
            using (var l_Stream = new MemoryStream(l_Buffer, true))
            using (var l_Writer = new BinaryWriter(l_Stream))
            {
                l_Writer.Write(TagScoreUpdate);
                l_Writer.Write(p_Score.Score);
                l_Writer.Write(p_Score.Combo);
                l_Writer.Write(p_Score.Accuracy);
                l_Writer.Write(p_Score.Misses);
                l_Writer.Write(p_Score.FullCombo);
                l_Writer.Write(p_Score.Failed);
            }
            return l_Buffer;
        }

        public static ScoreUpdatePacket DeserializeScoreUpdate(byte[] p_Data)
        {
            if (p_Data == null || p_Data.Length < ScoreUpdateSize || p_Data[0] != TagScoreUpdate)
                return null;

            using (var l_Stream = new MemoryStream(p_Data, false))
            using (var l_Reader = new BinaryReader(l_Stream))
            {
                l_Reader.ReadByte();
                return new ScoreUpdatePacket
                {
                    Score = l_Reader.ReadInt32(),
                    Combo = l_Reader.ReadInt32(),
                    Accuracy = l_Reader.ReadSingle(),
                    Misses = l_Reader.ReadInt32(),
                    FullCombo = l_Reader.ReadBoolean(),
                    Failed = l_Reader.ReadBoolean()
                };
            }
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
