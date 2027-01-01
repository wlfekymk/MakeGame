using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>깊은 바다 생물의 종류. 순서는 DeepCreatureVisual.Rigs와 같다.</summary>
    public enum DeepCreature { Whale, Angler }

    /// <summary>
    /// 깊은 바다 생물(혹등고래, 초롱아귀)의 모습. 보스와 같은 셰이더(MGBossCreature)로 헤엄 물결을 만든다.
    /// 충돌도 판정도 없다. 자리를 옮기는 쪽이 매 프레임 Swim을 부른다.
    /// 모델을 다시 구우면 deepsea_sculpt.py가 찍는 offset을 표에 옮겨 적는다(값 = 조형 좌표 + offset).
    /// </summary>
    public class DeepCreatureVisual : MonoBehaviour
    {
        private struct Rig
        {
            public string name;
            public float mode;          // MGBossCreature의 _Mode: 0 물고기(옆 물결), 2 고래(위아래 물결)
            public Vector3 pivot;       // 몸통 중심(모델 좌표)
            public float amplitude, waveNumber;
            public Vector4 span;
            public Vector4 jaw;         // 경첩 y, z, 벌린 각의 절반, 더 돌릴 각
            public Vector4 extra;
            public float smoothness;
        }

        private static readonly Rig[] Rigs =
        {
            new Rig
            {
                name = "deep_whale", mode = 2f, pivot = new Vector3(0f, 2.086f, 0.074f),
                amplitude = 0.85f, waveNumber = 0.30f, span = new Vector4(3.5f, -7.1f, 0.04f, 1.8f),
                extra = new Vector4(0f, 1f, 1.5f, 0.07f), smoothness = 0.42f
            },
            new Rig
            {
                name = "deep_angler", mode = 0f, pivot = new Vector3(0f, 0.303f, -0.002f),
                amplitude = 0.10f, waveNumber = 4.2f, span = new Vector4(0.05f, -0.72f, 0.02f, 1.6f),
                jaw = new Vector4(-0.040f, 0.235f, 0.5236f, 0f), extra = new Vector4(0f, 0.29f, 0.20f, 0.5f), smoothness = 0.5f
            },
        };

        /// <summary>초롱아귀의 초롱이 있는 자리(몸통 중심 기준). deepsea_sculpt.py LURE의 끝.</summary>
        public static readonly Vector3 AnglerLure = new Vector3(0f, 0.365f, 0.69f);

        /// <summary>고래의 숨구멍 자리(몸통 중심 기준).</summary>
        public static readonly Vector3 WhaleBlowhole = new Vector3(0f, 0.98f, 4.35f);

        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int ModeId = Shader.PropertyToID("_Mode");
        private static readonly int PivotId = Shader.PropertyToID("_Pivot");
        private static readonly int WaveId = Shader.PropertyToID("_Wave");
        private static readonly int SpanId = Shader.PropertyToID("_Span");
        private static readonly int JawId = Shader.PropertyToID("_Jaw");
        private static readonly int ExtraId = Shader.PropertyToID("_Extra");

        private const float PhaseWrap = Mathf.PI * 40f;

        private Rig rig;
        private Material body;
        private Material detail;
        private float phase;
        private float breath;

        /// <summary>모델을 만들어 parent 아래에 붙인다. 원점은 몸통 중심이다. 셰이더나 모델이 없으면 null.</summary>
        public static DeepCreatureVisual Create(Transform parent, DeepCreature kind)
        {
            Rig rig = Rigs[(int)kind];
            var shader = Resources.Load<Shader>("Shaders/MGBossCreature");
            var color = Resources.Load<Texture2D>("Textures/" + rig.name);
            if (shader == null || !shader.isSupported || color == null)
                return null;

            Mesh bodyMesh = null, detailMesh = null;
            foreach (Mesh mesh in Resources.LoadAll<Mesh>("Models/" + rig.name))
            {
                if (mesh.name.StartsWith("fin", System.StringComparison.OrdinalIgnoreCase))
                    detailMesh = mesh;
                else
                    bodyMesh = mesh;
            }
            if (bodyMesh == null)
                return null;

            var go = new GameObject("Deep" + kind);
            go.transform.SetParent(parent, false);
            var visual = go.AddComponent<DeepCreatureVisual>();
            visual.rig = rig;
            visual.body = NewMaterial(shader, rig, color, Resources.Load<Texture2D>("Textures/" + rig.name + "_n"), rig.smoothness);
            visual.detail = NewMaterial(shader, rig, Resources.Load<Texture2D>("Textures/boss_detail"), null, 0.72f);
            MeshRenderer first = visual.AddPart("Body", bodyMesh, visual.body);
            if (detailMesh != null)
                visual.AddPart("Detail", detailMesh, visual.detail);
            else if (bodyMesh.subMeshCount >= 2)
                first.sharedMaterials = new[] { visual.body, visual.detail };
            visual.Swim(0f, 0f, 1f, 0f);
            return visual;
        }

        private static Material NewMaterial(Shader shader, Rig rig, Texture color, Texture normal, float smoothness)
        {
            var material = new Material(shader) { name = StructureVisualBuilder.RuntimeMaterialPrefix + rig.name };
            if (color != null)
                material.SetTexture(BaseMapId, color);
            if (normal != null)
                material.SetTexture(BumpMapId, normal);
            material.SetFloat(SmoothnessId, smoothness);
            material.SetFloat(ModeId, rig.mode);
            material.SetVector(PivotId, rig.pivot);
            material.SetVector(SpanId, rig.span);
            return material;
        }

        private MeshRenderer AddPart(string label, Mesh mesh, Material material)
        {
            var renderer = StructureVisualBuilder.CreateMeshPart(transform, label, mesh, -rig.pivot, Vector3.one,
                Quaternion.identity, material).GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            // 정점이 메시 밖으로 나가므로 넓혀 둔다.
            Bounds bounds = mesh.bounds;
            bounds.Expand(bounds.size.z * 0.35f);
            renderer.localBounds = bounds;
            return renderer;
        }

        /// <summary>
        /// 헤엄을 dt만큼 진행한다. rate는 물결의 빠르기(rad/s), strength는 물결 크기 배율, bend는 몸의 휨
        /// (고래는 꼬리를 위로 드는 m, 물고기는 옆으로 휘는 m).
        /// </summary>
        public void Swim(float dt, float rate, float strength, float bend)
        {
            if (body == null)
                return;
            phase = Mathf.Repeat(phase + rate * dt, PhaseWrap);
            breath = Mathf.Repeat(breath + 0.8f * dt, PhaseWrap);
            var wave = new Vector4(phase, rig.amplitude * strength, rig.waveNumber, breath);
            Vector4 extra = rig.extra;
            extra.x = bend;
            Push(body, wave, extra);
            Push(detail, wave, extra);
        }

        private void Push(Material material, Vector4 wave, Vector4 extra)
        {
            material.SetVector(WaveId, wave);
            material.SetVector(ExtraId, extra);
            material.SetVector(JawId, rig.jaw);
        }

        private void OnDestroy()
        {
            Destroy(body);
            Destroy(detail);
        }
    }
}
