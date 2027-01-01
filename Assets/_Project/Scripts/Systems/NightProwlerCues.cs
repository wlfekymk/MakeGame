using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 밤손님이 다가오는 것을 알아챌 단서. 플레이어를 바라보는 눈이 어둠 속에서 빛나고, 움직이는 동안에는
    /// 풀숲 스치는 소리가, 이따금 그 짐승의 소리가 그쪽에서 들린다. 보이고 들리기만 할 뿐 싸움에는 관계가 없다.
    /// </summary>
    [DefaultExecutionOrder(100)] // HazardBody가 이번 프레임의 자세를 넣은 뒤에 눈의 자리를 구한다
    public class NightProwlerCues : MonoBehaviour
    {
        /// <summary>눈빛 오브젝트의 이름.</summary>
        public const string GlintName = "ProwlerGlint";

        private const float GlintFadeStart = 30f;
        private const float GlintFadeEnd = 38f;
        /// <summary>멀어도 점으로 사라지지 않게 지키는 크기. 거리 1m마다 이만큼(m)이다.</summary>
        private const float GlintPerMeter = 0.017f;
        /// <summary>두 눈 사이의 아래 한도. 빛 크기의 이만큼은 떨어져야 두 점으로 읽힌다.</summary>
        private const float MinEyeGap = 0.95f;
        private const float HearDistance = 30f;
        private const float CallDistance = 26f;
        private const float MovingSpeed = 0.25f;

        private static Mesh quad;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private HazardSource hazard;
        private WildlifeVisual model;
        private Transform glints;
        private readonly Transform[] eyes = new Transform[2];
        private Material material;
        private Vector3 eye;          // 선 자세 조형 좌표의 오른눈(m). 왼눈은 x만 반대다
        private float eyeSize;
        private Color color;
        private CombatSound call;
        private float callPitch;
        private float stepTimer;
        private float callTimer;
        private Vector3 lastPosition;
        private float speed;

        /// <summary>밤손님에게 단서를 붙인다.</summary>
        public static void Attach(HazardSource hazard)
        {
            if (hazard == null || hazard.GetComponent<NightProwlerCues>() != null)
                return;
            var cues = hazard.gameObject.AddComponent<NightProwlerCues>();
            cues.hazard = hazard;
            cues.Choose(hazard.hazardType);
        }

        // 눈의 자리는 hazard_* 모델의 눈 조각에서 잰 값이다. 모델을 다시 만들면 함께 고칠 것.
        private void Choose(HazardType type)
        {
            switch (type)
            {
                case HazardType.Scorpion:
                    Set(new Vector3(0.010f, 0.108f, 0.107f), 0.04f, new Color(1f, 0.34f, 0.78f), CombatSound.Clack, 1.15f);
                    break;
                case HazardType.VenomousSnake:
                    Set(new Vector3(0.026f, 0.191f, 0.661f), 0.035f, new Color(0.62f, 1f, 0.50f), CombatSound.Hiss, 0.9f);
                    break;
                default:
                    Set(new Vector3(0.045f, 1.690f, 0.118f), 0.06f, new Color(1f, 0.85f, 0.65f), CombatSound.Growl, 1.35f);
                    break;
            }
        }

        private void Set(Vector3 at, float size, Color tint, CombatSound sound, float pitch)
        {
            eye = at;
            eyeSize = size;
            color = tint;
            call = sound;
            callPitch = pitch;
        }

        private void Start()
        {
            model = GetComponentInChildren<WildlifeVisual>(true);
            lastPosition = transform.position;

            // 루트는 가로세로 배율이 다르고 HazardSource가 자식 렌더러를 한꺼번에 켜고 끄므로, 눈빛은 바깥에 따로 둔다.
            glints = new GameObject(GlintName).transform;
            material = new Material(EffectBuilder.GetParticleMaterial());
            for (int i = 0; i < eyes.Length; i++)
            {
                var go = new GameObject("Eye" + i);
                go.transform.SetParent(glints, false);
                go.AddComponent<MeshFilter>().sharedMesh = Quad();
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                eyes[i] = go.transform;
            }
            glints.gameObject.SetActive(false);
        }

        private void OnDisable()
        {
            if (glints != null)
                glints.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            if (glints != null)
                Destroy(glints.gameObject);
            if (material != null)
                Destroy(material);
        }

        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            bool alive = hazard != null && hazard.IsActive && !hazard.IsDying;
            ShowGlints(alive && NightRules.IsNight);
            if (dt <= 0f)
                return;

            Vector3 step = transform.position - lastPosition;
            lastPosition = transform.position;
            step.y = 0f;
            speed = Mathf.Lerp(speed, step.magnitude / dt, 1f - Mathf.Exp(-6f * dt));
            if (alive)
                MakeSounds(dt);
        }

        private void ShowGlints(bool wanted)
        {
            Camera camera = wanted && model != null ? Camera.main : null;
            float strength = 0f, distance = 0f;
            if (camera != null)
            {
                model.GetHeadPose(new Vector3(0f, eye.y, eye.z), out Vector3 head, out Vector3 look);
                Vector3 toCamera = camera.transform.position - head;
                distance = toCamera.magnitude;
                strength = GlintStrength(distance, Vector3.Dot(look, toCamera / Mathf.Max(distance, 0.01f)));
            }

            bool on = strength > 0.01f;
            if (glints.gameObject.activeSelf != on)
                glints.gameObject.SetActive(on);
            if (!on)
                return;

            material.SetColor(BaseColorId, new Color(color.r, color.g, color.b, strength));
            float size = Mathf.Max(eyeSize, Mathf.Min(distance, GlintFadeStart) * GlintPerMeter);
            model.GetHeadPose(eye, out Vector3 right, out _);
            model.GetHeadPose(new Vector3(-eye.x, eye.y, eye.z), out Vector3 left, out _);
            Vector3 middle = (right + left) * 0.5f;
            Vector3 toward = (camera.transform.position - middle).normalized;
            Vector3 half = EyeOffset((right - left) * 0.5f, toward, size * MinEyeGap * 0.5f);
            // 머리 겉면이나 바로 앞의 풀에 묻히지 않도록 보는 쪽으로 당긴다. 화면에서의 자리는 그대로다.
            middle += toward * Mathf.Clamp(distance * 0.05f, size * 0.5f, 1.2f);
            Quaternion turn = Quaternion.LookRotation(-toward);
            for (int i = 0; i < eyes.Length; i++)
            {
                eyes[i].SetPositionAndRotation(i == 0 ? middle + half : middle - half, turn);
                eyes[i].localScale = Vector3.one * size;
            }
        }

        /// <summary>
        /// 머리 가운데에서 한쪽 눈까지. 보는 쪽에서 least(m)보다 가까이 붙어 보이면 그만큼 벌린다.
        /// 옆을 보아 두 눈이 겹치면 수평으로 벌린다.
        /// </summary>
        public static Vector3 EyeOffset(Vector3 half, Vector3 toward, float least)
        {
            Vector3 seen = half - toward * Vector3.Dot(half, toward);
            float width = seen.magnitude;
            if (width >= least)
                return half;
            return (width > 0.002f ? seen / width : Vector3.Cross(Vector3.up, toward).normalized) * least;
        }

        /// <summary>눈빛의 세기(0~1). 이쪽을 볼수록 밝고, 등을 돌리거나 아주 멀면 보이지 않는다.</summary>
        public static float GlintStrength(float distance, float facing)
        {
            float look = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f, 0.55f, facing));
            float far = 1f - Mathf.InverseLerp(GlintFadeStart, GlintFadeEnd, distance);
            float near = Mathf.Lerp(0.35f, 1f, Mathf.InverseLerp(0.8f, 3f, distance));
            return look * far * near;
        }

        private void MakeSounds(float dt)
        {
            stepTimer -= dt;
            callTimer -= dt;
            Transform player = GroundWalker.FindPlayer();
            if (player == null)
                return;

            float distance = Vector3.Distance(player.position, transform.position);
            if (stepTimer <= 0f && speed > MovingSpeed && distance < HearDistance)
            {
                // 가까워질수록 잦아져, 보지 않고도 다가오는 것을 안다.
                stepTimer = Mathf.Lerp(1.1f, 2.8f, Mathf.InverseLerp(5f, HearDistance, distance)) * Random.Range(0.85f, 1.15f);
                CombatSounds.PlayAt(CombatSound.Rustle, transform.position, 0.8f);
            }
            if (callTimer <= 0f && distance < CallDistance)
            {
                callTimer = Random.Range(9f, 14f);
                CombatSounds.PlayAt(call, transform.position, 0.55f, callPitch);
            }
        }

        private static Mesh Quad()
        {
            if (quad != null)
                return quad;
            quad = new Mesh { name = "ProwlerGlintQuad", hideFlags = HideFlags.HideAndDontSave };
            quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(0.5f, -0.5f, 0f) };
            quad.uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
            quad.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            quad.RecalculateBounds();
            return quad;
        }
    }
}
