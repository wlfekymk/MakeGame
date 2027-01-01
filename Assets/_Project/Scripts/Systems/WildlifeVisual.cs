using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>섬과 바다에 사는 생물 모델 하나하나. 새는 나는 모습과 앉은 모습이 따로다. 뒤의 다섯은 위험 생물이다.</summary>
    public enum WildlifeModel
    {
        Deer, Boar, Goat, Monkey, Lizard, Turtle, Crocodile, GullFlying, GullSitting, MacawFlying, MacawSitting,
        Shark, GiantCrab, Viper, Scorpion, Cannibal
    }

    /// <summary>
    /// 생물 하나의 겉모습(메시·재질·자세). 움직임의 판단은 하지 않고, WildlifeAgent·WildlifeFlock·CrocodileBrain이
    /// 정한 자세 값을 MGWildlife 셰이더에 넣기만 한다. 콜라이더와 게임 규칙은 전혀 모른다.
    /// </summary>
    public class WildlifeVisual : MonoBehaviour
    {
        /// <summary>
        /// 모델별 수치. 좌표는 Tools/blender/units/wildlife_sculpt.py의 (위험 생물은 hazard_sculpt.py)의 조형 좌표(m)이고, offset은 그 스크립트가
        /// 찍는 WILD_RIG 줄의 값이다. **모델을 다시 구우면 offset을 옮겨 적을 것.**
        /// </summary>
        private struct Rig
        {
            public string name;
            public Vector3 offset;
            public float ground;          // 조형 좌표에서 땅의 높이. 대부분 0이고 배가 낮은 파충류만 다르다
            public int mode;              // 0 네발 / 1 파충류 / 2 나는 새 / 3 게와 전갈 / 4 사람
            public Vector4 legs;          // 셰이더 _Legs
            public float swing, lift;     // 다리 진폭(rad), 발 드는 높이(m). 새는 날갯짓 진폭, 날개 처짐각
            public float stride;          // 위상 한 바퀴(2π)에 나아가는 거리(m)
            public Vector3 neck;          // 목 뿌리 y, z, 휘는 길이
            public Vector2 neckDirection; // 목이 뻗은 방향(y, z)
            public Vector3 tail;          // 꼬리 시작 z, 길이, 가장 낮은 y
            public float tailSway;
            public Vector4 spine;         // 몸 물결 진폭, 파수, 앞쪽 비율, 다리가 시작되는 x
            public Vector3 jaw;           // 경첩 y, z, 벌린 각(도). 게는 집게 경계선과 뿌리 높이, 사람은 창을 쥔 손의 자리
            public float strike;          // 위협할 때 꼬리와 머리가 움직이는 각(도). 게와 전갈은 집게도 함께 든다
            public float restWave;        // 가만히 있을 때 남는 몸 물결의 비율
            public float smoothness;
        }

        /// <summary>WildlifeModel 순서와 같다.</summary>
        private static readonly Rig[] Rigs =
        {
            new Rig { name = "wild_deer", offset = new Vector3(0f, 0.0003f, -0.1139f), legs = new Vector4(0.57f, 0.376f, -0.472f, 0.07f),
                swing = 0.46f, lift = 0.10f, stride = 1.05f, neck = new Vector3(0.88f, 0.40f, 0.30f), neckDirection = new Vector2(0.80f, 0.60f),
                tail = new Vector3(-0.61f, 0.12f, 0.70f), tailSway = 0.03f, smoothness = 0.22f },
            new Rig { name = "wild_boar", offset = new Vector3(0f, 0.0110f, -0.1373f), legs = new Vector4(0.33f, 0.361f, -0.381f, 0.05f),
                swing = 0.50f, lift = 0.06f, stride = 0.62f, neck = new Vector3(0.62f, 0.42f, 0.34f), neckDirection = new Vector2(-0.10f, 1.0f),
                tail = new Vector3(-0.62f, 0.12f, 0.30f), tailSway = 0.04f, smoothness = 0.20f },
            new Rig { name = "wild_goat", offset = new Vector3(0f, 0.0050f, -0.0838f), legs = new Vector4(0.39f, 0.329f, -0.381f, 0.05f),
                swing = 0.46f, lift = 0.08f, stride = 0.75f, neck = new Vector3(0.72f, 0.34f, 0.26f), neckDirection = new Vector2(0.80f, 0.60f),
                tail = new Vector3(-0.53f, 0.10f, 0.72f), tailSway = 0.03f, smoothness = 0.18f },
            new Rig { name = "wild_monkey", offset = new Vector3(0f, 0.0078f, 0.1080f), legs = new Vector4(0.275f, 0.181f, -0.181f, 0.035f),
                swing = 0.52f, lift = 0.05f, stride = 0.50f, neck = new Vector3(0.44f, 0.15f, 0.11f), neckDirection = new Vector2(0.65f, 0.76f),
                tail = new Vector3(-0.25f, 0.30f, 0.36f), tailSway = 0.07f, smoothness = 0.18f },
            new Rig { name = "wild_lizard", ground = 0.03f, offset = new Vector3(0f, -0.0086f, 0.1373f), mode = 1, legs = new Vector4(0f, 0.24f, -0.14f, 0.05f),
                swing = 0.55f, lift = 0.035f, stride = 0.46f, neck = new Vector3(0.20f, 0.36f, 0.22f), neckDirection = new Vector2(0.1f, 1f),
                tail = new Vector3(-0.30f, 0.75f, 0f), tailSway = 0.05f, spine = new Vector4(0.055f, 4.2f, 0.15f, 0.115f), jaw = new Vector3(0f, 9f, 0f), smoothness = 0.34f },
            new Rig { name = "wild_turtle", offset = new Vector3(0f, -0.0108f, -0.0808f), mode = 1, legs = new Vector4(0f, 0.27f, -0.34f, 0.06f),
                swing = 0.42f, lift = 0.05f, stride = 0.34f, neck = new Vector3(0.13f, 0.40f, 0.14f), neckDirection = new Vector2(0.1f, 1f),
                tail = new Vector3(-0.9f, 0.2f, 0f), spine = new Vector4(0f, 1f, 1f, 0.355f), jaw = new Vector3(0f, 9f, 0f), smoothness = 0.42f },
            new Rig { name = "wild_croc", ground = 0.08f, offset = new Vector3(0f, 0.0624f, 0.0320f), mode = 1, legs = new Vector4(0f, 0.60f, -0.50f, 0.07f),
                swing = 0.50f, lift = 0.07f, stride = 1.05f, neck = new Vector3(0.35f, 0.80f, 0.40f), neckDirection = new Vector2(0f, 1f),
                tail = new Vector3(-0.70f, 1.40f, 0f), tailSway = 0.12f, spine = new Vector4(0.12f, 2.1f, 0.12f, 0.36f), jaw = new Vector3(0.335f, 1.08f, 24f), smoothness = 0.38f },
            new Rig { name = "wild_gull_fly", offset = new Vector3(0f, 0.0621f, -0.0230f), mode = 2, legs = new Vector4(0.05f, 0.34f, 0.022f, 0.02f),
                swing = 0.62f, lift = 0.10f, smoothness = 0.22f },
            new Rig { name = "wild_gull_sit", offset = new Vector3(0f, 0.0004f, 0.0022f), legs = new Vector4(0.13f, 1f, 0f, 0.02f),
                swing = 0.45f, lift = 0.015f, stride = 0.16f, neck = new Vector3(0.24f, 0.075f, 0.07f), neckDirection = new Vector2(0.85f, 0.53f),
                tail = new Vector3(-0.9f, 0.2f, 0f), smoothness = 0.22f },
            new Rig { name = "wild_macaw_fly", offset = new Vector3(0f, 0.0560f, 0.2878f), mode = 2, legs = new Vector4(0.05f, 0.24f, 0.020f, 0.02f),
                swing = 0.75f, lift = 0.05f, smoothness = 0.28f },
            new Rig { name = "wild_macaw_sit", offset = new Vector3(0f, 0.4872f, 0.0778f), legs = new Vector4(-9f, 0f, 0f, 0.02f),
                stride = 1f, neck = new Vector3(0.26f, 0.02f, 0.06f), neckDirection = new Vector2(1f, 0.1f),
                tail = new Vector3(-9f, 0.2f, 0f), smoothness = 0.28f },
            new Rig { name = "hazard_shark", offset = new Vector3(0f, 0.2933f, 0.0091f), mode = 1, legs = new Vector4(0f, 0f, 0f, 1f),
                stride = 1.9f, neck = new Vector3(0f, 0.70f, 0.50f), neckDirection = new Vector2(0f, 1f),
                tail = new Vector3(-0.60f, 0.80f, 0f), tailSway = 0.02f, spine = new Vector4(0.17f, 2.4f, 0.08f, 99f), restWave = 0.55f,
                jaw = new Vector3(-0.052f, 0.945f, 17f), strike = -10f, smoothness = 0.46f },
            new Rig { name = "hazard_crab", offset = new Vector3(0f, -0.0180f, -0.4574f), mode = 3, legs = new Vector4(0.15f, 0.37f, 0.38f, 1.35f),
                swing = 0.15f, lift = 0.13f, stride = 0.75f, neck = new Vector3(99f, -99f, 1f), neckDirection = new Vector2(1f, 0f),
                tail = new Vector3(0f, 1f, 0f), spine = new Vector4(0f, 1f, 1f, 0.82f), jaw = new Vector3(0.27f, 0.36f, 0.42f), strike = 26f, smoothness = 0.36f },
            new Rig { name = "hazard_snake", offset = new Vector3(0f, 0.0033f, -0.0223f), mode = 1, legs = new Vector4(0f, 0f, 0f, 1f),
                stride = 0.74f, neck = new Vector3(0.045f, 0.42f, 0.16f), neckDirection = new Vector2(0.55f, 0.83f),
                tail = new Vector3(-0.40f, 0.30f, 0f), spine = new Vector4(0.115f, 8.5f, 0.28f, 99f), restWave = 1f,
                jaw = new Vector3(0f, 9f, 0f), strike = -16f, smoothness = 0.40f },
            new Rig { name = "hazard_scorpion", offset = new Vector3(0f, -0.0018f, -0.0238f), mode = 3, legs = new Vector4(0.045f, 0.60f, 0.44f, 0.165f),
                swing = 0.030f, lift = 0.026f, stride = 0.15f, neck = new Vector3(0.115f, -0.215f, 0.20f), neckDirection = new Vector2(1f, 0f),
                tail = new Vector3(0f, 1f, 0f), tailSway = 0.012f, spine = new Vector4(0f, 1f, 1f, 0.066f), jaw = new Vector3(0.10f, 0.33f, 0.075f), strike = 24f, smoothness = 0.56f },
            new Rig { name = "hazard_cannibal", offset = new Vector3(0f, -0.0032f, -0.0507f), mode = 4, legs = new Vector4(0.93f, 0.51f, 1.43f, 0.245f),
                swing = 0.50f, lift = 0.10f, stride = 1.35f, neck = new Vector3(1.50f, 0f, 0.08f), neckDirection = new Vector2(1f, 0f),
                tail = new Vector3(0f, 1f, 0f), spine = new Vector4(0f, 1f, 1f, 1f), jaw = new Vector3(0.300f, 1.182f, 0.250f), smoothness = 0.18f },
        };

        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int ModeId = Shader.PropertyToID("_Mode");
        private static readonly int PivotId = Shader.PropertyToID("_Pivot");
        private static readonly int GaitId = Shader.PropertyToID("_Gait");
        private static readonly int LegsId = Shader.PropertyToID("_Legs");
        private static readonly int NeckId = Shader.PropertyToID("_Neck");
        private static readonly int LookId = Shader.PropertyToID("_Look");
        private static readonly int TailId = Shader.PropertyToID("_Tail");
        private static readonly int JawId = Shader.PropertyToID("_Jaw");
        private static readonly int SpineId = Shader.PropertyToID("_Spine");

        /// <summary>걸음 위상을 되감는 주기(2π의 배수).</summary>
        private const float PhaseWrap = Mathf.PI * 40f;

        private static int lastBuildFrame = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => lastBuildFrame = -1;

        /// <summary>
        /// 이번 프레임에 겉모습을 만들어도 되면 true. 섬에 다가갈 때 텍스처 읽기가 한 프레임에 몰려 멈칫하지
        /// 않도록 한 프레임에 한 마리만 만든다.
        /// </summary>
        public static bool ClaimBuildFrame()
        {
            if (lastBuildFrame == Time.frameCount)
                return false;
            lastBuildFrame = Time.frameCount;
            return true;
        }

        // 가까운 모델, 눈·이빨, 그림자를 보여 주는 거리(m). 멀리서는 삼각형이 1/6인 모델로 바꾼다.
        private const float NearDistance = 26f;
        private const float DetailDistance = 40f;
        private const float ShadowDistance = 45f;
        private const float SwitchMargin = 2f;     // 경계에서 앞뒤로 움직일 때 번갈아 바뀌지 않게 한다

        private Rig rig;
        private MeshRenderer bodyPart;
        private MeshRenderer detailPart;
        private MeshRenderer farPart;
        private bool isFar;
        private Material bodyMaterial;
        private Material detailMaterial;
        private float phase;
        private float idle;
        private float gait;        // 0 서 있음 ~ 1 걷거나 뛰는 중
        private float neckPitch;
        private float neckYaw;
        private float jaw;
        private float strike;      // 0 가만히 ~ 1 덤비려는 자세

        /// <summary>이 모델을 만들 수 있는가. 셰이더·모델·텍스처 중 하나라도 없으면 false다(실패를 기억해 두지 않는다).</summary>
        public static bool IsReady(WildlifeModel model)
        {
            string name = Rigs[(int)model].name;
            Shader shader = Resources.Load<Shader>("Shaders/MGWildlife");
            return shader != null && shader.isSupported
                && Resources.Load<Texture2D>("Textures/" + name) != null
                && Resources.LoadAll<Mesh>("Models/" + name).Length > 0;
        }

        /// <summary>
        /// 모델을 만들어 parent 아래에 붙인다. 발바닥이 parent의 원점(새가 날 때는 몸 중심)에 온다.
        /// 재료가 없으면 null을 돌려주고 아무것도 만들지 않는다.
        /// </summary>
        /// <param name="tint">개체마다 조금씩 다른 털빛. 흰색이면 텍스처 그대로다.</param>
        public static WildlifeVisual Create(Transform parent, WildlifeModel model, Color tint, float phaseSeed)
        {
            if (!IsReady(model))
                return null;

            Rig rig = Rigs[(int)model];
            Shader shader = Resources.Load<Shader>("Shaders/MGWildlife");
            Mesh body = null;
            Mesh detail = null;
            foreach (Mesh mesh in Resources.LoadAll<Mesh>("Models/" + rig.name))
            {
                if (mesh.name.StartsWith("fin", System.StringComparison.OrdinalIgnoreCase))
                    detail = mesh;
                else
                    body = mesh;
            }
            if (body == null)
                return null;

            var go = new GameObject("Visual_" + model);
            go.transform.SetParent(parent, false);
            var visual = go.AddComponent<WildlifeVisual>();
            visual.rig = rig;
            visual.phase = phaseSeed * 6.28f;
            visual.idle = phaseSeed * 17f;
            visual.jaw = -rig.jaw.z + 2f;
            visual.bodyMaterial = visual.CreateMaterial(shader, "Wild", rig.name, rig.smoothness);
            visual.bodyMaterial.SetColor(BaseColorId, tint);
            visual.detailMaterial = visual.CreateMaterial(shader, "WildDetail", "boss_detail", 0.75f);

            if (detail != null)
            {
                visual.bodyPart = visual.AddPart("Body", body, visual.bodyMaterial, true);
                visual.detailPart = visual.AddPart("Detail", detail, visual.detailMaterial, false);
            }
            else
            {
                MeshRenderer merged = visual.AddPart("Body", body, visual.bodyMaterial, true);
                if (body.subMeshCount >= 2)
                    merged.sharedMaterials = new[] { visual.bodyMaterial, visual.detailMaterial };
                visual.bodyPart = merged;
            }

            // 먼 모델은 조형 좌표와 UV가 같아 같은 재질을 그대로 쓴다. 없으면 늘 가까운 모델로 그린다.
            Mesh[] far = Resources.LoadAll<Mesh>("Models/" + rig.name + "_far");
            if (far.Length > 0)
            {
                visual.farPart = visual.AddPart("Far", far[0], visual.bodyMaterial, true);
                visual.farPart.enabled = false;
            }
            visual.Push();
            return visual;
        }

        /// <summary>보는 거리에 맞는 모습으로 바꾼다. 움직이는 쪽이 매번 불러도 되고, 바뀔 때만 일한다.</summary>
        public void SetDistance(float distance)
        {
            if (bodyPart == null)
                return;
            bool wantFar = farPart != null && distance > (isFar ? NearDistance - SwitchMargin : NearDistance);
            // 위험 생물이 다시 나타날 때 HazardSource가 자식 렌더러를 모두 켜므로, 바뀔 때만이 아니라 매번 맞춘다.
            isFar = wantFar;
            if (bodyPart.enabled == isFar)
                bodyPart.enabled = !isFar;
            if (farPart != null && farPart.enabled != isFar)
                farPart.enabled = isFar;
            if (detailPart != null)
            {
                bool wantDetail = distance < (detailPart.enabled ? DetailDistance + SwitchMargin : DetailDistance);
                if (detailPart.enabled != wantDetail)
                    detailPart.enabled = wantDetail;
            }
            MeshRenderer shown = isFar ? farPart : bodyPart;
            bool shaded = shown.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off;
            bool wantShadow = distance < (shaded ? ShadowDistance + SwitchMargin : ShadowDistance);
            if (shaded != wantShadow)
                shown.shadowCastingMode = wantShadow
                    ? UnityEngine.Rendering.ShadowCastingMode.On
                    : UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private Material CreateMaterial(Shader shader, string label, string texture, float smoothness)
        {
            var material = new Material(shader) { name = StructureVisualBuilder.RuntimeMaterialPrefix + label };
            material.SetTexture(BaseMapId, Resources.Load<Texture2D>("Textures/" + texture));
            var normal = Resources.Load<Texture2D>("Textures/" + texture + "_n");
            if (normal != null)
                material.SetTexture(BumpMapId, normal);
            material.SetFloat(SmoothnessId, smoothness);
            material.SetFloat(ModeId, rig.mode);
            material.SetVector(PivotId, rig.offset);
            material.SetVector(LegsId, rig.legs);
            material.SetVector(SpineId, rig.spine);
            return material;
        }

        private MeshRenderer AddPart(string label, Mesh mesh, Material material, bool shadow)
        {
            GameObject part = StructureVisualBuilder.CreateMeshPart(transform, label, mesh, -rig.offset + Vector3.down * rig.ground, Vector3.one,
                Quaternion.identity, material);
            var renderer = part.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = shadow
                ? UnityEngine.Rendering.ShadowCastingMode.On
                : UnityEngine.Rendering.ShadowCastingMode.Off;

            // 다리와 날개가 메시 경계 밖으로 나간다. 넓혀 두지 않으면 화면 가장자리에서 몸이 사라진다.
            Bounds bounds = mesh.bounds;
            bounds.Expand(rig.mode == 2 ? new Vector3(0.1f, 1.4f, 0.1f) : Vector3.one * 0.6f);
            renderer.localBounds = bounds;
            return renderer;
        }

        /// <summary>
        /// 땅 위 생물의 한 프레임. 걸음 위상은 실제로 나아간 거리로 돌려 발이 미끄러지지 않게 한다.
        /// </summary>
        /// <param name="speed">이번 프레임의 속력(m/s).</param>
        /// <param name="pitch">고개 숙임(도, +가 아래).</param>
        /// <param name="yaw">고개 돌림(도, +가 오른쪽).</param>
        /// <param name="jawOpen">입 벌림 0~1(턱이 있는 모델만).</param>
        public void PoseGround(float dt, float speed, float pitch, float yaw, float jawOpen)
        {
            if (dt <= 0f || bodyMaterial == null)
                return;

            float cycle = Mathf.Max(rig.stride, 0.05f);
            // 뛸 때는 보폭이 늘어난다. 늘리지 않으면 다리가 셀 수 없이 빨리 돈다.
            float reach = 1f + 0.45f * Mathf.Max(0f, speed / (cycle * 1.6f) - 1f);
            phase = Mathf.Repeat(phase + speed / (cycle * reach) * 6.2832f * dt, PhaseWrap);
            idle = Mathf.Repeat(idle + (1.6f + speed * 0.6f) * dt, PhaseWrap);
            gait = Mathf.MoveTowards(gait, Mathf.Clamp01(speed / (cycle * 0.5f)) * Mathf.Min(reach, 1.35f), 5f * dt);
            float follow = 1f - Mathf.Exp(-4f * dt);
            neckPitch = Mathf.Lerp(neckPitch, pitch, follow);
            float reachYaw = rig.mode == 1 || rig.mode == 3 ? 26f : 55f;    // 목이 짧은 파충류는 조금만 돌린다
            neckYaw = Mathf.Lerp(neckYaw, Mathf.Clamp(yaw, -reachYaw, reachYaw), follow);
            jaw = Mathf.MoveTowards(jaw, Mathf.Lerp(-rig.jaw.z + 1f, 3f, jawOpen), 170f * dt);
            Push();
        }

        /// <summary>
        /// 위험 생물의 한 프레임. 걸음은 PoseGround와 같고, threat(0~1)만큼 집게와 꼬리를 들거나 창을 겨누거나 입을 벌린다.
        /// 보이는 자세일 뿐 피해나 판정과는 관계가 없다.
        /// </summary>
        public void PoseHazard(float dt, float speed, float yaw, float threat)
        {
            if (dt <= 0f)
                return;
            strike = Mathf.MoveTowards(strike, Mathf.Clamp01(threat), 2.6f * dt);
            PoseGround(dt, speed, rig.mode == 1 ? rig.strike * strike : 0f, yaw, strike);
        }

        /// <summary>
        /// 머리에 붙은 한 점이 지금 자세에서 놓인 자리와 머리가 향한 방향(월드). 몸은 셰이더가 휘므로 MGWildlife의
        /// MGNeck, MGSpine, MGBiped와 같은 식으로 구한다. 셰이더의 식을 바꾸면 여기도 함께 고칠 것.
        /// 뱀과 사람의 고개, 뱀의 몸 물결만 따르고 나머지 종류는 몸 전체의 움직임만 따른다.
        /// </summary>
        /// <param name="rest">선 자세의 조형 좌표(m).</param>
        public void GetHeadPose(Vector3 rest, out Vector3 position, out Vector3 forward)
        {
            Vector3 p = rest;
            Vector3 ahead = Vector3.forward;
            if (rig.mode == 1 || rig.mode == 4)
            {
                float weight, pivotZ = rig.neck.y;
                if (rig.mode == 1)
                {
                    float along = (p.y - rig.neck.x) * rig.neckDirection.x + (p.z - rig.neck.y) * rig.neckDirection.y;
                    weight = Mathf.SmoothStep(0f, 1f, along / Mathf.Max(rig.neck.z, 0.01f));
                    float pitch = neckPitch * Mathf.Deg2Rad * weight;
                    Vector2 bent = Turn(new Vector2(p.y - rig.neck.x, p.z - rig.neck.y), pitch);
                    p.y = rig.neck.x + bent.x;
                    p.z = rig.neck.y + bent.y;
                    Vector2 tilted = Turn(new Vector2(0f, 1f), pitch);
                    ahead = new Vector3(0f, tilted.x, tilted.y);
                }
                else
                {
                    weight = Mathf.SmoothStep(0f, 1f, (p.y - rig.neck.x) / Mathf.Max(rig.neck.z, 0.01f));
                }

                float yaw = -neckYaw * Mathf.Deg2Rad * weight;
                Vector2 swung = Turn(new Vector2(p.x, p.z - pivotZ), yaw);
                p.x = swung.x;
                p.z = pivotZ + swung.y;
                Vector2 facing = Turn(new Vector2(ahead.x, ahead.z), yaw);
                ahead = new Vector3(facing.x, ahead.y, facing.y);
            }

            if (rig.mode == 1)
            {
                // 머리는 물결이 가장 약한 앞쪽 끝이다. 단면을 휜 중심선에 수직으로 다시 세우는 것까지 셰이더와 같다.
                float slope = (HeadWave(p.z + 0.02f) - HeadWave(p.z - 0.02f)) * 25f;
                float inverse = 1f / Mathf.Sqrt(1f + slope * slope);
                float x = p.x, aheadX = ahead.x, aheadZ = ahead.z;
                p.x = HeadWave(p.z) + inverse * x;
                p.z -= slope * inverse * x;
                ahead.x = inverse * aheadX + slope * inverse * aheadZ;
                ahead.z = -slope * inverse * aheadX + inverse * aheadZ;
            }

            position = transform.TransformPoint(p + Vector3.down * rig.ground);
            forward = transform.TransformDirection(ahead).normalized;
        }

        /// <summary>몸 물결이 그 z에서 중심선을 옆으로 미는 거리(m).</summary>
        private float HeadWave(float z)
        {
            float head = rig.neck.y + rig.neck.z;
            float t = Mathf.Clamp01((head - z) / (head - rig.tail.x + Mathf.Max(rig.tail.y, 0.01f)));
            return rig.spine.x * Mathf.Max(Mathf.Min(gait, 1f), rig.restWave) * (rig.spine.z + (1f - rig.spine.z) * t)
                * Mathf.Sin(rig.spine.y * z + phase) + rig.tailSway * t * t * Mathf.Sin(idle);
        }

        /// <summary>셰이더의 MGTurn.</summary>
        private static Vector2 Turn(Vector2 v, float angle)
        {
            float s = Mathf.Sin(angle), c = Mathf.Cos(angle);
            return new Vector2(v.x * c - v.y * s, v.y * c + v.x * s);
        }

        /// <summary>나는 새의 한 프레임. effort 0이면 활공, 1이면 힘껏 퍼덕인다.</summary>
        public void PoseFlight(float dt, float effort, float beatsPerSecond)
        {
            if (dt <= 0f || bodyMaterial == null)
                return;
            phase = Mathf.Repeat(phase + beatsPerSecond * Mathf.Lerp(0.35f, 1f, effort) * 6.2832f * dt, PhaseWrap);
            gait = Mathf.MoveTowards(gait, Mathf.Lerp(0.07f, 1f, effort), 2.5f * dt);
            Push();
        }

        private void Push()
        {
            bool flying = rig.mode == 2;
            var gaitVector = new Vector4(phase, rig.swing * gait, flying ? rig.lift : rig.lift * gait, idle);
            var neckVector = new Vector4(rig.neck.x, rig.neck.y, Mathf.Max(rig.neck.z, 0.01f), neckPitch * Mathf.Deg2Rad);
            var look = new Vector4(rig.neckDirection.x, rig.neckDirection.y, neckYaw * Mathf.Deg2Rad, Mathf.Sin(idle) * 0.018f);
            var tail = new Vector4(rig.tail.x, Mathf.Max(rig.tail.y, 0.01f), rig.tail.z, rig.tailSway);
            var jawVector = new Vector4(rig.jaw.x, rig.jaw.y, rig.jaw.z * 0.5f * Mathf.Deg2Rad, jaw * Mathf.Deg2Rad);
            var spine = new Vector4(rig.spine.x * Mathf.Max(Mathf.Min(gait, 1f), rig.restWave), rig.spine.y, rig.spine.z, rig.spine.w);
            if (rig.mode == 3)
            {
                neckVector.w = rig.strike * strike * Mathf.Deg2Rad;
                jawVector = new Vector4(rig.jaw.x, rig.jaw.y, rig.jaw.z, rig.strike * strike * Mathf.Deg2Rad);
            }
            else if (rig.mode == 4)
            {
                jawVector = new Vector4(rig.jaw.x, rig.jaw.y, rig.jaw.z, strike);
            }
            Apply(bodyMaterial, gaitVector, neckVector, look, tail, jawVector, spine);
            if (detailPart == null || detailPart.enabled)
                Apply(detailMaterial, gaitVector, neckVector, look, tail, jawVector, spine);
        }

        private static void Apply(Material material, Vector4 gaitVector, Vector4 neckVector, Vector4 look, Vector4 tail,
            Vector4 jawVector, Vector4 spine)
        {
            material.SetVector(GaitId, gaitVector);
            material.SetVector(NeckId, neckVector);
            material.SetVector(LookId, look);
            material.SetVector(TailId, tail);
            material.SetVector(JawId, jawVector);
            material.SetVector(SpineId, spine);
        }

        private void OnDestroy()
        {
            Destroy(bodyMaterial);
            Destroy(detailMaterial);
        }
    }
}
