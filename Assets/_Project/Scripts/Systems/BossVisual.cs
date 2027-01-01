using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 보스의 겉모습(재질과 움직임)만 맡는 컴포넌트. BossCreature가 모델 컨테이너("BossModel")에 붙인다.
    ///
    /// 보스는 뼈대가 없는 메시라 움직임은 MGBossCreature 셰이더의 정점 변형이 만들고, 이 클래스는 매 프레임
    /// 헤엄 위상·턱 각도·몸의 휨을 재질에 넣는다. **판정·이동·체력은 읽지도 쓰지도 않는다** - 콜라이더와
    /// 루트 Transform은 BossCreature가 소유하고, 여기서는 루트가 실제로 움직인 양만 본다.
    ///
    /// 셰이더나 텍스처를 못 읽으면 TryBuild가 false를 돌려주고, BossCreature는 URP Lit 단색 재질로 넘어간다.
    /// </summary>
    public class BossVisual : MonoBehaviour
    {
        /// <summary>종류별 값. 모델을 다시 구우면 boss_sculpt.py가 찍는 BOSS_RIG 줄과 맞춘다. 길이는 m, 각은 도.</summary>
        private struct Rig
        {
            public string texture;
            public bool tentacles;
            public float amplitude;      // 물결 진폭
            public float waveNumber;     // 파수(rad/m)
            public Vector4 span;         // 시작 z(r), 끝 z(r), 머리 쪽 비율, 지수
            public float idleRate;       // 제자리 위상 속도(rad/s)
            public float ratePerMeter;   // 이동 1m당 더해지는 위상
            public float jawY, jawZ, jawOpen, jawLength;
            public float finStart, finFlap;
            public Vector4 crown;        // 팔 뿌리 중심 xyz, 외투막 아래 경계 y
            public float smoothness;
            public Color glow;
            public float biteRange;      // 이 거리 안에서 턱을 여닫는다
        }

        /// <summary>BossKind 순서와 같다.</summary>
        private static readonly Rig[] Rigs =
        {
            new Rig
            {
                texture = "boss_a", amplitude = 0.62f, waveNumber = 0.62f, span = new Vector4(5.0f, -6.4f, 0.05f, 2.0f),
                idleRate = 1.1f, ratePerMeter = 0.62f,
                jawY = -0.287f, jawZ = 3.264f, jawOpen = 27f, jawLength = 1.60f, finStart = 1.25f, finFlap = 0.16f,
                smoothness = 0.30f, biteRange = 9f
            },
            new Rig
            {
                texture = "boss_b", amplitude = 0.46f, waveNumber = 1.55f, span = new Vector4(3.4f, -3.4f, 0.10f, 0.9f),
                idleRate = 1.6f, ratePerMeter = 1.05f,
                jawY = -0.059f, jawZ = 2.300f, jawOpen = 31f, jawLength = 1.15f, finStart = 99f, finFlap = 0f,
                smoothness = 0.38f, biteRange = 6.5f
            },
            new Rig
            {
                texture = "boss_c", tentacles = true, amplitude = 0.50f, waveNumber = 1.15f, span = new Vector4(0.9f, 4.7f, 0f, 1.35f),
                idleRate = 1.3f, ratePerMeter = 0.35f, finStart = 99f, jawLength = 1f,
                crown = new Vector4(0f, -0.577f, 1.390f, -0.97f),
                smoothness = 0.36f, glow = new Color(0.25f, 1.5f, 1.7f), biteRange = 9f
            },
        };

        /// <summary>눈의 발광 색(심해 괴수만). 아틀라스 A가 홍채에만 있다.</summary>
        private static readonly Color EyeGlow = new Color(1.8f, 0.9f, 0.25f);

        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int GlowId = Shader.PropertyToID("_GlowColor");
        private static readonly int RimGlowId = Shader.PropertyToID("_RimGlow");
        private static readonly int ModeId = Shader.PropertyToID("_Mode");
        private static readonly int PivotId = Shader.PropertyToID("_Pivot");
        private static readonly int WaveId = Shader.PropertyToID("_Wave");
        private static readonly int SpanId = Shader.PropertyToID("_Span");
        private static readonly int JawId = Shader.PropertyToID("_Jaw");
        private static readonly int ExtraId = Shader.PropertyToID("_Extra");
        private static readonly int CrownId = Shader.PropertyToID("_Crown");

        /// <summary>위상을 되감는 주기. 셰이더가 곱하는 배수(1, 1.5)에서도 이어지도록 4π의 배수로 둔다.</summary>
        private const float PhaseWrap = Mathf.PI * 40f;

        /// <summary>닫힌 턱에 남기는 틈(도). 완전히 다물면 위아래 이빨이 서로를 뚫는다.</summary>
        private const float JawClosedGap = 4f;

        private Rig rig;
        private Material bodyMaterial;
        private Material detailMaterial;
        private Vector3 lastPosition;
        private float lastYaw;
        private float speed;
        private float turn;
        private float phase;
        private float breath;
        private float biteTimer;
        private float jaw;
        private bool chasing;
        private float playerDistance = float.MaxValue;

        /// <summary>
        /// 모델 파츠와 전용 재질을 만들어 container 아래에 붙인다. 셰이더나 텍스처가 없으면 아무것도 만들지
        /// 않고 false를 돌려준다(호출부가 단색 재질로 넘어간다).
        /// </summary>
        /// <param name="pivot">모델 좌표의 몸통 중심. 이 점이 container 원점에 온다.</param>
        public static bool TryBuild(GameObject container, int kind, Mesh body, Mesh detail, Vector3 pivot, out BossVisual visual)
        {
            visual = null;
            if (kind < 0 || kind >= Rigs.Length || body == null)
                return false;

            Rig rig = Rigs[kind];
            var shader = Resources.Load<Shader>("Shaders/MGBossCreature");
            var color = Resources.Load<Texture2D>("Textures/" + rig.texture);
            var normal = Resources.Load<Texture2D>("Textures/" + rig.texture + "_n");
            var detailMap = Resources.Load<Texture2D>("Textures/boss_detail");
            if (shader == null || !shader.isSupported || color == null || detailMap == null)
                return false;

            visual = container.AddComponent<BossVisual>();
            visual.rig = rig;
            visual.bodyMaterial = CreateMaterial(shader, rig, "BossBody", color, normal, rig.smoothness, rig.glow, pivot);
            visual.bodyMaterial.SetFloat(RimGlowId, rig.tentacles ? 0.08f : 0f);   // 해구의 어둠에서 몸집이 보이게
            visual.detailMaterial = CreateMaterial(shader, rig, "BossDetail", detailMap, null, 0.72f,
                rig.tentacles ? EyeGlow : Color.black, pivot);

            // 임포터가 `o` 2개를 메시 2개로 주면 파츠 2개, 하나로 합쳐 주면 서브메시 2개다(body가 먼저).
            if (detail != null)
            {
                AddPart(container.transform, "Body", body, pivot, visual.bodyMaterial);
                AddPart(container.transform, "Detail", detail, pivot, visual.detailMaterial);
            }
            else
            {
                MeshRenderer merged = AddPart(container.transform, "Body", body, pivot, visual.bodyMaterial);
                if (body.subMeshCount >= 2)
                    merged.sharedMaterials = new[] { visual.bodyMaterial, visual.detailMaterial };
            }

            visual.jaw = JawClosedGap - rig.jawOpen;
            visual.phase = kind * 1.7f;
            visual.lastPosition = container.transform.position;
            visual.lastYaw = container.transform.eulerAngles.y;
            visual.Push();
            return true;
        }

        /// <summary>공격할 때의 턱(0 = 다묾, 1 = 한껏 벌림). 음수면 스스로 여닫는다.</summary>
        public float AttackJaw { get; set; } = -1f;

        /// <summary>추격 여부와 플레이어 거리. 턱을 벌리고 무는 연출에만 쓴다.</summary>
        public void SetThreat(bool isChasing, float distance)
        {
            chasing = isChasing;
            playerDistance = distance;
        }

        private static Material CreateMaterial(Shader shader, Rig rig, string label, Texture color, Texture normal,
            float smoothness, Color glow, Vector3 pivot)
        {
            var material = new Material(shader) { name = StructureVisualBuilder.RuntimeMaterialPrefix + label };
            material.SetTexture(BaseMapId, color);
            if (normal != null)
                material.SetTexture(BumpMapId, normal);
            material.SetFloat(SmoothnessId, smoothness);
            material.SetColor(GlowId, glow);
            material.SetFloat(ModeId, rig.tentacles ? 1f : 0f);
            material.SetVector(PivotId, pivot);
            material.SetVector(SpanId, rig.span);
            material.SetVector(CrownId, rig.crown);
            return material;
        }

        private static MeshRenderer AddPart(Transform parent, string label, Mesh mesh, Vector3 pivot, Material material)
        {
            GameObject part = StructureVisualBuilder.CreateMeshPart(parent, label, mesh, -pivot, Vector3.one,
                Quaternion.identity, material);
            var renderer = part.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;   // 예전과 같이 수중이라 끈다
            renderer.receiveShadows = false;

            // 정점이 메시 경계 밖으로 나가므로 넓혀 둔다. 안 그러면 화면 끝에서 몸이 통째로 사라진다.
            Bounds bounds = mesh.bounds;
            bounds.Expand(2.5f);
            renderer.localBounds = bounds;
            return renderer;
        }

        private void OnEnable()
        {
            // 멀어져 꺼졌다 켜질 때 그 사이의 이동을 한 프레임 속도로 읽지 않게 한다.
            lastPosition = transform.position;
            lastYaw = transform.eulerAngles.y;
        }

        /// <summary>루트가 움직인 뒤(LateUpdate)에 이동량을 재어 위상과 턱을 갱신한다. 게임이 멈추면 같이 멈춘다.</summary>
        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || bodyMaterial == null)
                return;

            Vector3 position = transform.position;
            float yaw = transform.eulerAngles.y;
            float smooth = 1f - Mathf.Exp(-5f * dt);
            speed = Mathf.Lerp(speed, Mathf.Min((position - lastPosition).magnitude / dt, 12f), smooth);
            turn = Mathf.Lerp(turn, Mathf.Clamp(Mathf.DeltaAngle(lastYaw, yaw) / dt / 60f, -1f, 1f), smooth * 0.5f);
            lastPosition = position;
            lastYaw = yaw;

            phase = Mathf.Repeat(phase + (rig.idleRate + rig.ratePerMeter * speed) * dt, PhaseWrap);
            breath = Mathf.Repeat(breath + (1.1f + 0.12f * speed) * dt, PhaseWrap);
            jaw = Mathf.MoveTowards(jaw, TargetJaw(dt), (AttackJaw == 0f ? 320f : 150f) * dt);
            Push();
        }

        /// <summary>지금 턱이 가야 할 각도(도, 0 = 모델이 벌리고 있는 자세).</summary>
        private float TargetJaw(float dt)
        {
            float closed = JawClosedGap - rig.jawOpen;
            if (AttackJaw >= 0f)
                return Mathf.Lerp(closed, 5f, AttackJaw);
            if (!chasing)
            {
                biteTimer = 0f;
                return closed + 2.5f + 2.5f * Mathf.Sin(breath);   // 숨 쉬듯 조금씩 여닫는다
            }

            if (playerDistance > rig.biteRange)
                return closed * 0.45f;                             // 쫓는 동안 이빨을 드러낸다

            biteTimer = Mathf.Repeat(biteTimer + dt, 0.95f);       // 크게 벌렸다가 순간에 다문다
            return biteTimer < 0.62f ? 5f : closed;
        }

        private void Push()
        {
            float vigor = Mathf.Clamp01(speed / 6f);
            float amplitude = rig.amplitude * Mathf.Lerp(0.72f, 1.12f, vigor);
            var wave = new Vector4(phase, amplitude, rig.waveNumber, breath);
            var jawVector = new Vector4(rig.jawY, rig.jawZ, rig.jawOpen * 0.5f * Mathf.Deg2Rad, jaw * Mathf.Deg2Rad);
            // 물고기는 도는 반대쪽으로 꼬리가 남고, 문어는 속도를 낼 때 팔을 모은다.
            var extra = new Vector4(rig.tentacles ? vigor : -turn * 1.1f, rig.jawLength, rig.finStart, rig.finFlap);
            Apply(bodyMaterial, wave, jawVector, extra);
            Apply(detailMaterial, wave, jawVector, extra);
        }

        private static void Apply(Material material, Vector4 wave, Vector4 jawVector, Vector4 extra)
        {
            material.SetVector(WaveId, wave);
            material.SetVector(JawId, jawVector);
            material.SetVector(ExtraId, extra);
        }

        private void OnDestroy()
        {
            Destroy(bodyMaterial);
            Destroy(detailMaterial);
        }
    }
}
