using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using MakeGame.UI;

namespace MakeGame.Systems
{
    /// <summary>
    /// 지금 채집할 수 있는 것을 눈에 띄게 한다. 가까우면 윤곽이 은은하게 빛나고, 조금 멀면 이따금 작게 반짝여
    /// 풀 속이나 그늘, 밤에도 자리를 알 수 있다. 가까운 것만 덧그리고 채집물의 재질은 건드리지 않는다.
    /// 설정의 "채집 표시"로 끈다.
    /// </summary>
    public class ForageHint : MonoBehaviour
    {
        /// <summary>한꺼번에 표시하는 수. 넘으면 가까운 것부터 고른다.</summary>
        public const int MaxShown = 28;

        private const float ScanSeconds = 0.2f;
        private const float RimFull = 7f;
        private const float RimEnd = 15f;
        private const float GlintNear = 2.5f;
        private const float GlintFull = 5f;
        private const float GlintFade = 22f;
        private const float GlintEnd = 30f;
        private const float GlintPeriod = 2.8f;
        private const float GlintPerMeter = 0.024f;
        private const float AimedBoost = 1.5f;

        private class Slot
        {
            public Component target;
            public ResourceNode node;
            public MeshRenderer[] renderers;
            public MeshFilter[] filters;
            public bool[][] skip;      // 잎처럼 오려 낸 그림을 쓰는 서브메시
            public Vector3 glint;
            public float level, distance, phase;
            public MaterialPropertyBlock rimBlock, glintBlock;
            public bool wanted;
        }

        private struct Candidate
        {
            public Component target;
            public float distance;
        }

        private static readonly int StrengthId = Shader.PropertyToID("_Strength");
        private static readonly int GlintId = Shader.PropertyToID("_Glint");
        private static readonly System.Comparison<Candidate> ByDistance = (a, b) => a.distance.CompareTo(b.distance);

        private readonly Dictionary<Component, Slot> slots = new Dictionary<Component, Slot>();
        private readonly List<Candidate> found = new List<Candidate>();
        private readonly List<Component> finished = new List<Component>();
        private readonly Matrix4x4[] single = new Matrix4x4[1];
        private Material rimMaterial, glintMaterial;
        private Mesh quad;
        private InteractionController interaction;
        private GameObject aimed;
        private float scanTimer;

        /// <summary>지금 표시 중인 수(촬영 도구와 검사용).</summary>
        public static int ShownCount { get; private set; }

        /// <summary>이번 프레임에 그리기를 신청한 수. 표시 수가 있는데 0이면 그려지지 않는 것이다(촬영 도구와 검사용).</summary>
        public static int RimDraws { get; private set; }

        /// <summary>이번 프레임에 신청한 반짝임의 수(촬영 도구와 검사용).</summary>
        public static int GlintDraws { get; private set; }

        /// <summary>
        /// 켜 두면 고르기와 밝아지기는 그대로 하고 그리기만 쉰다. 쉰 프레임을 찍은 뒤 끄고 LateUpdate를 한 번 더 부르면,
        /// 바람에 흔들린 풀 없이 표시만 다른 두 장을 얻는다(촬영 도구와 검사용).
        /// </summary>
        public static bool HoldDraw { get; set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Bootstrap()
        {
            ShownCount = RimDraws = GlintDraws = 0;
            HoldDraw = false;
            SceneManager.sceneLoaded -= CreateForScene;
            SceneManager.sceneLoaded += CreateForScene;
        }

        private static void CreateForScene(Scene scene, LoadSceneMode mode)
        {
            if (FindAnyObjectByType<ForageHint>() == null)
                new GameObject("ForageHint").AddComponent<ForageHint>();
        }

        private void Awake()
        {
            Shader shader = Resources.Load<Shader>("Shaders/MGForageHint");
            if (shader == null)
            {
                enabled = false; // 셰이더가 없으면 표시 없이 예전처럼 보인다
                return;
            }
            // 윤곽은 물건의 제 색을 곱해 밝히고, 반짝임은 빛을 더한다. 물건마다가 아니라 통틀어 두 장이다.
            rimMaterial = new Material(shader) { enableInstancing = true };
            rimMaterial.SetFloat("_SrcBlend", (float)BlendMode.DstColor);
            glintMaterial = new Material(shader) { enableInstancing = true };
            glintMaterial.SetFloat("_SrcBlend", (float)BlendMode.One);
            quad = new Mesh { name = "ForageGlint" };
            quad.SetVertices(new[] { new Vector3(-1f, -1f), new Vector3(1f, -1f), new Vector3(1f, 1f), new Vector3(-1f, 1f) });
            quad.SetNormals(new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back });
            quad.SetUVs(0, new[] { new Vector2(-1f, -1f), new Vector2(1f, -1f), new Vector2(1f, 1f), new Vector2(-1f, 1f) });
            quad.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
        }

        private void OnDestroy()
        {
            if (rimMaterial != null)
                Destroy(rimMaterial);
            if (glintMaterial != null)
                Destroy(glintMaterial);
            if (quad != null)
                Destroy(quad);
            ShownCount = 0;
        }

        /// <summary>윤곽 빛의 세기(0~1). 가까울수록 밝다.</summary>
        public static float RimStrength(float distance) => 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(RimFull, RimEnd, distance));

        /// <summary>반짝임의 세기(0~1). 바로 앞과 아주 먼 곳에서는 보이지 않는다.</summary>
        public static float GlintStrength(float distance) =>
            Mathf.InverseLerp(GlintNear, GlintFull, distance) * (1f - Mathf.InverseLerp(GlintFade, GlintEnd, distance));

        /// <summary>반짝임의 박자(0~1). 한 주기의 절반쯤만 켜진다.</summary>
        public static float Twinkle(float time, float phase)
        {
            float t = Mathf.Repeat(time / GlintPeriod + phase, 1f) / 0.5f;
            return t < 1f ? Mathf.Sin(t * Mathf.PI) : 0f;
        }

        private void LateUpdate()
        {
            RimDraws = GlintDraws = 0;
            Camera camera = Camera.main;
            bool on = camera != null && GameSettings.ForageHint && UIBuilder.GameplayHudVisible;
            if (!on)
            {
                slots.Clear();
                ShownCount = 0;
                scanTimer = 0f;
                return;
            }

            Vector3 eye = camera.transform.position;
            scanTimer -= Time.unscaledDeltaTime;
            if (scanTimer <= 0f)
            {
                scanTimer = ScanSeconds;
                Scan(eye);
            }

            finished.Clear();
            foreach (Slot slot in slots.Values)
            {
                bool alive = slot.target != null;
                slot.level = Mathf.MoveTowards(slot.level, alive && slot.wanted ? 1f : 0f, Time.deltaTime * 3f);
                if (!alive || (slot.level <= 0f && !slot.wanted))
                    finished.Add(slot.target);
                else if (!HoldDraw)
                    Draw(slot, camera, eye);
            }
            for (int i = 0; i < finished.Count; i++)
                slots.Remove(finished[i]);
            ShownCount = slots.Count;
        }

        /// <summary>둘레에서 지금 채집할 수 있는 것을 골라 둔다.</summary>
        private void Scan(Vector3 eye)
        {
            found.Clear();
            IReadOnlyList<ResourceNode> nodes = ResourceNode.Active;
            for (int i = 0; i < nodes.Count; i++)
            {
                if (nodes[i].CanHarvest)
                    Consider(nodes[i], eye);
            }
            IReadOnlyList<AirlinerSalvagePoint> points = AirlinerSalvagePoint.Active;
            for (int i = 0; i < points.Count; i++)
            {
                if (points[i].HasLoot)
                    Consider(points[i], eye);
            }
            found.Sort(ByDistance);

            foreach (Slot slot in slots.Values)
                slot.wanted = false;
            for (int i = 0; i < found.Count && i < MaxShown; i++)
            {
                if (!slots.TryGetValue(found[i].target, out Slot slot))
                {
                    slot = CreateSlot(found[i].target);
                    slots.Add(slot.target, slot);
                }
                slot.wanted = true;
            }

            if (interaction == null)
                interaction = FindAnyObjectByType<InteractionController>();
            if (interaction == null || !interaction.TryGetLookTarget(out aimed))
                aimed = null;
        }

        private void Consider(Component target, Vector3 eye)
        {
            float distance = (target.transform.position - eye).sqrMagnitude;
            if (distance < GlintEnd * GlintEnd)
                found.Add(new Candidate { target = target, distance = distance });
        }

        private static Slot CreateSlot(Component target)
        {
            Vector3 position = target.transform.position;
            var slot = new Slot { target = target, node = target as ResourceNode, phase = Mathf.Repeat(position.x * 0.37f + position.z * 0.61f, 1f),
                rimBlock = new MaterialPropertyBlock(), glintBlock = new MaterialPropertyBlock() };
            slot.glintBlock.SetFloat(GlintId, 1f);
            if (slot.node == null)
            {
                // 잔해의 수거 지점은 큰 물건에 붙어 있어 반짝임만 준다.
                slot.renderers = System.Array.Empty<MeshRenderer>();
                slot.glint = target.TryGetComponent(out Collider box) ? box.bounds.center + Vector3.up * box.bounds.extents.y : position;
                return slot;
            }

            var kept = new List<MeshRenderer>();
            if (slot.node.ripeVisuals != null)
            {
                // 열매 식물은 딸 수 있는 열매만 빛난다.
                foreach (GameObject ripe in slot.node.ripeVisuals)
                {
                    if (ripe != null)
                        kept.AddRange(ripe.GetComponentsInChildren<MeshRenderer>(true));
                }
            }
            else
            {
                slot.node.GetComponentsInChildren(true, kept);
            }

            RemoveFarModels(slot.node, kept);
            slot.renderers = kept.ToArray();
            slot.filters = new MeshFilter[kept.Count];
            slot.skip = new bool[kept.Count][];
            Bounds bounds = new Bounds(position, Vector3.zero);
            bool any = false;
            for (int i = 0; i < kept.Count; i++)
            {
                slot.filters[i] = kept[i].GetComponent<MeshFilter>();
                Material[] materials = kept[i].sharedMaterials;
                slot.skip[i] = new bool[materials.Length];
                for (int m = 0; m < materials.Length; m++)
                    slot.skip[i][m] = materials[m] == null || materials[m].shader.name == "MG/Foliage";
                if (!kept[i].enabled || !kept[i].gameObject.activeInHierarchy)
                    continue;
                if (any)
                    bounds.Encapsulate(kept[i].bounds);
                else
                    bounds = kept[i].bounds;
                any = true;
            }

            // 낮은 것은 풀 위로 올리고, 대나무처럼 키 큰 것은 눈높이 아래에 둔다. 열매는 열매 자리 그대로다.
            slot.glint = bounds.center;
            slot.glint.y = slot.node.ripeVisuals != null && bounds.max.y - bounds.min.y < 1.2f && any
                ? Mathf.Max(bounds.center.y, bounds.min.y + 0.35f)
                : Mathf.Clamp(bounds.max.y + 0.08f, bounds.min.y + 0.45f, bounds.min.y + 1.1f);
            return slot;
        }

        /// <summary>
        /// 윤곽 빛이 닿는 거리에서는 늘 가까운 모델이 보이므로 먼 모델은 뺀다.
        /// isVisible로 거르면 화면을 직접 그리는 촬영에서는 모두 빠지고, 막 나타난 물건은 한 프레임 늦는다.
        /// </summary>
        private static void RemoveFarModels(ResourceNode node, List<MeshRenderer> kept)
        {
            foreach (LODGroup group in node.GetComponentsInChildren<LODGroup>(true))
            {
                LOD[] levels = group.GetLODs();
                for (int i = 1; i < levels.Length; i++)
                {
                    foreach (Renderer far in levels[i].renderers)
                    {
                        if (far is MeshRenderer part && System.Array.IndexOf(levels[0].renderers, far) < 0)
                            kept.Remove(part);
                    }
                }
            }
        }

        private void Draw(Slot slot, Camera camera, Vector3 eye)
        {
            slot.distance = Vector3.Distance(slot.glint, eye);

            float rim = slot.level * RimStrength(slot.distance);
            if (rim > 0.01f && slot.renderers.Length > 0)
            {
                if (aimed != null && aimed == slot.target.gameObject)
                    rim *= AimedBoost;
                slot.rimBlock.SetFloat(StrengthId, rim);
                for (int i = 0; i < slot.renderers.Length; i++)
                {
                    MeshRenderer part = slot.renderers[i];
                    if (part == null || !part.enabled || !part.gameObject.activeInHierarchy || slot.filters[i] == null)
                        continue;
                    Mesh mesh = slot.filters[i].sharedMesh;
                    for (int m = 0; mesh != null && m < mesh.subMeshCount; m++)
                    {
                        if (m >= slot.skip[i].Length || slot.skip[i][m])
                            continue;
                        Render(rimMaterial, slot.rimBlock, part.bounds, mesh, m, part.localToWorldMatrix);
                        RimDraws++;
                    }
                }
            }

            float glint = slot.level * GlintStrength(slot.distance) * Twinkle(Time.time, slot.phase);
            if (glint > 0.01f)
            {
                slot.glintBlock.SetFloat(StrengthId, glint);
                Vector3 toEye = (eye - slot.glint) / Mathf.Max(0.01f, slot.distance);
                float size = GlintPerMeter * slot.distance * (0.6f + 0.4f * glint);
                Vector3 at = slot.glint + toEye * 0.3f;
                Render(glintMaterial, slot.glintBlock, new Bounds(at, Vector3.one * (size * 3f)), quad, 0,
                    Matrix4x4.TRS(at, camera.transform.rotation, Vector3.one * size));
                GlintDraws++;
            }
        }

        /// <summary>
        /// 하나를 덧그린다. 풀과 같은 길(카메라를 정하지 않은 RenderMeshInstanced)로 신청한다.
        /// 카메라를 정한 RenderMesh로 그린 0.9.01 첫 판은 촬영에 하나도 나오지 않았다.
        /// </summary>
        private void Render(Material material, MaterialPropertyBlock block, Bounds bounds, Mesh mesh, int subMesh, Matrix4x4 matrix)
        {
            var parameters = new RenderParams(material)
            {
                worldBounds = bounds,
                matProps = block,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
            };
            single[0] = matrix;
            Graphics.RenderMeshInstanced(parameters, mesh, subMesh, single);
        }
    }
}
