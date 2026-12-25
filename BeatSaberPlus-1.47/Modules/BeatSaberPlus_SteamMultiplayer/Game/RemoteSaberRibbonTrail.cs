using UnityEngine;
using UnityEngine.Rendering;

namespace ChatPlexMod_SteamMultiplayer.Game
{
    /// <summary>
    /// Zero-allocation, dynamic-mesh 2-edge saber ribbon trail tracking blade base and tip positions.
    /// Uses a fixed 16-sample ring buffer with Catmull-Rom subdivision for smooth curved arcs.
    /// </summary>
    internal sealed class RemoteSaberRibbonTrail : MonoBehaviour
    {
        private const int MaxSamples = 16;
        private const int Subdivisions = 3;
        private const int MaxColumns = (MaxSamples - 1) * Subdivisions + 1; // 46 columns
        private const int MaxVertices = MaxColumns * 2;                     // 92 vertices
        private const int MaxIndices = (MaxColumns - 1) * 6;                // 270 indices

        private const float TrailDuration = 0.135f;
        private const float MinPushInterval = 0.010f;
        private const float MinMoveDistanceSqr = 0.0001f;    // 1 cm
        private const float TeleportDistanceSqr = 2.25f;     // 1.5 m jump clears trail immediately

        private struct Sample
        {
            public Vector3 BasePos;
            public Vector3 TipPos;
            public float Time;
        }

        private readonly Sample[] m_Samples = new Sample[MaxSamples];
        private readonly Vector3[] m_Vertices = new Vector3[MaxVertices];
        private readonly Color32[] m_Colors = new Color32[MaxVertices];
        private readonly Vector2[] m_UVs = new Vector2[MaxVertices];
        private readonly int[] m_Triangles = new int[MaxIndices];

        private MeshFilter m_MeshFilter;
        private MeshRenderer m_MeshRenderer;
        private Mesh m_Mesh;

        private Transform m_BaseTransform;
        private Transform m_TipTransform;

        private Color m_SaberColor = Color.white;
        private bool m_Emitting;
        private bool m_Initialized;
        private int m_Head;
        private int m_Count;
        private int m_LastVertCount;
        private float m_LastPushTime;

        public bool Emitting => m_Emitting;

        private void Awake()
        {
            EnsureMeshComponents();
        }

        private void EnsureMeshComponents()
        {
            if (m_Initialized)
                return;
            m_Initialized = true;

            m_MeshFilter = GetComponent<MeshFilter>();
            if (m_MeshFilter == null)
                m_MeshFilter = gameObject.AddComponent<MeshFilter>();

            m_MeshRenderer = GetComponent<MeshRenderer>();
            if (m_MeshRenderer == null)
                m_MeshRenderer = gameObject.AddComponent<MeshRenderer>();

            m_MeshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            m_MeshRenderer.receiveShadows = false;
            m_MeshRenderer.lightProbeUsage = LightProbeUsage.Off;
            m_MeshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            m_MeshRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            m_MeshRenderer.enabled = false;

            m_Mesh = new Mesh { name = "RemoteSaberRibbonTrailMesh" };
            m_Mesh.MarkDynamic();
            m_MeshFilter.sharedMesh = m_Mesh;

            // Pre-populate triangle index buffer once for all possible quad columns
            int l_Idx = 0;
            for (int l_Q = 0; l_Q < MaxColumns - 1; ++l_Q)
            {
                int l_V0 = l_Q * 2;
                int l_V1 = l_V0 + 1;
                int l_V2 = l_V0 + 2;
                int l_V3 = l_V0 + 3;

                m_Triangles[l_Idx++] = l_V0;
                m_Triangles[l_Idx++] = l_V1;
                m_Triangles[l_Idx++] = l_V2;

                m_Triangles[l_Idx++] = l_V2;
                m_Triangles[l_Idx++] = l_V1;
                m_Triangles[l_Idx++] = l_V3;
            }
        }

        public void Initialize(Transform p_BaseTransform, Transform p_TipTransform, Material p_Material, Color p_Color, int p_Layer)
        {
            EnsureMeshComponents();

            m_BaseTransform = p_BaseTransform;
            m_TipTransform = p_TipTransform;
            m_SaberColor = p_Color;
            gameObject.layer = p_Layer;

            if (m_MeshRenderer != null && p_Material != null)
                m_MeshRenderer.sharedMaterial = p_Material;

            Clear();
        }

        public void SetColor(Color p_Color)
        {
            m_SaberColor = p_Color;
        }

        public void SetEmitting(bool p_Emitting)
        {
            if (m_Emitting == p_Emitting)
            {
                if (!p_Emitting && m_Count > 0)
                    Clear();
                return;
            }

            m_Emitting = p_Emitting;
            if (!m_Emitting)
                Clear();
        }

        public void Clear()
        {
            m_Count = 0;
            m_Head = 0;
            m_LastPushTime = 0f;

            if (m_MeshRenderer != null)
                m_MeshRenderer.enabled = false;
        }

        private void OnDisable()
        {
            Clear();
        }

        private void OnDestroy()
        {
            if (m_Mesh != null)
            {
                Destroy(m_Mesh);
                m_Mesh = null;
            }
        }

        private void LateUpdate()
        {
            if (!m_Emitting || m_BaseTransform == null || m_TipTransform == null || m_Mesh == null || m_MeshRenderer == null)
            {
                if (m_MeshRenderer != null && m_MeshRenderer.enabled)
                    m_MeshRenderer.enabled = false;
                return;
            }

            if (!m_BaseTransform.gameObject.activeInHierarchy || !m_TipTransform.gameObject.activeInHierarchy)
            {
                if (m_Count > 0)
                    Clear();
                return;
            }

            float l_Now = Time.realtimeSinceStartup;
            Vector3 l_BaseLocal = transform.InverseTransformPoint(m_BaseTransform.position);
            Vector3 l_TipLocal = transform.InverseTransformPoint(m_TipTransform.position);

            // Guard against NaN / Infinity
            if (float.IsNaN(l_BaseLocal.x) || float.IsNaN(l_TipLocal.x)
                || float.IsInfinity(l_BaseLocal.x) || float.IsInfinity(l_TipLocal.x))
            {
                Clear();
                return;
            }

            if (m_Count == 0)
            {
                m_Head = 0;
                m_Samples[0] = new Sample { BasePos = l_BaseLocal, TipPos = l_TipLocal, Time = l_Now };
                m_Count = 1;
                m_LastPushTime = l_Now;
                m_MeshRenderer.enabled = false;
                return;
            }

            // Detect large jump/teleport and reset so no streak stretches across the room
            Vector3 l_HeadTip = m_Samples[m_Head].TipPos;
            Vector3 l_HeadBase = m_Samples[m_Head].BasePos;
            float l_TipDeltaSq = (l_TipLocal - l_HeadTip).sqrMagnitude;
            float l_BaseDeltaSq = (l_BaseLocal - l_HeadBase).sqrMagnitude;

            if (l_TipDeltaSq > TeleportDistanceSqr || l_BaseDeltaSq > TeleportDistanceSqr)
            {
                m_Head = 0;
                m_Samples[0] = new Sample { BasePos = l_BaseLocal, TipPos = l_TipLocal, Time = l_Now };
                m_Count = 1;
                m_LastPushTime = l_Now;
                m_MeshRenderer.enabled = false;
                return;
            }

            bool l_Moved = l_TipDeltaSq >= MinMoveDistanceSqr || l_BaseDeltaSq >= MinMoveDistanceSqr;
            if (l_Moved && (l_Now - m_LastPushTime >= MinPushInterval || m_Count == 1))
            {
                // Push a new ring-buffer snapshot at head
                m_Head = (m_Head + 1) % MaxSamples;
                m_Samples[m_Head] = new Sample { BasePos = l_BaseLocal, TipPos = l_TipLocal, Time = l_Now };
                if (m_Count < MaxSamples)
                    m_Count++;
                m_LastPushTime = l_Now;
            }
            else if (m_Count == 1)
            {
                // Stationary with only 1 sample: keep head anchored to current blade pose
                m_Samples[m_Head] = new Sample { BasePos = l_BaseLocal, TipPos = l_TipLocal, Time = l_Now };
            }
            else
            {
                // Keep live head attached cleanly to current blade position between pushes
                m_Samples[m_Head].BasePos = l_BaseLocal;
                m_Samples[m_Head].TipPos = l_TipLocal;
                m_Samples[m_Head].Time = l_Now;
            }

            // Expire old tail samples beyond TrailDuration
            while (m_Count > 1)
            {
                int l_OldestIdx = (m_Head - (m_Count - 1) + MaxSamples) % MaxSamples;
                if (l_Now - m_Samples[l_OldestIdx].Time > TrailDuration)
                    m_Count--;
                else
                    break;
            }

            if (m_Count < 2)
            {
                if (m_MeshRenderer.enabled)
                    m_MeshRenderer.enabled = false;
                return;
            }

            RebuildMesh(l_Now);
        }

        private void RebuildMesh(float p_Now)
        {
            int l_SegmentCount = m_Count - 1;
            int l_VertIdx = 0;
            float l_InvDuration = 1f / TrailDuration;

            // Hot white-tinted leading edge blending into player's saber color
            float l_HotR = Mathf.Lerp(m_SaberColor.r, 1f, 0.35f);
            float l_HotG = Mathf.Lerp(m_SaberColor.g, 1f, 0.35f);
            float l_HotB = Mathf.Lerp(m_SaberColor.b, 1f, 0.35f);

            for (int l_S = 0; l_S < l_SegmentCount; ++l_S)
            {
                int l_I0 = l_S > 0 ? l_S - 1 : 0;
                int l_I1 = l_S;
                int l_I2 = l_S + 1;
                int l_I3 = (l_S + 2 < m_Count) ? l_S + 2 : m_Count - 1;

                int l_P0 = (m_Head - l_I0 + MaxSamples) % MaxSamples;
                int l_P1 = (m_Head - l_I1 + MaxSamples) % MaxSamples;
                int l_P2 = (m_Head - l_I2 + MaxSamples) % MaxSamples;
                int l_P3 = (m_Head - l_I3 + MaxSamples) % MaxSamples;

                float l_T1 = m_Samples[l_P1].Time;
                float l_T2 = m_Samples[l_P2].Time;

                int l_Steps = (l_S == l_SegmentCount - 1) ? Subdivisions + 1 : Subdivisions;
                for (int l_Sub = 0; l_Sub < l_Steps; ++l_Sub)
                {
                    if (l_VertIdx + 2 > MaxVertices)
                        break;

                    float l_Frac = (float)l_Sub / Subdivisions;
                    Vector3 l_BasePos;
                    Vector3 l_TipPos;

                    if (l_Sub == 0)
                    {
                        l_BasePos = m_Samples[l_P1].BasePos;
                        l_TipPos = m_Samples[l_P1].TipPos;
                    }
                    else if (l_Sub == Subdivisions)
                    {
                        l_BasePos = m_Samples[l_P2].BasePos;
                        l_TipPos = m_Samples[l_P2].TipPos;
                    }
                    else
                    {
                        l_BasePos = CatmullRom(in m_Samples[l_P0].BasePos, in m_Samples[l_P1].BasePos, in m_Samples[l_P2].BasePos, in m_Samples[l_P3].BasePos, l_Frac);
                        l_TipPos = CatmullRom(in m_Samples[l_P0].TipPos, in m_Samples[l_P1].TipPos, in m_Samples[l_P2].TipPos, in m_Samples[l_P3].TipPos, l_Frac);
                    }

                    float l_SampleTime = Mathf.Lerp(l_T1, l_T2, l_Frac);
                    float l_U = Mathf.Clamp01((p_Now - l_SampleTime) * l_InvDuration);
                    float l_Fade = (1f - l_U) * (1f - l_U);

                    // Blend leading edge from white-hot into pure saber color within first 22% of trail
                    float l_ColorBlend = Mathf.Clamp01(l_U * 4.5f);
                    float l_R = Mathf.Lerp(l_HotR, m_SaberColor.r, l_ColorBlend);
                    float l_G = Mathf.Lerp(l_HotG, m_SaberColor.g, l_ColorBlend);
                    float l_B = Mathf.Lerp(l_HotB, m_SaberColor.b, l_ColorBlend);

                    byte l_CR = (byte)(Mathf.Clamp01(l_R) * 255f);
                    byte l_CG = (byte)(Mathf.Clamp01(l_G) * 255f);
                    byte l_CB = (byte)(Mathf.Clamp01(l_B) * 255f);
                    byte l_TipAlpha = (byte)(Mathf.Clamp01(l_Fade * 0.72f) * 255f);
                    byte l_BaseAlpha = (byte)(Mathf.Clamp01(l_Fade * 0.44f) * 255f);

                    m_Vertices[l_VertIdx] = l_BasePos;
                    m_UVs[l_VertIdx] = new Vector2(l_U, 0f);
                    m_Colors[l_VertIdx] = new Color32(l_CR, l_CG, l_CB, l_BaseAlpha);
                    l_VertIdx++;

                    m_Vertices[l_VertIdx] = l_TipPos;
                    m_UVs[l_VertIdx] = new Vector2(l_U, 1f);
                    m_Colors[l_VertIdx] = new Color32(l_CR, l_CG, l_CB, l_TipAlpha);
                    l_VertIdx++;
                }
            }

            int l_ActualColumns = l_VertIdx / 2;
            if (l_ActualColumns < 2)
            {
                if (m_MeshRenderer.enabled)
                    m_MeshRenderer.enabled = false;
                return;
            }

            int l_ActiveIndexCount = (l_ActualColumns - 1) * 6;

            // Shrink triangle index count before shrinking vertex count so Unity never logs out-of-range indices
            if (l_VertIdx < m_LastVertCount)
                m_Mesh.SetTriangles(m_Triangles, 0, 0, 0, false);

            m_Mesh.SetVertices(m_Vertices, 0, l_VertIdx);
            m_Mesh.SetColors(m_Colors, 0, l_VertIdx);
            m_Mesh.SetUVs(0, m_UVs, 0, l_VertIdx);
            m_Mesh.SetTriangles(m_Triangles, 0, l_ActiveIndexCount, 0, true);
            m_LastVertCount = l_VertIdx;

            if (!m_MeshRenderer.enabled)
                m_MeshRenderer.enabled = true;
        }

        private static Vector3 CatmullRom(in Vector3 p_P0, in Vector3 p_P1, in Vector3 p_P2, in Vector3 p_P3, float p_T)
        {
            float l_T2 = p_T * p_T;
            float l_T3 = l_T2 * p_T;
            return 0.5f * (
                (2f * p_P1) +
                (-p_P0 + p_P2) * p_T +
                (2f * p_P0 - 5f * p_P1 + 4f * p_P2 - p_P3) * l_T2 +
                (-p_P0 + 3f * p_P1 - 3f * p_P2 + p_P3) * l_T3
            );
        }
    }
}
