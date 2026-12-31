using UnityEngine;
using MakeGame.Data;
using MakeGame.Player;

namespace MakeGame.Systems
{
    /// <summary>
    /// 1인칭 화면에 손에 든 도구를 보여 준다. 규칙에는 관여하지 않는 **보여 주기 전용**이다.
    ///
    /// 무엇을 드는가: 이 게임에는 "장착" 개념이 없고 행동마다 알맞은 도구가 자동으로 쓰인다.
    /// 그래서 평소에는 근접 공격에 쓰일 무기(피해량이 가장 높은 것)를 들고, 채집이나 사냥을 하면
    /// 그때 실제로 쓰인 도구로 바꿔 휘두른 뒤 되돌린다. 찌를 던지면 낚싯대를 든다.
    ///
    /// 벽 뚫림: 도구를 작게 줄여 카메라 바로 앞(0.3~0.9m)에 두고, 앞이 막혀 있으면 세워서 몸 쪽으로 당긴다.
    /// 컴포넌트를 끄면(enabled = false) 도구도 숨는다. 비교 촬영 스크립트가 이 규칙을 쓴다.
    /// </summary>
    public class HeldToolView : MonoBehaviour
    {
        // ── 동작 시간 (근접 공격 간격 0.5초보다 짧아야 한다) ──
        private const float SwingSeconds = 0.42f;
        private const float ActionToolSeconds = 1.4f;   // 채집 도구를 들고 있다가 원래 무기로 돌아가는 시간
        private const float RaiseSeconds = 0.22f;
        private const float ThrowRecoverSeconds = 0.35f;
        private const float RefreshSeconds = 0.2f;
        private const float StrokeSeconds = 1.25f;

        private const int LinePoints = 9;

        private static HeldToolView instance;

        /// <summary>동작의 한 순간. 시간(0~1), 손의 이동, 손목 회전(카메라 기준)이다.</summary>
        private readonly struct Key
        {
            public readonly float time;
            public readonly Vector3 position;
            public readonly Vector3 euler;

            public Key(float time, Vector3 position, Vector3 euler)
            {
                this.time = time;
                this.position = position;
                this.euler = euler;
            }
        }

        private static readonly Key[] SlashKeys =
        {
            new Key(0f, Vector3.zero, Vector3.zero),
            new Key(0.22f, new Vector3(0.04f, 0.01f, 0f), new Vector3(-2f, -5f, -30f)),
            new Key(0.45f, new Vector3(-0.13f, 0.02f, 0.09f), new Vector3(-1f, 1f, 6f)),
            new Key(0.58f, new Vector3(-0.20f, -0.05f, 0.07f), new Vector3(-1f, -2f, 16f)),
            new Key(1f, Vector3.zero, Vector3.zero),
        };

        /// <summary>칼을 반대쪽으로 긋는다. 위 자세들을 순서만 바꿔 쓰므로 소매 끝은 여전히 보이지 않는다.</summary>
        private static readonly Key[] SlashBackKeys =
        {
            new Key(0f, Vector3.zero, Vector3.zero),
            new Key(0.22f, new Vector3(-0.20f, -0.05f, 0.07f), new Vector3(-1f, -2f, 16f)),
            new Key(0.45f, new Vector3(-0.13f, 0.02f, 0.09f), new Vector3(-1f, 1f, 6f)),
            new Key(0.58f, new Vector3(0.04f, 0.01f, 0f), new Vector3(-2f, -5f, -30f)),
            new Key(1f, Vector3.zero, Vector3.zero),
        };

        private static readonly Key[] ChopKeys =
        {
            new Key(0f, Vector3.zero, Vector3.zero),
            new Key(0.28f, new Vector3(0.03f, 0.10f, 0.03f), new Vector3(-30f, 6f, -10f)),
            new Key(0.48f, new Vector3(-0.11f, 0.02f, 0.15f), new Vector3(-6f, 8f, 22f)),
            new Key(0.60f, new Vector3(-0.13f, -0.06f, 0.13f), new Vector3(5f, 5f, 20f)),
            new Key(1f, Vector3.zero, Vector3.zero),
        };

        private static readonly Key[] ThrustKeys =
        {
            new Key(0f, Vector3.zero, Vector3.zero),
            new Key(0.25f, new Vector3(0.02f, -0.02f, -0.06f), new Vector3(-2f, 2f, 0f)),
            new Key(0.45f, new Vector3(-0.10f, 0.03f, 0.21f), new Vector3(-4f, 16f, 10f)),
            new Key(0.56f, new Vector3(-0.10f, 0.02f, 0.20f), new Vector3(-4f, 16f, 10f)),
            new Key(1f, Vector3.zero, Vector3.zero),
        };

        private static readonly Key[] CastKeys =
        {
            new Key(0f, new Vector3(0f, 0.02f, 0f), new Vector3(-34f, 4f, 0f)),
            new Key(0.30f, new Vector3(0f, 0.02f, 0.02f), new Vector3(-42f, 4f, 0f)),
            new Key(0.62f, new Vector3(-0.02f, 0.02f, 0.10f), new Vector3(10f, -4f, 4f)),
            new Key(1f, Vector3.zero, Vector3.zero),
        };

        /// <summary>도구 없이 줍거나 딸 때, 빈손을 앞으로 뻗었다가 거둔다.</summary>
        private static readonly Key[] ReachKeys =
        {
            new Key(0f, new Vector3(0.06f, -0.22f, -0.02f), new Vector3(10f, 8f, 0f)),
            new Key(0.40f, new Vector3(-0.05f, 0.01f, 0.12f), new Vector3(4f, -6f, 0f)),
            new Key(0.60f, new Vector3(-0.05f, -0.01f, 0.11f), new Vector3(8f, -6f, 0f)),
            new Key(1f, new Vector3(0.06f, -0.24f, -0.04f), new Vector3(12f, 8f, 0f)),
        };

        /// <summary>헤엄칠 때, 빈손을 앞으로 뻗어 물을 옆으로 밀어내고 거둔다. 처음과 끝은 화면 아래다.</summary>
        private static readonly Key[] StrokeKeys =
        {
            new Key(0f, new Vector3(0.04f, -0.24f, -0.02f), new Vector3(10f, 6f, 0f)),
            new Key(0.32f, new Vector3(-0.06f, -0.01f, 0.12f), new Vector3(2f, -8f, 0f)),
            new Key(0.68f, new Vector3(0.07f, -0.06f, 0.07f), new Vector3(10f, 16f, -14f)),
            new Key(1f, new Vector3(0.08f, -0.26f, -0.04f), new Vector3(14f, 14f, -8f)),
        };

        /// <summary>창을 던진 직후, 빈손이 앞으로 뻗었다가 내려간다.</summary>
        private static readonly Key[] ReleaseKeys =
        {
            new Key(0f, new Vector3(-0.08f, 0.02f, 0.12f), new Vector3(6f, -10f, 0f)),
            new Key(0.35f, new Vector3(-0.10f, -0.05f, 0.10f), new Vector3(20f, -14f, 0f)),
            new Key(1f, new Vector3(0.04f, -0.26f, -0.02f), new Vector3(24f, 0f, 0f)),
        };

        // 칼, 도끼, 창의 각도는 팔꿈치가 화면 오른쪽 아래에 머물도록 계산한 값이다. 앞이나 왼쪽으로 크게 돌리면
        // 팔이 들려 소매가 화면을 가로지른다. 도구는 팔을 축으로 비틀어 눕힌다.
        // 휘두를 때 팔 끝이나 근접 절단면이 보이지 않도록 위 값들은 16:9 화면에서 계산으로 확인했다.
        // 값을 바꾸면 소매 끝이 화면에 들어오지 않는지 다시 볼 것.

        // ── 연결 ──
        private Camera viewCamera;
        private PlayerInventory inventory;
        private PlayerController controller;
        private float nextLookupTime;
        private float nextRefreshTime;

        // ── 화면에 있는 것 ──
        private Transform hand;
        private GameObject model;
        private GameObject arm;
        private Transform leftHand;      // 헤엄칠 때만 쓰는 왼손 자리. 좌우로 뒤집은 부모 밑에 있다
        private GameObject leftArm;
        private HandToolModels.Definition shown;
        private LineRenderer fishingLine;
        private Material lineMaterial;
        private readonly Vector3[] linePositions = new Vector3[LinePoints];

        // ── 상태 ──
        private HandToolModels.Definition restingTool;
        private HandToolModels.Definition actionTool;
        private float actionToolTimer;
        private Key[] swingKeys;
        private float swingTimer;
        private float swingSeconds;
        private float meleeTime = -1f;  // 0 이상이면 근접 공격 중이고, 시간은 PlayerCombat이 정한다
        private float raise;            // 0 = 화면 아래, 1 = 다 올라옴
        private float wallBlend;
        private float bobPhase;
        private float bobAmount;
        private Vector2 sway;
        private Vector3 lastCameraPosition;
        private Vector3 lastCameraEuler;
        private FishingSystem.FishingPhase lastFishingPhase;

        /// <summary>정적 참조를 비운다(도메인 리로드를 끈 플레이 대비).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
        }

        /// <summary>게임이 시작되면 씬 전환에도 남는 오브젝트 하나를 만든다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            var go = new GameObject("HeldToolView");
            DontDestroyOnLoad(go);
            go.AddComponent<HeldToolView>();
        }

        // ─────────────────────────────────────────────────────────────────────────
        //  다른 시스템이 부르는 알림. 어느 것도 게임 규칙을 바꾸지 않는다.
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 근접 공격이나 사냥으로 도구를 썼다. 도구가 이 직후 부서져도 되도록 아이템 종류만 받는다.
        /// null이면 맨손으로 한 일이다.
        /// </summary>
        public static void NotifyUse(ItemData tool)
        {
            // 근접 공격으로 사냥했으면 이미 휘두르는 중이다.
            if (instance != null && instance.meleeTime < 0f)
                instance.PlayUse(HandToolModels.Find(tool));
        }

        /// <summary>
        /// 근접 공격을 시작한다. 시간은 PlayerCombat이 MeleeTime으로 정하므로, 힘을 모으며 멈추거나 맞은 순간에
        /// 잠깐 걸리는 것이 그대로 보인다.
        /// </summary>
        /// <param name="tool">휘두르는 무기. null이면 맨손이다.</param>
        /// <param name="backhand">칼을 반대쪽으로 긋는다(이어 치기의 두 번째).</param>
        public static void BeginMelee(ItemData tool, bool backhand)
        {
            if (instance == null || !instance.isActiveAndEnabled)
                return;

            HandToolModels.Definition definition = HandToolModels.Find(tool);
            if (definition == null)
                instance.PlayBareHand(ReachKeys, SwingSeconds);
            else
                instance.PlayUse(definition);
            if (backhand && instance.swingKeys == SlashKeys)
                instance.swingKeys = SlashBackKeys;
            instance.meleeTime = 0f;
        }

        /// <summary>근접 공격이 어디까지 왔는가(0~1). 1이면 끝나고 평소 자세로 돌아간다.</summary>
        public static void MeleeTime(float time)
        {
            if (instance == null || instance.meleeTime < 0f)
                return;

            instance.meleeTime = time;
            instance.actionToolTimer = ActionToolSeconds;
            if (time < 1f)
                return;
            instance.meleeTime = -1f;
            instance.swingKeys = null;
            if (instance.actionTool == HandToolModels.BareHand)
                instance.actionToolTimer = 0.01f;    // 빈손은 바로 치우고 원래 도구를 든다
        }

        /// <summary>창을 던졌다. 손이 비었다가 다음 무기를 집어 든다.</summary>
        public static void NotifyThrow()
        {
            if (instance == null)
                return;

            instance.nextRefreshTime = 0f;
            instance.meleeTime = -1f;
            instance.PlayBareHand(ReleaseKeys, ThrowRecoverSeconds);
        }

        private void Awake()
        {
            instance = this;
            ResourceNode.Harvested += OnHarvested;
        }

        private void OnDestroy()
        {
            ResourceNode.Harvested -= OnHarvested;
            if (instance == this)
                instance = null;
            if (hand != null)
                Destroy(hand.gameObject);
            if (fishingLine != null)
                Destroy(fishingLine.gameObject);
            if (lineMaterial != null)
                Destroy(lineMaterial);
        }

        private void OnEnable()
        {
            SetVisible(true);
        }

        private void OnDisable()
        {
            SetVisible(false);
        }

        /// <summary>손과 낚싯줄을 함께 켜고 끈다.</summary>
        private void SetVisible(bool visible)
        {
            if (hand != null && hand.gameObject.activeSelf != visible)
                hand.gameObject.SetActive(visible);
            if (!visible && leftHand != null)
                leftHand.gameObject.SetActive(false);
            if (!visible && fishingLine != null)
                fishingLine.enabled = false;
        }

        /// <summary>
        /// 채집에 성공했을 때. 필요한 도구나 수확을 늘려 준 도구가 있으면 그것을 휘두르고, 없으면 손만 내린다.
        /// 마지막 내구도로 캐서 도구가 이미 사라졌어도, 필요한 도구는 종류를 알고 있으므로 그대로 보여 준다.
        /// </summary>
        private void OnHarvested(ResourceNode node)
        {
            if (node == null || !isActiveAndEnabled)
                return;

            ItemData tool = null;
            if (node.requiredTool != null)
            {
                InventoryItem held = CombatSystem.FindTool(inventory, node.requiredTool);
                tool = held != null ? held.data : node.requiredTool;
            }
            else if (node.bonusTool != null)
            {
                InventoryItem held = CombatSystem.FindTool(inventory, node.bonusTool);
                tool = held != null ? held.data : null;
            }

            PlayUse(HandToolModels.Find(tool));
        }

        /// <summary>도구를 바꿔 들고 그 도구에 맞는 동작을 시작한다. 빠르게 이어지면 처음부터 다시 휘두른다.</summary>
        private void PlayUse(HandToolModels.Definition tool)
        {
            if (!isActiveAndEnabled)
                return;

            if (tool == null)
            {
                PlayBareHand(ReachKeys, SwingSeconds);
                return;
            }

            swingTimer = 0f;
            swingSeconds = SwingSeconds;

            actionTool = tool;
            actionToolTimer = ActionToolSeconds;
            raise = 1f;
            switch (tool.motion)
            {
                case HandToolModels.Motion.Chop: swingKeys = ChopKeys; break;
                case HandToolModels.Motion.Thrust: swingKeys = ThrustKeys; break;
                case HandToolModels.Motion.Fish: swingKeys = CastKeys; break;
                default: swingKeys = SlashKeys; break;
            }
        }

        /// <summary>들고 있던 것을 치우고 빈손 동작을 한 번 보여 준다. 끝나면 쓰던 무기를 다시 들어 올린다.</summary>
        private void PlayBareHand(Key[] keys, float seconds)
        {
            if (!isActiveAndEnabled)
                return;

            actionTool = HandToolModels.BareHand;
            actionToolTimer = seconds;
            swingKeys = keys;
            swingTimer = 0f;
            swingSeconds = seconds;
            raise = 1f;
        }

        /// <summary>카메라가 움직인 뒤에 손을 맞춘다.</summary>
        private void LateUpdate()
        {
            if (!EnsureConnected() || ShouldHide())
            {
                SetVisible(false);
                return;
            }
            SetVisible(true);

            float dt = Time.deltaTime;
            FishingSystem.FishingPhase fishing = UpdateFishingPhase();

            if (actionToolTimer > 0f)
            {
                actionToolTimer -= dt;
                if (actionToolTimer <= 0f)
                    actionTool = null;
            }

            if (Time.time >= nextRefreshTime)
            {
                nextRefreshTime = Time.time + RefreshSeconds;
                restingTool = FindRestingTool();
            }

            // 헤엄치는 동안에는 도구를 넣어 두고, 나아갈 때 팔을 젓는다. 공격하거나 채집하면 그 동작이 먼저다.
            if (controller.IsSwimming && controller.IsSwimStroking && actionTool == null
                && fishing == FishingSystem.FishingPhase.Idle)
                PlayBareHand(StrokeKeys, StrokeSeconds);

            HandToolModels.Definition wanted = fishing != FishingSystem.FishingPhase.Idle
                ? HandToolModels.Find(FishingSystem.RodItemName)
                : actionTool ?? (controller.IsSwimming ? null : restingTool);
            UpdateShownTool(wanted, dt);
            UpdatePose(fishing, dt);
            UpdateFishingLine(fishing);
        }

        /// <summary>카메라, 인벤토리, 플레이어를 찾는다. 씬이 바뀌면 다시 찾는다.</summary>
        private bool EnsureConnected()
        {
            if (viewCamera != null && inventory != null && controller != null)
                return true;
            if (Time.unscaledTime < nextLookupTime)
                return false;

            nextLookupTime = Time.unscaledTime + 0.5f;
            if (viewCamera == null)
                viewCamera = Camera.main;
            if (inventory == null)
                inventory = FindAnyObjectByType<PlayerInventory>();
            if (controller == null)
                controller = FindAnyObjectByType<PlayerController>();
            if (viewCamera == null || inventory == null || controller == null)
                return false;

            lastCameraPosition = viewCamera.transform.position;
            lastCameraEuler = viewCamera.transform.eulerAngles;
            return true;
        }

        /// <summary>도구를 보이면 안 되는 때: 타이틀·설정·엔딩·사망 화면, 배를 모는 중, 건축 모드.</summary>
        private bool ShouldHide()
        {
            if (Time.timeScale <= 0f || controller.MovementSuspended)
                return true;

            BuildingSystem building = BuildingSystem.Instance;
            return building != null && building.IsBuildModeOn;
        }

        /// <summary>근접 공격이 쓰는 것과 같은 무기. 휠로 고른 것이 먼저다.</summary>
        private HandToolModels.Definition FindRestingTool()
        {
            InventoryItem weapon = WeaponSelection.Current(inventory);
            return weapon != null ? HandToolModels.Find(weapon.data) : null;
        }

        /// <summary>낚시 단계가 바뀐 순간에 맞는 동작을 건다.</summary>
        private FishingSystem.FishingPhase UpdateFishingPhase()
        {
            FishingSystem system = FishingSystem.Active;
            FishingSystem.FishingPhase phase = system != null ? system.Phase : FishingSystem.FishingPhase.Idle;
            if (phase == lastFishingPhase)
                return phase;

            if (phase == FishingSystem.FishingPhase.Casting)
            {
                PlayUse(HandToolModels.Find(FishingSystem.RodItemName));
                actionTool = null;
            }
            else if (phase == FishingSystem.FishingPhase.Idle)
            {
                // 줄을 걷으면 낚싯대를 한 번 채 올린 뒤 원래 도구로 돌아간다.
                actionTool = HandToolModels.Find(FishingSystem.RodItemName);
                actionToolTimer = 0.6f;
                swingKeys = null;
            }

            lastFishingPhase = phase;
            return phase;
        }

        /// <summary>보여 줄 도구가 바뀌면 내렸다가 새것을 올린다. 휘두르는 중이면 기다리지 않고 바꾼다.</summary>
        private void UpdateShownTool(HandToolModels.Definition wanted, float dt)
        {
            bool matches = wanted == shown && (wanted == null || wanted.modelName == null || model != null);
            if (matches)
            {
                if (wanted != null && arm == null && Time.frameCount % 30 == 0)
                    arm = HandToolModels.CreateHand(wanted, hand); // 처음에 못 읽었으면 가끔 다시 시도한다
                raise = Mathf.MoveTowards(raise, wanted != null ? 1f : 0f, dt / RaiseSeconds);
                return;
            }

            // 빈손은 동작이 끝난 순간 이미 화면 밖에 내려가 있으므로 다시 내리지 않는다.
            bool wasBare = shown == HandToolModels.BareHand;
            bool immediate = swingKeys != null && !(wasBare && actionTool == null && wanted == restingTool);
            if (!immediate && !wasBare && shown != null && raise > 0f)
            {
                raise = Mathf.MoveTowards(raise, 0f, dt / (RaiseSeconds * 0.7f));
                return;
            }

            ClearModel();
            if (wanted == null)
                return;

            EnsureHand();
            if (wanted.modelName != null)
            {
                model = HandToolModels.Create(wanted, hand, castShadows: false);
                if (model == null)
                    return; // 아직 읽지 못했다. 다음 프레임에 다시 시도한다.

                model.transform.localScale = Vector3.one * wanted.viewScale;
                model.transform.localPosition = new Vector3(0f, -wanted.gripHeight * wanted.viewScale, 0f);
            }
            arm = HandToolModels.CreateHand(wanted, hand);
            shown = wanted;

            if (wasBare && !immediate)
                raise = 0f;
            if (immediate)
                raise = 1f;
        }

        /// <summary>들고 있던 도구와 손을 없앤다. 메시와 재질은 공유물이라 남는다.</summary>
        private void ClearModel()
        {
            if (model != null)
                Destroy(model);
            if (arm != null)
                Destroy(arm);
            if (leftArm != null)
                Destroy(leftArm);
            model = null;
            arm = null;
            leftArm = null;
            shown = null;
        }

        /// <summary>손 위치 오브젝트를 카메라 밑에 만든다. 카메라가 새로 생겼으면 다시 만든다.</summary>
        private void EnsureHand()
        {
            if (hand != null)
                return;

            hand = new GameObject("HeldToolHand").transform;
            hand.SetParent(viewCamera.transform, false);
        }

        /// <summary>기본 자세에 걸음 흔들림, 시선 지연, 휘두르기, 벽 피하기를 더해 손을 놓는다.</summary>
        private void UpdatePose(FishingSystem.FishingPhase fishing, float dt)
        {
            Transform cam = viewCamera.transform;
            Vector3 euler = cam.eulerAngles;
            Vector3 move = cam.position - lastCameraPosition;
            var turn = new Vector2(Mathf.DeltaAngle(lastCameraEuler.y, euler.y), Mathf.DeltaAngle(lastCameraEuler.x, euler.x));
            lastCameraPosition = cam.position;
            lastCameraEuler = euler;

            Key swing = SampleSwing(dt);
            if (hand == null || shown == null || dt <= 0f)
                return;

            // 걸음: 수평 속도로 세기와 빠르기를 정한다. 지도 이동처럼 한 번에 튀는 값은 자른다.
            float speed = Mathf.Min(new Vector2(move.x, move.z).magnitude / dt, 8f);
            float damp = 1f - Mathf.Exp(-8f * dt);
            bobAmount = Mathf.Lerp(bobAmount, Mathf.Clamp01(speed / 5f), damp);
            bobPhase += dt * Mathf.Lerp(1.6f, 9f, bobAmount);
            var bob = new Vector3(Mathf.Cos(bobPhase * 0.5f) * 0.010f, -Mathf.Abs(Mathf.Sin(bobPhase * 0.5f)) * 0.014f, 0f) * bobAmount;
            bob.y += Mathf.Sin(Time.time * 1.7f) * 0.0025f; // 숨쉬기

            // 시선을 돌리면 도구가 조금 늦게 따라온다.
            Vector2 targetSway = Vector2.ClampMagnitude(turn / dt * 0.02f, 5f);
            sway = Vector2.Lerp(sway, targetSway, 1f - Mathf.Exp(-10f * dt));

            // 앞이 막혀 있으면 세워서 당긴다. 휘두르는 동안에는 맞는 쪽으로 나가야 하므로 보지 않는다.
            float wallTarget = 0f;
            if (swingKeys == null && Physics.Raycast(cam.position, cam.forward, out RaycastHit hit, 1.1f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                wallTarget = Mathf.InverseLerp(1.1f, 0.6f, hit.distance);
            wallBlend = Mathf.Lerp(wallBlend, wallTarget, damp);

            Vector3 extraEuler = Vector3.zero;
            if (fishing == FishingSystem.FishingPhase.Biting)
                extraEuler.x = 7f + Mathf.Sin(Time.time * 34f) * 2.5f;
            else if (fishing == FishingSystem.FishingPhase.Waiting)
                extraEuler.x = Mathf.Sin(Time.time * 0.9f) * 1.2f;
            else if (shown.motion == HandToolModels.Motion.Fish && actionToolTimer > 0f && swingKeys == null)
                extraEuler.x = -28f * Mathf.Sin(Mathf.Clamp01(actionToolTimer / 0.6f) * Mathf.PI);

            if (shown == HandToolModels.BareHand && swingKeys == null)
                raise = 0f; // 빈손은 동작할 때만 보인다
            float lowered = 1f - Mathf.SmoothStep(0f, 1f, raise);
            Vector3 position = shown.viewPosition + swing.position + bob;
            position += new Vector3(0.03f, -0.38f, -0.02f) * lowered;
            position += new Vector3(0.02f, -0.05f, -0.02f) * wallBlend;
            position += new Vector3(-sway.x, sway.y, 0f) * 0.0015f;

            // 벽 앞에서는 앞으로 기운 각도(x)를 세워 끝이 벽으로 들어가지 않게 한다.
            Vector3 restEuler = shown.viewEuler;
            restEuler.x = Mathf.Lerp(restEuler.x, 2f, wallBlend);
            Quaternion action = Quaternion.Euler(swing.euler + extraEuler + new Vector3(sway.y, -sway.x, sway.x * 0.5f));

            hand.localPosition = position;
            hand.localRotation = action * Quaternion.Euler(restEuler);
            UpdateLeftHand();
        }

        /// <summary>헤엄칠 때 왼손을 오른손과 좌우 대칭으로 움직인다. 다른 동작에서는 숨긴다.</summary>
        private void UpdateLeftHand()
        {
            bool show = shown == HandToolModels.BareHand && swingKeys == StrokeKeys;
            if (leftHand == null)
            {
                if (!show)
                    return;
                Transform mirror = new GameObject("HeldToolMirror").transform;
                mirror.SetParent(viewCamera.transform, false);
                mirror.localScale = new Vector3(-1f, 1f, 1f);
                leftHand = new GameObject("LeftHand").transform;
                leftHand.SetParent(mirror, false);
            }

            if (show && leftArm == null)
                leftArm = HandToolModels.CreateHand(shown, leftHand);
            if (leftHand.gameObject.activeSelf != show)
                leftHand.gameObject.SetActive(show);
            leftHand.localPosition = hand.localPosition;
            leftHand.localRotation = hand.localRotation;
        }

        /// <summary>휘두르는 시간을 진행시키고 지금 순간의 손 자세를 구한다.</summary>
        private Key SampleSwing(float dt)
        {
            if (swingKeys == null)
                return default;

            swingTimer += dt;
            float t = meleeTime >= 0f ? meleeTime : swingTimer / swingSeconds;
            if (t >= 1f)
            {
                swingKeys = null;
                return default;
            }

            int next = 1;
            while (next < swingKeys.Length - 1 && t > swingKeys[next].time)
                next++;
            Key a = swingKeys[next - 1];
            Key b = swingKeys[next];
            float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a.time, b.time, t));
            return new Key(t, Vector3.Lerp(a.position, b.position, k), Vector3.Lerp(a.euler, b.euler, k));
        }

        /// <summary>낚싯대 끝에서 찌까지 늘어진 줄을 그린다. 입질이 오면 팽팽해진다.</summary>
        private void UpdateFishingLine(FishingSystem.FishingPhase fishing)
        {
            Transform bobber = FishingSystem.Active != null ? FishingSystem.Active.BobberTransform : null;
            bool show = fishing != FishingSystem.FishingPhase.Idle && bobber != null && model != null
                && shown != null && shown.motion == HandToolModels.Motion.Fish;
            if (!show)
            {
                if (fishingLine != null)
                    fishingLine.enabled = false;
                return;
            }

            EnsureFishingLine();
            Vector3 tip = model.transform.TransformPoint(HandToolModels.RodTip);
            Vector3 end = bobber.position + Vector3.up * 0.2f;
            float sag = fishing == FishingSystem.FishingPhase.Waiting ? Vector3.Distance(tip, end) * 0.06f : 0f;
            for (int i = 0; i < LinePoints; i++)
            {
                float t = i / (LinePoints - 1f);
                linePositions[i] = Vector3.Lerp(tip, end, t) + Vector3.down * (sag * 4f * t * (1f - t));
            }
            fishingLine.SetPositions(linePositions);
            fishingLine.enabled = true;
        }

        /// <summary>낚싯줄 렌더러를 한 번만 만든다.</summary>
        private void EnsureFishingLine()
        {
            if (fishingLine != null)
                return;

            var go = new GameObject("FishingLine");
            go.transform.SetParent(transform, false);
            fishingLine = go.AddComponent<LineRenderer>();
            fishingLine.useWorldSpace = true;
            fishingLine.positionCount = LinePoints;
            fishingLine.startWidth = 0.0015f; // 화면 바로 앞
            fishingLine.endWidth = 0.012f;    // 멀리 있는 찌 쪽은 굵어야 끊겨 보이지 않는다
            fishingLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            fishingLine.receiveShadows = false;
            fishingLine.generateLightingData = true; // 법선이 없으면 Lit 재질이 검게 나올 수 있다

            if (lineMaterial == null)
                lineMaterial = StructureVisualBuilder.CreateColorMaterial(new Color(0.92f, 0.90f, 0.84f));
            fishingLine.sharedMaterial = lineMaterial;
        }
    }
}
