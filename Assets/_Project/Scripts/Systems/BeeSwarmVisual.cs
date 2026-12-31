using UnityEngine;
using UnityEngine.Rendering;

namespace MakeGame.Systems
{
    /// <summary>
    /// 벌떼의 겉모습. 줄무늬와 날개가 있는 벌을 한 마리씩 제 길로 날리고, 무리 하나를 드로우콜 하나로 그린다.
    /// 규칙, 체력, 이동, 판정은 HazardSource와 HazardBrain이 그대로 맡고 여기서는 보이는 것만 만든다.
    /// </summary>
    public class BeeSwarmVisual : MonoBehaviour
    {
        private const int Count = 60;
        private const float DrawDistance = 45f;
        private const float Spread = 0.42f;          // 무리의 반지름(m)
        private const float WingRate = 61f;          // 프레임마다 날개 자리가 달라져 흐릿하게 떨려 보인다
        private const string ModelPath = "Models/critter_bee";

        private static readonly int PoseId = Shader.PropertyToID("_MGPose");
        private static Mesh mesh;
        private static Material material;

        private readonly Matrix4x4[] matrices = new Matrix4x4[Count];
        private readonly Vector4[] poses = new Vector4[Count];
        private MaterialPropertyBlock block;
        private HazardSource hazard;
        private HazardBrain brain;
        private float clock;
        private float loose = 1f;                    // 무리가 벌어진 정도

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            mesh = null;
            material = null;
        }

        /// <summary>벌떼에 붙인다. 모델이나 셰이더를 쓸 수 없으면 false이고 손대지 않는다.</summary>
        public static bool TryAttach(GameObject body)
        {
            if (!LoadLook())
                return false;
            if (body.GetComponent<BeeSwarmVisual>() == null)
                body.AddComponent<BeeSwarmVisual>();
            return true;
        }

        private static bool LoadLook()
        {
            if (mesh != null && material != null)
                return true;
            Shader shader = Resources.Load<Shader>("Shaders/MGCritter");
            Mesh[] meshes = Resources.LoadAll<Mesh>(ModelPath);
            if (shader == null || !shader.isSupported || !SystemInfo.supportsInstancing || meshes.Length == 0)
                return false;
            mesh = meshes[0];
            material = new Material(shader) { name = StructureVisualBuilder.RuntimeMaterialPrefix + "Bee", enableInstancing = true };
            material.SetFloat("_Kind", 1f);          // 나비와 같은 날갯짓
            var wing = new Color(0.78f, 0.80f, 0.80f);
            material.SetColor("_Color0", wing);
            material.SetColor("_Color0B", wing);
            material.SetColor("_Color0C", wing);
            material.SetColor("_Color1", new Color(0.86f, 0.55f, 0.10f));
            material.SetColor("_Color2", new Color(0.07f, 0.05f, 0.04f));
            material.SetColor("_Color3", new Color(0.05f, 0.04f, 0.035f));
            material.SetFloat("_Smoothness", 0.3f);
            return true;
        }

        private void Start()
        {
            hazard = GetComponent<HazardSource>();
            brain = GetComponent<HazardBrain>();
            block = new MaterialPropertyBlock();
            clock = Mathf.Abs(transform.position.x * 3.1f + transform.position.z * 1.7f) % 50f;
        }

        private void LateUpdate()
        {
            Camera view = Camera.main;
            if (view == null || WildlifeCritters.Hidden || (hazard != null && !hazard.IsActive && !hazard.IsDying) || !LoadLook())
                return;
            Vector3 center = transform.position;
            if ((center - view.transform.position).sqrMagnitude > DrawDistance * DrawDistance)
                return;
            if (block == null)
                block = new MaterialPropertyBlock();     // 플레이 중 다시 컴파일하면 사라진다

            // 화가 나면 빨라지며 뭉치고, 맞거나 쓰러지면 흩어진다.
            float anger = brain != null ? brain.Menace : 0f;
            bool scatter = hazard != null && (hazard.IsDying || hazard.IsStaggered);
            loose = Mathf.MoveTowards(loose, scatter ? 2.4f : Mathf.Lerp(1f, 0.72f, anger), Time.deltaTime * (scatter ? 5f : 1.2f));
            clock += Time.deltaTime * Mathf.Lerp(1f, 1.7f, anger);

            for (int i = 0; i < Count; i++)
            {
                Vector3 at = Path(i, clock);
                Vector3 ahead = Path(i, clock + 0.03f) - at;
                ahead.y *= 0.4f;                         // 벌은 오르내릴 때도 몸을 크게 세우지 않는다
                Quaternion turn = ahead.sqrMagnitude > 1e-8f ? Quaternion.LookRotation(ahead) * Quaternion.Euler(-12f, 0f, 0f) : Quaternion.identity;
                float size = 1.45f + 0.40f * Fraction(i * 0.7548777f);
                matrices[i] = Matrix4x4.TRS(center + at * (Spread * loose), turn, Vector3.one * size);
                poses[i] = new Vector4(clock * WingRate + i * 2.4f, 1f, Fraction(i * 0.5698403f), 0f);
            }
            block.SetVectorArray(PoseId, poses);
            var rparams = new RenderParams(material)
            {
                worldBounds = new Bounds(center, Vector3.one * 3f),
                matProps = block,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = true,
            };
            Graphics.RenderMeshInstanced(rparams, mesh, 0, matrices, Count);
        }

        /// <summary>한 마리가 도는 길(반지름 약 1). 느린 큰 고리에 빠른 흔들림을 더하고, 가운데일수록 촘촘하다.</summary>
        private static Vector3 Path(int i, float time)
        {
            float a = Fraction(i * 0.618034f), b = Fraction(i * 0.7548777f), c = Fraction(i * 0.5698403f);
            float reach = Mathf.Lerp(0.25f, 1.15f, a * a);
            float pace = Mathf.Lerp(2.1f, 3.9f, b) * (i % 2 == 0 ? 1f : -1f);
            float p = c * Mathf.PI * 2f;
            return new Vector3(
                reach * Mathf.Sin(time * pace + p) + 0.16f * Mathf.Sin(time * 7.3f + p * 3f),
                reach * 0.75f * Mathf.Sin(time * pace * 0.63f + p * 2f) + 0.12f * Mathf.Sin(time * 8.9f + p),
                reach * Mathf.Cos(time * pace * 0.87f + p) + 0.16f * Mathf.Cos(time * 6.1f + p * 5f));
        }

        private static float Fraction(float value) => value - Mathf.Floor(value);
    }
}
