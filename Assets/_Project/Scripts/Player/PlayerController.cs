using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Player
{
    /// <summary>
    /// 플레이어의 이동과 시점 회전을 담당하는 1인칭 스타일 컨트롤러.
    /// CharacterController로 WASD 이동, 스페이스 점프, 마우스로 시점을 조작한다.
    /// 골절 상태(SurvivalStats.hasBrokenBone)일 때는 이동 속도가 느려진다.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class PlayerController : MonoBehaviour
    {
        [Tooltip("기본 이동 속도(m/s)")]
        public float moveSpeed = 5f;

        [Tooltip("골절 상태일 때 적용되는 이동 속도 배율")]
        public float brokenBoneSpeedMultiplier = 0.4f;

        [Tooltip("점프 힘")]
        public float jumpForce = 6f;

        [Tooltip("중력 가속도")]
        public float gravity = -20f;

        [Header("달리기")]
        [Tooltip("이동 중에 누르고 있으면 달리는 키. 가만히 서서 누르면 예전처럼 커서가 풀린다(CursorLockController).")]
        public KeyCode runKey = KeyCode.LeftShift;

        [Tooltip("달릴 때 걷는 속도에 곱하는 값")]
        public float runSpeedMultiplier = 1.55f;

        [Header("수영/잠수")]
        [Tooltip("해수면 높이. 가슴 높이까지 잠기면 헤엄치고, 그보다 얕으면 바닥을 걷는다(SwimMotion).")]
        public float waterLevel = 0f;

        [Tooltip("수영 중 수평 이동 속도(m/s)")]
        public float swimSpeed = 3f;

        [Tooltip("수영 중 위/아래로 움직이는 속도(m/s)")]
        public float swimVerticalSpeed = 2f;

        [Tooltip("입력이 없을 때 수면 쪽으로 떠오르는 부력 속도(m/s)")]
        public float buoyancy = 1f;

        [Tooltip("수영 판정에 쓰는 수면 높이가 파도(OceanWaves)를 따라가게 할지.\n" +
            "끄면 예전처럼 평평한 waterLevel 상수만 쓴다(동작 100% 회귀).")]
        public bool followOceanWaves = true;

        [Tooltip("파도를 얼마나 따라갈지(1 = 화면에 보이는 파도 그대로). 헤엄칠 때 눈이 수면 위 0.4m쯤이라" +
            " 1보다 작으면 큰 파도에서 화면이 물에 잠겼다 나온다.")]
        public float oceanWaveFollowScale = 1f;

        [Tooltip("잠수(더 깊이 내려가기) 키")]
        public KeyCode diveKey = KeyCode.LeftControl;

        // [0.2.22 사용자 보고 "잠수 키가 설정 안되어 있어"] 씬에는 diveKey=LeftControl(306)이
        // 멀쩡히 직렬화돼 있었지만 실기에서 잠수가 안 된다는 보고가 있었다(원인 미재현 - Ctrl이
        // 다른 프로그램/OS 조합에 먹혔을 가능성). 재현 불가 상황의 견고책으로 보조 키를 둔다.
        // 새 직렬화 필드는 기존 씬에 값이 없으므로 이 코드 기본값(LeftShift)이 그대로 적용된다.
        [Tooltip("보조 잠수 키 (주 키와 어느 쪽이든 동작)")]
        public KeyCode diveKeyAlt = KeyCode.LeftShift;

        // ── 전투 (회피 구르기 / 창 투척) ────────────────────────────────────────────
        //
        // [왜 여기서 입력을 받는가] 근접 공격·채집·상호작용의 분기 순서 규약을 가진
        // InteractionController.cs는 이 작업의 락 밖이다. 그 파일의 주석은 분기 순서를 한 줄도
        // 바꾸지 말 것을 명시하고 있으므로, 새 입력은 전부 이쪽(이동의 주인)에서 처리한다.
        // 회피는 어차피 이동이라 여기가 제자리이고, 투척은 우클릭이라 E 계열과 아예 겹치지 않는다.
        //
        // [키 선택 근거 - AGENT_BRIEF 3장 "키 배정(전수)" + 전수 grep 대조]
        // 이미 쓰이는 키: E R C G F Tab V J M B Q Space Esc LeftCtrl Shift(L/R) 1~7 = - F3~F11.
        // 마우스: 좌/우 버튼은 **건축 모드 안에서만** 쓰인다(BuildingSystem.Update는 buildMode가
        // 꺼져 있으면 그 두 줄에 도달하지 않는다). 그래서 건축 모드에서만 투척을 막으면 충돌이 없다.
        // X와 T는 프로젝트 전체에서 한 번도 쓰이지 않는다(KeyCode 전수 grep 확인).
        //
        // [낚시 - 다시 전수 대조] 위 목록에 X(회피)와 T(투척)가 더해진 뒤 남은 빈 키를 다시 세었다.
        // 사용 중: E R C G F Tab V J M B Q X T Space Esc LeftCtrl LeftShift RightShift 1~7 = - +
        // Keypad+/- F3~F11 (KeyCode 전수 grep + 씬 직렬화 키 값 전수 확인: toggleKey 118/9 ·
        // cycleFilterKey 102 · diveKey 306 · interactKey 101 · cookKey 114 · consumeKey 99 ·
        // placeKey 103 · continueKey 32 · saveKey 286 · loadKey 290 · restartKey 114 · toggleKey
        // 109/27/284 · zoomIn 61 · zoomOut 45). WASD는 축 입력이라 제외한다.
        // → 왼손이 닿는 범위에서 비어 있는 글자 키는 **Z 하나뿐**이다(H I K L N O P U Y는 비어
        //   있지만 전부 오른손 자리라, 이동하면서 두 번 눌러야 하는 낚시 키로는 맞지 않는다).

        [Header("전투 - 회피 구르기")]
        [Tooltip("짧게 대시(구르기)하는 키. X는 프로젝트에서 쓰이지 않는 빈 키다.")]
        public KeyCode dodgeKey = KeyCode.X;

        [Tooltip("구르기 재사용 대기 시간(초)")]
        public float dodgeCooldownSeconds = 1.8f;

        [Tooltip("구르는 동안의 이동 속도(m/s). 기본 이동(5)보다 훨씬 빨라야 회피가 된다.")]
        public float dodgeSpeed = 13f;

        [Tooltip("구르는 시간(초). 이 시간 × 속도가 곧 회피 거리다(0.28 × 13 ≈ 3.6m).")]
        public float dodgeDurationSeconds = 0.28f;

        [Tooltip("구른 직후의 경직 시간(초). 무적 프레임 대신 이 짧은 빈틈이 회피의 대가다.")]
        public float dodgeRecoverySeconds = 0.22f;

        [Tooltip("경직 동안의 이동 속도 배율")]
        public float dodgeRecoverySpeedMultiplier = 0.35f;

        [Tooltip("구르기 1회의 허기 소모량. 스태미나가 없는 프로젝트라 RaftSailing의 노 젓기 대가(허기/갈증)를 따른다.")]
        public float dodgeHungerCost = 1.5f;

        [Tooltip("구르기 1회의 갈증 소모량")]
        public float dodgeThirstCost = 2f;

        [Header("전투 - 창 투척")]
        [Tooltip("창을 던지는 마우스 버튼(1 = 우클릭). 음수로 두면 마우스 투척이 꺼진다.")]
        public int throwMouseButton = 1;

        [Tooltip("창을 던지는 보조 키(마우스를 못 쓰는 상황용). T는 프로젝트에서 쓰이지 않는 빈 키다.")]
        public KeyCode throwKey = KeyCode.T;

        [Tooltip("투척 재사용 대기 시간(초)")]
        public float throwCooldownSeconds = 0.8f;

        [Tooltip("투척 초기 속도(m/s)")]
        public float throwSpeed = 26f;

        [Tooltip("머리가 물속일 때 투척 속도에 곱하는 배율. 사거리가 눈에 띄게 짧아진다.")]
        public float underwaterThrowSpeedMultiplier = 0.5f;

        // ── 낚시 ─────────────────────────────────────────────────────────────────────
        //
        // [왜 여기서 입력을 받는가] 회피/투척과 같은 이유다. 분기 순서 규약을 가진
        // InteractionController.cs는 이 작업의 락 밖이고, 낚시는 E(상호작용)와 뜻이 겹치지 않는
        // 별개의 활동이라 이동의 주인인 이쪽에서 전용 키로 받는 것이 제자리다.
        // **기존 물고기 사냥(E키, HuntableCreature)은 한 줄도 건드리지 않는다** - 낚시는 추가 선택지다.

        [Header("낚시")]
        [Tooltip("찌를 던지고, 입질이 오면 챔질하는 키. Z는 위 전수 대조에서 남은 유일한 빈 왼손 키다.")]
        public KeyCode fishingKey = KeyCode.Z;

        [Tooltip("사냥/전투 경험치를 받을 스킬 컴포넌트. 비워두면 같은 오브젝트에서 자동으로 찾는다.")]
        public PlayerSkills playerSkills;

        [Tooltip("마우스 좌우/상하 회전 감도. 씬에 직렬화된 이 값이 기준선이고, 설정 화면의 감도 슬라이더는" +
            " 여기에 배율(GameSettings.MouseSensitivity, 기본 1.0)로 곱해진다 - 이 값을 갈아치우지 않는다.")]
        public float lookSensitivity = 2f;

        [Tooltip("시점 카메라 (상하 회전은 이 카메라에만 적용한다)")]
        public Transform cameraTransform;

        [Header("커서 잠금")]
        [Tooltip("커서 잠금 상태가 바뀐 직후 시야 회전을 건너뛸 프레임 수.\n" +
            "Input.GetAxis(\"Mouse X\")는 잠금이 걸리거나 풀리는 순간 큰 값이 한 번 튀는 경우가 있어, " +
            "그 프레임을 버리지 않으면 커서를 다시 잠그는 순간 시야가 홱 돌아간다. 0이면 이 보호가 꺼진다.")]
        public int lookSettleFrames = 2;

        [Tooltip("이동 속도 판정에 사용할 생존 수치 컴포넌트 (골절 시 감속 등)")]
        public SurvivalStats survivalStats;

        // ── 소지 패시브 장비 (오리발/산소통) ─────────────────────────────────────────────
        //
        // 이 프로젝트에는 "장착" 슬롯이 없다. 부력통이 재료로만 쓰이듯 장비류도 인벤토리 항목일
        // 뿐이므로, "인벤토리에 들어 있기만 하면 효과가 켜지는" 소지 패시브로 구현한다.
        // 프레임마다 인벤토리를 뒤지지 않도록 PlayerInventory.InventoryChanged(추가/제거/복원
        // 모두에서 발행됨 - 세이브 복원의 AddItemIgnoringCapacity도 발행한다)에서만 다시 검사해
        // bool로 캐시한다. 판정 키는 세이브와 같은 itemName 문자열이다(ItemData 에셋 참조를
        // 쓰려면 씬 직렬화가 필요한데, 이 기능은 씬을 건드리지 않고 붙는다).

        /// <summary>소지 패시브 판정에 쓰는 오리발 아이템 이름(Item_오리발.asset의 itemName).</summary>
        public const string SwimFinsItemName = "오리발";

        /// <summary>소지 패시브 판정에 쓰는 산소통 아이템 이름(Item_산소통.asset의 itemName).</summary>
        public const string OxygenTankItemName = "산소통";

        [Header("소지 패시브 장비")]
        [Tooltip("오리발을 소지 중일 때 수영/잠수 이동 속도에 곱하는 배율 (1.4 = +40%).\n" +
            "수평(swimSpeed)과 수직 입력(swimVerticalSpeed)에만 적용되고, 입력 없이 떠오르는 부력(buoyancy)은 그대로다.")]
        public float finSwimSpeedMultiplier = 1.4f;

        [Tooltip("산소통을 소지 중일 때 SurvivalStats의 산소 감소 속도에 곱하는 배율 (0.5 = 지속시간 2배).")]
        public float oxygenTankDrainMultiplier = 0.5f;

        // 소지 패시브 캐시. RefreshPassiveEquipment(인벤토리 변경 이벤트)에서만 갱신된다.
        private PlayerInventory inventory;
        private bool hasSwimFins;
        private bool hasOxygenTank;

        /// <summary>산소통에 여객기의 이상한 재료를 더해 만드는 후반 장비. 숨이 맨몸의 세 배로 늘어난다.</summary>
        public const string RebreatherItemName = "잠수 호흡기";
        private const float RebreatherDrainMultiplier = 1f / 3f;
        private bool hasRebreather;

        private CharacterController controller;
        private Vector3 verticalVelocity;

        private readonly RunStamina stamina = new RunStamina();

        /// <summary>남은 달리기 기력(0~1). 화면 게이지가 읽는다.</summary>
        public float Stamina01 => stamina.Ratio;

        /// <summary>지금 달리는 중인가.</summary>
        public bool IsSprinting { get; private set; }

        /// <summary>기력이 바닥나 다시 찰 때까지 달리지 못하는 중인가.</summary>
        public bool IsWinded => stamina.Winded;

        /// <summary>
        /// 달리기 키를 이동 중에 눌러 지금도 쥐고 있는가. 같은 Shift를 커서 풀기에도 쓰므로, 쥔 채로
        /// 움직이거나 헤엄치면 그때부터 뗄 때까지 달리기로, 가만히 서 있는 동안은 커서 풀기로 본다.
        /// </summary>
        public bool IsRunKeyHeld
        {
            get
            {
                // 커서 쪽과 이동 쪽 중 어느 것이 먼저 물어도 같은 답이 나오도록 프레임마다 한 번만 정한다.
                if (runKeyFrame == Time.frameCount)
                    return runKeyHeld;
                runKeyFrame = Time.frameCount;

                bool moving = Input.GetAxisRaw("Horizontal") != 0f || Input.GetAxisRaw("Vertical") != 0f;
                runKeyHeld = RunStamina.KeyMeansRun(
                    runKeyHeld, isActiveAndEnabled && Input.GetKey(runKey), moving || IsSwimming);
                return runKeyHeld;
            }
        }

        private int runKeyFrame = -1;
        private bool runKeyHeld;

        // 뭍에서부터 쥐고 온 보조 잠수 키(달리기와 같은 Shift). 한 번 떼기 전에는 잠수로 치지 않는다.
        private bool diveKeyCarriedIn;

        /// <summary>지금 헤엄치는 중인가(떠 있거나 잠수 중). 바닥을 딛고 얕은 물을 걷는 동안은 false다.</summary>
        public bool IsSwimming { get; private set; }

        /// <summary>헤엄치면서 앞뒤좌우로 나아가는 중인가. 손 동작(HeldToolView)이 팔을 저을 때 본다.</summary>
        public bool IsSwimStroking { get; private set; }

        /// <summary>물속에 잠수해 있는 중인가. 수면에 떠 있는 동안은 false다.</summary>
        public bool IsDiving { get; private set; }

        private Vector3 swimVelocity;

        // 헤엄치다 턱(갑판, 바위)에 올라서는 동작. 남은 시간이 0이면 오르는 중이 아니다.
        private const float LedgeReach = 1.5f;        // 수면에서 이 높이까지 올라설 수 있다(m)
        private const float LedgeClimbSpeed = 2.4f;
        private const float LedgePushSeconds = 0.3f;  // 턱 높이에 이른 뒤 앞으로 밀고 들어가는 시간
        private float ledgeTimer;
        private float ledgeTopY;

        private const float SwimNearPlane = 0.1f;
        private Camera viewCamera;
        private float normalNearPlane; // 헤엄치는 동안만 0보다 크다. 되돌릴 원래 값이다
        private float cameraPitch = 0f;

        /// <summary>
        /// 이동 입력을 통째로 넘겨받은 시스템이 있는가(지금은 뗏목 조종 - MakeGame.Systems.RaftSailing).
        ///
        /// [왜 "이동만" 끄는가] 조종 중에도 **시점 회전은 살아 있어야 한다**(HandleLook은 이 값을 보지
        /// 않는다). 배를 돌리면서 주위를 둘러보지 못하면 항해가 아니라 궤도 이동이 된다.
        ///
        /// [왜 컨트롤러를 끄지 않는가] CharacterController를 비활성화하면 RaftStructure.CarryRider가
        /// 쓰는 Move가 죽어 플레이어가 갑판에 붙어 있지 못한다. 조종 중 플레이어를 옮기는 것은 오직
        /// CarryRider뿐이고, 그러려면 컨트롤러는 켜져 있되 스스로 걷지만 않으면 된다.
        ///
        /// [직렬화하지 않는다] 순수 런타임 상태다. 이 값이 켜진 채 씬이 저장/복원되면 플레이어가
        /// 영영 못 움직이므로, 소유자(RaftSailing)가 OnDisable에서도 반드시 되돌린다.
        /// </summary>
        [System.NonSerialized] public bool MovementSuspended;

        // 커서 잠금 상태가 바뀐 프레임을 알아보기 위한 직전 상태와, 그때 회전을 건너뛸 남은 프레임 수.
        private bool lookCursorWasLocked;
        private int lookSettleCounter;

        // ── 전투 런타임 상태 (직렬화하지 않는다 - 전부 순수 런타임 타이머다) ──────────
        private float dodgeCooldownTimer;
        private float dodgeActiveTimer;
        private float dodgeRecoveryTimer;
        private Vector3 dodgeDirection;
        private float throwCooldownTimer;

        // 물속 대시. 헤엄치기 이동(HandleSwimMove) 안에서만 쓴다.
        private const float SwimDashSeconds = 0.35f;
        private const float SwimDashSpeed = 9f;
        private const float SwimDashStamina = 0.15f;
        private float swimDashTimer;
        private Vector3 swimDashDirection;

        // 맞았을 때 밀려나는 속도와 화면 기울기. 둘 다 스스로 잦아든다.
        private Vector3 pushVelocity;
        private Vector2 viewKick;          // x = 위아래, y = 옆 기울기(도)
        private bool viewKicked;

        /// <summary>구르거나 물속에서 대시하는 중이라 공격을 피하는가.</summary>
        public bool IsEvading => dodgeActiveTimer > 0f || swimDashTimer > 0f;

        /// <summary>센 공격에 기력을 쓴다. 지쳐 있으면 false다.</summary>
        public bool TrySpendStamina(float amount) => stamina.TrySpend(amount);

        /// <summary>맞아서 밀려난다. 배를 모는 동안에는 자리를 지킨다.</summary>
        public void AddPush(Vector3 velocity)
        {
            if (!MovementSuspended)
                pushVelocity = velocity;
        }

        /// <summary>화면을 잠깐 기울인다. 조준은 바뀌지 않고 곧 제자리로 돌아온다.</summary>
        public void AddViewKick(float pitch, float roll)
        {
            viewKick = Vector2.ClampMagnitude(viewKick + new Vector2(pitch, roll), 5f);
        }

        // ── [설정 - 난이도] 배율을 곱하기 전의 기준 감소 속도. 한 번만 기억하고 항상 여기에 곱한다
        //    (ApplyDifficultyToSurvival 주석 - 현재 값에 곱하면 배율이 누적된다).
        private bool difficultyBaseCaptured;
        private float baseHungerDecayPerSecond;
        private float baseThirstDecayPerSecond;

        // [낚시] 런타임에 이 오브젝트에 붙는 낚시 시스템(HookFishing 참고). 씬 직렬화는 없다.
        private MakeGame.Systems.FishingSystem fishing;

        /// <summary>필요한 컴포넌트 참조를 캐싱하고, 카메라 흔들림 컴포넌트를 붙인다.</summary>
        private void Awake()
        {
            controller = GetComponent<CharacterController>();
            lookCursorWasLocked = Cursor.lockState == CursorLockMode.Locked;
            lookSettleCounter = Mathf.Max(0, lookSettleFrames);
            EnsureCameraShake();
            HookPassiveEquipment();

            // 투척 명중 시 사냥/전투 경험치를 줄 대상. 인스펙터에서 비어 있어도 동작해야 하므로
            // 같은 오브젝트 → 씬 전역 순으로 폴백한다(HookPassiveEquipment의 인벤토리 탐색과 같은 패턴).
            if (playerSkills == null)
                playerSkills = GetComponent<PlayerSkills>();
            if (playerSkills == null)
                playerSkills = FindAnyObjectByType<PlayerSkills>();

            // 인벤토리/스킬 참조가 전부 확정된 **뒤에** 붙인다(그 둘을 그대로 넘겨주기 때문이다).
            HookFishing();

            var combat = GetComponent<PlayerCombat>();
            if (combat == null)
                combat = gameObject.AddComponent<PlayerCombat>();
            combat.Configure(this, inventory, playerSkills, cameraTransform);

            // [설정] 난이도가 바뀌면 즉시 허기/갈증 감소 속도를 다시 계산한다. 설정 창이 닫혀 있는
            // 동안에는 아무도 발행하지 않으므로 비용이 0이다(GameSettings.Changed 주석).
            MakeGame.Systems.GameSettings.Changed += ApplyDifficultyToSurvival;
        }

        /// <summary>
        /// [설정 - 난이도] 난이도 배율을 생존 수치에 적용한다.
        ///
        /// **Awake가 아니라 Start에서 처음 적용하는 이유**: 기준값(base*)을 SurvivalStats에서 읽어 두는데,
        /// SurvivalStats.Awake가 balanceConfig 폴백으로 그 필드들을 채울 수 있어(0 이하인 필드만 채운다)
        /// Awake 실행 순서에 따라 아직 채워지지 않은 값을 기준으로 잡을 위험이 있다. Start는 모든 Awake가
        /// 끝난 뒤에 돌므로 그 경합이 구조적으로 사라진다.
        ///
        /// 타이틀 화면 동안 이 컴포넌트는 꺼져 있어(MainMenuController.SetGameplayEnabled) Start가 게임
        /// 시작 시점까지 미뤄질 수 있지만, 그동안은 Time.timeScale = 0이라 허기/갈증이 한 톨도 줄지 않는다.
        /// </summary>
        private void Start()
        {
            ApplyDifficultyToSurvival();
        }

        /// <summary>
        /// [설정 - 난이도] 허기/갈증 감소 속도에 난이도 배율을 곱한다(보통 = 1.0 = 기존 밸런스 그대로).
        ///
        /// **원본 값을 한 번만 기억해 두고 항상 그 값에 곱한다.** 현재 값에 계속 곱하면 설정 창을 여닫을
        /// 때마다 배율이 누적돼 며칠 만에 굶어 죽는다(이 프로젝트의 쉼터 roofHeight 누적 버그와 같은 유형).
        ///
        /// 위협 피해 배율(GameSettings.ThreatDamageMultiplier)은 여기서 걸지 않는다 - 피해 진입점인
        /// (0.2.51에서 해소) SurvivalStats.TakeDamage가 전투 원인에만 난이도 배율을 곱한다.
        /// </summary>
        private void ApplyDifficultyToSurvival()
        {
            if (survivalStats == null)
                return;

            if (!difficultyBaseCaptured)
            {
                baseHungerDecayPerSecond = survivalStats.hungerDecayPerSecond;
                baseThirstDecayPerSecond = survivalStats.thirstDecayPerSecond;
                difficultyBaseCaptured = true;
            }

            survivalStats.hungerDecayPerSecond =
                baseHungerDecayPerSecond * MakeGame.Systems.GameSettings.HungerDrainMultiplier;
            survivalStats.thirstDecayPerSecond =
                baseThirstDecayPerSecond * MakeGame.Systems.GameSettings.ThirstDrainMultiplier;
        }

        /// <summary>
        /// [낚시] 낚시 시스템을 이 오브젝트에 런타임 부착하고 참조를 배선한다.
        ///
        /// 씬 편집이 이 작업의 락 밖이라 FishingSystem은 씬에 인스턴스를 둘 수 없다. CameraShake를
        /// 카메라에 런타임 부착하는 EnsureCameraShake와 같은 수법으로, 인벤토리·스킬·카메라를 이미
        /// 손에 들고 있는 이쪽이 컴포넌트를 붙이고 참조까지 넘겨준다.
        ///
        /// Awake는 컴포넌트가 비활성(enabled = false, 타이틀 화면)이어도 호출되므로 부착은 항상 일어난다.
        /// 이미 붙어 있으면(중복 Awake·수동 배치) 다시 붙이지 않고 배선만 갱신한다.
        /// </summary>
        private void HookFishing()
        {
            if (fishing == null)
                fishing = GetComponent<MakeGame.Systems.FishingSystem>();
            if (fishing == null)
                fishing = gameObject.AddComponent<MakeGame.Systems.FishingSystem>();

            fishing.Configure(this, inventory, playerSkills, cameraTransform);
        }

        /// <summary>
        /// 이벤트 구독 해제. 인벤토리와 같은 GameObject라 수명이 같지만,
        /// 파괴 순서에 따라 죽은 구독이 남지 않도록 명시적으로 푼다.
        /// </summary>
        private void OnDestroy()
        {
            if (inventory != null)
                inventory.InventoryChanged -= RefreshPassiveEquipment;

            // 정적 이벤트라 구독을 풀지 않으면 파괴된 컴포넌트가 계속 불려 나온다(설정을 바꿀 때마다
            // MissingReferenceException). GameSettings 쪽 R1 리셋 훅도 구독자를 비우지만, 그건
            // 플레이 세션 경계에서만 도는 안전망이므로 여기서 정직하게 푼다.
            MakeGame.Systems.GameSettings.Changed -= ApplyDifficultyToSurvival;
        }

        /// <summary>
        /// 소지 패시브 장비(오리발/산소통) 감시를 시작한다. PlayerInventory는 같은 Player
        /// GameObject에 붙어 있으므로(SampleScene 실측) GetComponent로 찾고, 혹시 분리된
        /// 씬 구성을 위해 전역 검색으로 한 번 더 폴백한다.
        /// Awake에서 호출한다 - 이 컴포넌트는 타이틀 화면 동안 꺼져 있지만(enabled=false)
        /// C# 이벤트는 enabled와 무관하게 도착하므로, 시작 지급(GrantStartingLoadout)이나
        /// 세이브 복원으로 생기는 변경도 놓치지 않는다.
        /// </summary>
        private void HookPassiveEquipment()
        {
            inventory = GetComponent<PlayerInventory>();
            if (inventory == null)
                inventory = FindAnyObjectByType<PlayerInventory>();
            if (inventory == null)
                return;

            inventory.InventoryChanged += RefreshPassiveEquipment;
            RefreshPassiveEquipment();
        }

        /// <summary>
        /// 인벤토리 변경 시에만 호출되어 오리발/산소통 소지 여부를 다시 검사해 캐시한다
        /// (프레임당 인벤토리 순회 비용을 0으로 유지하기 위한 구조 - HandleSwimMove와
        /// SurvivalStats.UpdateOxygen은 여기서 만든 캐시/배율만 읽는다).
        /// </summary>
        private void RefreshPassiveEquipment()
        {
            hasSwimFins = false;
            hasOxygenTank = false;
            hasRebreather = false;

            var items = inventory.items;
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item == null || item.data == null)
                    continue;

                if (item.data.itemName == SwimFinsItemName)
                    hasSwimFins = true;
                else if (item.data.itemName == OxygenTankItemName)
                    hasOxygenTank = true;
                else if (item.data.itemName == RebreatherItemName)
                    hasRebreather = true;

                if (hasSwimFins && hasOxygenTank && hasRebreather)
                    break;
            }

            // 산소통 효과는 산소 로직의 주인인 SurvivalStats로 밀어 넣는다. 0 이하(잘못된 설정)는
            // SurvivalStats 쪽 관례대로 미설정으로 취급되므로 그대로 1(효과 없음)로 동작한다.
            PushOxygenDrainMultiplier();
        }

        /// <summary>
        /// [신체 스킬 배선] SurvivalStats.oxygenDrainMultiplier를 갱신한다.
        ///
        /// 그 필드의 **단일 소스가 이 컨트롤러**라는 SurvivalStats의 계약을 그대로 지키기 위해,
        /// 신체 스킬 효과를 SurvivalStats 쪽에서 따로 읽지 않고 여기서 합성해 밀어 넣는다.
        /// 합성은 곱셈이다 - 산소통 배율(소지 패시브) × 신체 배율(숙련). 덮어쓰면 산소통 효과가
        /// 사라지므로 반드시 곱해야 한다. Lv1에서 신체 배율이 정확히 1f라 예전 식과 값이 같다
        /// (산소통 있으면 0.5, 없으면 1.0). 최대 효과는 Lv10 + 산소통으로 0.5 × 0.82 = 0.41이다.
        ///
        /// 호출 지점이 둘인 이유: 예전에는 인벤토리 변경(RefreshPassiveEquipment)에서만 밀었는데,
        /// **스킬 레벨업에는 이벤트가 없어**(PlayerSkills.AddExperience, CraftingUI가 같은 이유로
        /// 폴링한다) 그것만 남기면 레벨이 올라도 다음 아이템 획득 전까지 반영되지 않는다. 그래서
        /// Update에서도 같은 값을 다시 민다. 비용은 스킬 5개짜리 리스트 순회 1회 + 곱셈 하나다.
        /// </summary>
        private void PushOxygenDrainMultiplier()
        {
            if (survivalStats == null)
                return;

            float multiplier = TankDrainMultiplier(hasOxygenTank, hasRebreather, oxygenTankDrainMultiplier);
            if (playerSkills != null)
                multiplier *= playerSkills.GetPhysicalOxygenDrainMultiplier();

            survivalStats.oxygenDrainMultiplier = multiplier;
        }

        /// <summary>갖고 있는 잠수 장비에 따른 숨 소모 배율. 여러 개면 숨이 가장 오래가는 것 하나만 쓴다.</summary>
        public static float TankDrainMultiplier(bool tank, bool rebreather, float tankMultiplier)
        {
            float multiplier = tank ? tankMultiplier : 1f;
            return rebreather ? Mathf.Min(multiplier, RebreatherDrainMultiplier) : multiplier;
        }

        /// <summary>
        /// [B34] 카메라에 CameraShake를 붙인다(없을 때만). 곰의 충격 훅(CreatureMotion.OnImpact)을
        /// 받아 화면을 흔드는 컴포넌트이며, 씬 파일을 편집하지 않고 붙이기 위해 카메라를 소유한
        /// 이쪽에서 런타임에 단다.
        ///
        /// PlayerController가 아니라 **카메라 오브젝트**에 붙이는 이유: 이 컴포넌트는 타이틀 화면
        /// 동안 꺼져 있고(MainMenuController.SetGameplayEnabled) 사망·엔딩에서도 꺼지는데, 흔들림은
        /// 카메라의 위치 채널을 스스로 정리(원위치 복구)해야 하므로 컨트롤러의 on/off에 묶이면 안 된다.
        /// 흔들림은 localPosition만 쓰므로 HandleLook의 회전(localEulerAngles)과 채널이 겹치지 않는다.
        ///
        /// Awake는 컴포넌트가 비활성(enabled = false) 상태여도 호출되므로, 타이틀에서 시작하는
        /// 흐름에서도 부착은 반드시 한 번 일어난다.
        /// </summary>
        private void EnsureCameraShake()
        {
            if (cameraTransform == null)
                return;

            CameraShake shake = cameraTransform.GetComponent<CameraShake>();
            if (shake == null)
                shake = cameraTransform.gameObject.AddComponent<CameraShake>();

            // 이미 붙어 있고 대상이 잡혀 있으면 그대로 둔다. 원래 위치(basePosition)를 Awake에서
            // 기억해 둔 뒤라, 여기서 대상을 갈아끼우면 기준점이 어긋난다.
            if (shake.shakeTarget == null)
                shake.shakeTarget = cameraTransform;
        }

        /// <summary>
        /// 이 컴포넌트는 타이틀 화면 동안 꺼져 있다가 켜진다(MainMenuController.SetGameplayEnabled).
        /// 다시 켜지는 첫 프레임에도 마우스 델타가 튈 수 있으므로 같은 보호를 건다.
        /// </summary>
        private void OnEnable()
        {
            lookCursorWasLocked = Cursor.lockState == CursorLockMode.Locked;
            lookSettleCounter = Mathf.Max(0, lookSettleFrames);
        }

        /// <summary>
        /// 매 프레임 입력을 받아 시점 회전과 이동을 처리한다.
        /// </summary>
        private void Update()
        {
            HandleLook();
            UpdateViewKick();
            // 전투 입력은 반드시 HandleMove보다 **먼저** 돈다. 이 프레임에 시작된 구르기가
            // 같은 프레임의 이동에 바로 반영돼야 입력 지연(1프레임)이 생기지 않는다.
            HandleCombatInput();
            HandleMove();
            PushAirPocketState();
            // [신체 스킬 배선] 산소 소모 배율은 인벤토리 변경뿐 아니라 스킬 레벨업으로도 바뀌는데
            // PlayerSkills에는 변경 이벤트가 없다. PushAirPocketState와 같은 "파생 상태를 매 프레임
            // 밀어준다" 패턴으로 맞춰 둔다(자세한 근거는 PushOxygenDrainMultiplier 주석).
            PushOxygenDrainMultiplier();
        }

        /// <summary>
        /// [전투 깊이 확장] 회피 구르기(X)와 창 투척(우클릭/T) 입력을 처리하고 관련 타이머를 굴린다.
        ///
        /// 입력을 받지 않는 조건은 이 프로젝트가 이미 쓰는 두 게이트를 그대로 따른다:
        ///  · Time.timeScale &lt;= 0 — 타이틀·설정·엔딩·사망 화면(AGENT_BRIEF 4장).
        ///  · 커서가 잠겨 있지 않음 — 창이 열려 있거나 Shift로 커서를 푼 상태다. 판정처는
        ///    CursorLockController 하나이고(직접 lockState를 만지지 않는다) HandleLook도 같은 조건을 쓴다.
        ///    이 게이트 하나가 인벤토리·제작·퀘스트·지도·상자·뗏목 창을 전부 덮으므로, 창 위에서
        ///    우클릭했다고 창이 날아가는 일이 없다.
        ///  · MovementSuspended — 뗏목 조종 중. 조종은 이동 권한을 통째로 넘긴 상태다.
        /// 타이머는 게임 시간(deltaTime)으로 센다 - 멈춘 화면에서 쿨다운이 흐르면 안 된다.
        /// </summary>
        private void HandleCombatInput()
        {
            float dt = Time.deltaTime;

            if (dodgeCooldownTimer > 0f)
                dodgeCooldownTimer = Mathf.Max(0f, dodgeCooldownTimer - dt);

            if (dodgeActiveTimer > 0f)
            {
                dodgeActiveTimer -= dt;
                if (dodgeActiveTimer <= 0f)
                {
                    dodgeActiveTimer = 0f;
                    dodgeRecoveryTimer = Mathf.Max(0f, dodgeRecoverySeconds);
                }
            }
            else if (dodgeRecoveryTimer > 0f)
            {
                dodgeRecoveryTimer = Mathf.Max(0f, dodgeRecoveryTimer - dt);
            }

            if (throwCooldownTimer > 0f)
                throwCooldownTimer = Mathf.Max(0f, throwCooldownTimer - dt);

            if (Time.timeScale <= 0f || MovementSuspended)
                return;

            if (Cursor.lockState != CursorLockMode.Locked)
                return;

            if (Input.GetKeyDown(dodgeKey))
                TryStartDodge();

            bool throwPressed = Input.GetKeyDown(throwKey)
                || (throwMouseButton >= 0 && Input.GetMouseButtonDown(throwMouseButton));

            // 건축 모드에서는 좌/우클릭이 배치·철거다(BuildingSystem.Update). 그 동안에는 던지지 않는다.
            var building = MakeGame.Systems.BuildingSystem.Instance;
            if (throwPressed && (building == null || !building.IsBuildModeOn))
                TryThrowSpear();

            // [낚시] 캐스팅과 챔질이 같은 키다. 단계에 따라 뜻이 갈리는 판정은 전부 FishingSystem이
            // 하고(단일 소스), 여기서는 "눌렸다"만 넘긴다. 위 게이트(timeScale 0 · 커서 잠금 해제 ·
            // 뗏목 조종 중)를 이미 통과한 뒤라 창이 열려 있거나 멈춘 화면에서는 도달하지 않는다.
            // 건축 모드는 막지 않는다 - Z는 건축이 쓰는 입력이 아니다(좌/우클릭과 1~7만 쓴다).
            if (fishing != null && Input.GetKeyDown(fishingKey))
                fishing.HandleFishingKey();
        }

        /// <summary>
        /// 회피 구르기를 시작한다. 구르는 동안에는 공격이 빗나가고(IsEvading), 그렇게 피하면 다음 공격이
        /// 강해진다(PlayerCombat.TryEvade). 3.6m를 벌어 곰의 앞발 밖으로 나가는 거리도 회피의 몫이고,
        /// 대가는 (1) 직후 경직, (2) 쿨다운, (3) 허기/갈증 소모 세 가지다.
        ///
        /// 허기/갈증을 대가로 삼은 것은 이 프로젝트에 스태미나가 없기 때문이고, 선례는
        /// RaftSailing의 노 젓기다(RowingHungerPerSecond 0.05 / RowingThirstPerSecond 0.07 -
        /// 초당 값이다). 구르기는 1회성이라 초당이 아니라 회당으로 매기며, 1.5/2.0은 노 젓기
        /// 30초분에 해당한다 - 전투 한 번에 서너 번 구르면 한 끼가 필요해지는 정도다.
        /// </summary>
        private void TryStartDodge()
        {
            if (dodgeCooldownTimer > 0f || dodgeActiveTimer > 0f || dodgeRecoveryTimer > 0f)
                return;

            // 물속에서는 구르는 대신 짧게 대시한다. 수면에 떠 있을 때는 물 위로 튀어 오르므로 하지 않는다.
            if (IsDiving)
            {
                TryStartSwimDash();
                return;
            }
            if (IsSwimming || CurrentWaterSurfaceY() - transform.position.y > 0.5f)
                return;

            // 공중 회피 금지 - 뛰어오른 김에 거리를 버는 것은 회피가 아니라 이단 점프가 된다.
            if (!controller.isGrounded)
                return;

            float h = Input.GetAxisRaw("Horizontal");
            float v = Input.GetAxisRaw("Vertical");
            Vector3 direction = transform.right * h + transform.forward * v;
            direction.y = 0f;

            // 입력이 없으면 정면으로 구른다. "방향키를 안 눌러서 아무 일도 안 일어났다"는
            // 이 프로젝트가 반복해서 낸 무반응 실패 패턴이라, 실패로 만들지 않는다.
            if (direction.sqrMagnitude < 0.0001f)
                direction = transform.forward;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f)
                return;

            dodgeDirection = direction.normalized;
            dodgeActiveTimer = Mathf.Max(0.05f, dodgeDurationSeconds);
            dodgeRecoveryTimer = 0f;
            dodgeCooldownTimer = Mathf.Max(dodgeActiveTimer, dodgeCooldownSeconds);

            if (survivalStats != null)
            {
                survivalStats.hunger = Mathf.Max(0f, survivalStats.hunger - Mathf.Max(0f, dodgeHungerCost));
                survivalStats.thirst = Mathf.Max(0f, survivalStats.thirst - Mathf.Max(0f, dodgeThirstCost));
            }
        }

        /// <summary>
        /// 잠수 중의 회피. 헤엄치던 방향(가만히 있으면 보는 방향)으로 짧게 치고 나간다.
        /// 구르기와 쿨다운을 함께 쓰고 기력을 조금 쓴다. 실제 이동은 HandleSwimMove가 한다.
        /// </summary>
        private void TryStartSwimDash()
        {
            if (cameraTransform == null || !stamina.TrySpend(SwimDashStamina))
                return;
            Vector3 direction = transform.right * Input.GetAxisRaw("Horizontal")
                + cameraTransform.forward * Input.GetAxisRaw("Vertical");
            swimDashDirection = direction.sqrMagnitude > 0.01f ? direction.normalized : cameraTransform.forward;
            swimDashTimer = SwimDashSeconds;
            dodgeCooldownTimer = dodgeCooldownSeconds;
            MakeGame.Systems.CombatSounds.Play(MakeGame.Systems.CombatSound.WaterRush, 0.6f, 1.3f);
        }

        /// <summary>
        /// 구르기를 즉시 끝낸다(물에 들어간 순간 등). 쿨다운은 되돌리지 않는다 - 이미 쓴 회피다.
        /// </summary>
        private void CancelDodge()
        {
            dodgeActiveTimer = 0f;
            dodgeRecoveryTimer = 0f;
        }

        /// <summary>
        /// 구르는 동안의 이동. 방향은 시작 시점에 고정되고(구르는 중에 방향을 틀 수 있으면 회피가
        /// 아니라 단순 가속이 된다) 중력은 평소와 똑같이 적용한다.
        /// </summary>
        private void HandleDodgeMove()
        {
            if (controller.isGrounded)
                verticalVelocity.y = -1f;
            else
                verticalVelocity.y += gravity * Time.deltaTime;

            controller.Move((dodgeDirection * dodgeSpeed + verticalVelocity) * Time.deltaTime);
        }

        /// <summary>
        /// 인벤토리의 창을 하나 던진다. 실제 비행·명중·회수는 전부 ThrownWeapon이 맡는다.
        ///
        /// 인벤토리 처리 순서가 중요하다:
        ///  1. UseItem — 내구도 1 소모. 이번 사용으로 다 닳으면 PlayerInventory가 **알아서** 목록에서
        ///     빼고 파손음까지 낸다(기존 규약. 여기서 흉내내지 않는다).
        ///  2. 안 부러졌으면 RemoveItem — 던졌으니 가방에서 사라져야 한다. 회수하면 되돌아온다.
        ///     부러졌으면 1에서 이미 빠졌으므로 여기서 또 빼면 안 된다.
        /// 부러진 창은 회수 불가(recoverable=false)로 던져져, 맞히든 빗나가든 그대로 사라진다.
        ///
        /// 창이 없을 때는 **소리 없이 아무 일도 하지 않는다.** 우클릭은 평소에 아무 뜻도 없는 입력이라,
        /// 여기서 실패음을 내면 걷다가 무심코 누를 때마다 게임이 삑삑거린다(A단계 규칙 - 일상 입력에
        /// 화면/소리 이펙트를 붙이지 않는다). 무기가 필요하다는 안내는 조준 프롬프트가 이미 한다.
        /// </summary>
        private void TryThrowSpear()
        {
            if (throwCooldownTimer > 0f || inventory == null)
                return;

            InventoryItem spear = MakeGame.Systems.CombatSystem.FindThrowable(inventory);
            if (spear == null || spear.data == null)
                return;

            float damage = MakeGame.Systems.CombatSystem.GetThrowDamage(spear.data);
            ItemData data = spear.data;

            inventory.UseItem(spear);
            bool broken = !data.IsUnlimited && spear.remainingUses <= 0;
            if (!broken)
                inventory.RemoveItem(spear);

            float waterY = CurrentWaterSurfaceY();
            Vector3 origin = cameraTransform != null
                ? cameraTransform.position + cameraTransform.forward * 0.7f
                : transform.position + Vector3.up * 1.5f + transform.forward * 0.7f;
            Vector3 direction = cameraTransform != null ? cameraTransform.forward : transform.forward;

            // 머리(=발사 지점)가 수면 아래면 물속 투척이다. 발 기준이 아니라 머리 기준인 이유는
            // 허리까지 잠긴 얕은 물에서 던지는 것은 물속 투척이 아니기 때문이다.
            bool underwater = origin.y < waterY;
            float speed = underwater
                ? throwSpeed * Mathf.Clamp(underwaterThrowSpeedMultiplier, 0.1f, 1f)
                : throwSpeed;

            MakeGame.Systems.ThrownWeapon.Launch(data, spear.remainingUses, !broken,
                origin, direction, speed, damage, waterY, inventory, playerSkills, transform);
            MakeGame.Systems.HeldToolView.NotifyThrow(); // 손이 비었다가 다음 무기를 든다(보여 주기 전용)

            throwCooldownTimer = Mathf.Max(0.1f, throwCooldownSeconds);
        }

        /// <summary>
        /// 머리(카메라 위치)가 에어포켓(AirPocketZone) 안인지 판정해 SurvivalStats에 밀어준다.
        /// oxygenDrainMultiplier(산소통 패시브)와 같은 "컨트롤러가 파생 상태를 밀어주는" 패턴 —
        /// SurvivalStats.UpdateOxygen은 이 bool만 읽고, 참이면 잠수 중에도 산소를 회복시킨다.
        ///
        /// 성능: O(n) 존 순회(AirPocketZone.IsInsideAny)는 수영/잠수 모드(발이 수면 아래)일 때만
        /// 프레임당 1회 수행한다. 육지에서는 산소가 어차피 정상 회복되므로 판정 자체가 무의미하고,
        /// 에어포켓은 정의상 수면 아래(동굴 천장)에만 있어 판정 누락도 생기지 않는다.
        /// </summary>
        private void PushAirPocketState()
        {
            if (survivalStats == null)
                return;

            bool inPocket = false;
            // 여기는 **일부러 평평한 waterLevel 그대로** 둔다(CurrentWaterSurfaceY를 쓰지 않는다).
            // 산소/에어포켓은 이 작업의 범위 밖이고, 수면 근처에서 파도를 태우면 이 게이트가 매 프레임
            // 켜졌다 꺼지며 존 순회가 깜빡인다. 파도는 이동(수영/보행) 판정에만 반영한다.
            if (transform.position.y < waterLevel)
            {
                // 판정 기준점은 카메라(=머리) 위치. 카메라가 연결 안 된 씬에서는 SurvivalTickDriver의
                // 산소 판정과 같은 머리 높이(발 + 1.6m)로 폴백한다.
                Vector3 headPos = cameraTransform != null
                    ? cameraTransform.position
                    : transform.position + Vector3.up * 1.6f;
                inPocket = MakeGame.Systems.AirPocketZone.IsInsideAny(headPos);
            }

            survivalStats.isHeadInAirPocket = inPocket;
        }

        /// <summary>
        /// 마우스 입력으로 좌우(플레이어 몸체)/상하(카메라) 시점을 회전시킨다.
        ///
        /// **커서가 잠겨 있을 때만 돈다.** 커서 잠금은 MakeGame.Systems.CursorLockController가 한 곳에서
        /// 판정하고(창 열림 · timeScale 0 · Shift 해제 키), 이 한 조건이 인벤토리·제작·퀘스트·지도 창
        /// 조작, 일시정지, 타이틀·설정·엔딩·사망 화면을 전부 덮는다. 커서가 풀린 동안 마우스를 움직여도
        /// 화면이 따라 돌지 않는다 - 감독이 요청한 "Shift를 누르면 마우스만 움직이고 시야는 그대로"가 이것이다.
        ///
        /// 이동(HandleMove)에는 이 조건을 걸지 않는다. 창을 열어 둔 채 걸을 수 있는 것은 기존 동작이다.
        /// </summary>
        private void HandleLook()
        {
            bool cursorLocked = Cursor.lockState == CursorLockMode.Locked;

            // 잠금 상태가 바뀐 프레임은 회전을 건너뛴다. 잠금 전환 직후 Input.GetAxis("Mouse X")가 큰
            // 값으로 한 번 튀는 경우가 있어, 그대로 쓰면 커서를 다시 잠그는 순간 시야가 홱 돌아간다.
            if (cursorLocked != lookCursorWasLocked)
            {
                lookCursorWasLocked = cursorLocked;
                lookSettleCounter = Mathf.Max(0, lookSettleFrames);
            }

            if (!cursorLocked)
                return;

            if (lookSettleCounter > 0)
            {
                lookSettleCounter--;
                return;
            }

            // [설정] 마우스 감도 배율(0.3~3.0, 기본 1.0)과 Y축 반전.
            // 씬에 직렬화된 lookSensitivity는 **기준선으로 그대로 두고 배율만 곱한다** - 씬 값을 덮어쓰면
            // 이 프로젝트가 반복해서 낸 "코드와 씬 값이 갈라지는" 사고가 그대로 재현된다.
            // GameSettings의 게터는 정적 필드 반환이라(PlayerPrefs는 최초 1회만 읽는다) 프레임당 할당이 0이다.
            float sensitivity = lookSensitivity * MakeGame.Systems.GameSettings.MouseSensitivity;
            float mouseX = Input.GetAxis("Mouse X") * sensitivity;
            float mouseY = Input.GetAxis("Mouse Y") * sensitivity;

            // 반전은 상하(피치)에만 건다 - 좌우 반전은 어떤 게임에도 없는 설정이라 혼란만 준다.
            if (MakeGame.Systems.GameSettings.InvertLookY)
                mouseY = -mouseY;

            transform.Rotate(Vector3.up, mouseX);

            if (cameraTransform != null)
            {
                cameraPitch = Mathf.Clamp(cameraPitch - mouseY, -80f, 80f);
                cameraTransform.localEulerAngles = new Vector3(cameraPitch, 0f, 0f);
            }
        }

        /// <summary>맞거나 때린 순간의 화면 기울기를 조준 각도 위에 얹고 서서히 되돌린다.</summary>
        private void UpdateViewKick()
        {
            if (cameraTransform == null || Time.timeScale <= 0f)
                return;
            viewKick *= Mathf.Exp(-9f * Time.deltaTime);
            bool kicked = viewKick.sqrMagnitude > 0.0025f;
            if (!kicked && !viewKicked)
                return;
            viewKicked = kicked;
            cameraTransform.localEulerAngles = kicked
                ? new Vector3(cameraPitch + viewKick.x, 0f, viewKick.y)
                : new Vector3(cameraPitch, 0f, 0f);
        }

        /// <summary>
        /// 지금 발밑의 수면 높이(m). 파도 연동이 켜져 있으면 화면에 그려지는 파도 높이를 쓴다.
        ///
        /// 떠 있을 때 눈이 수면에서 0.4m밖에 떨어져 있지 않으므로, 판정용 파형이 아니라 **보이는 수면**
        /// (OceanWaves.VisualSurfaceY, 섬 물가에서는 0으로 잦아든다)을 따라가야 화면이 물에 잠기지 않는다.
        ///
        /// **적용 범위(경계)**: 헤엄/걷기 전환과 떠 있는 높이에 쓴다. 산소 판정(SurvivalTickDriver)도 같은
        /// 수면을 본다.
        ///  * 에어포켓 판정(PushAirPocketState)은 평평한 waterLevel을 쓴다.
        ///  * 월드 생성 경로(IslandMeshGenerator.Vegetation의 VegetationSeaLevelY, SeabedFloraSpawner ·
        ///    UnderwaterCaveSpawner의 seaLevel, HazardSpawner의 육상 판정)의 **평면 해수면 가정은
        ///    한 글자도 건드리지 않았다.** 그쪽에 파도를 넣으면 같은 worldSeed에서 배치가 달라져
        ///    월드 생성 결정성이 깨진다. 파도는 런타임 체감 전용이다.
        /// </summary>
        private float CurrentWaterSurfaceY()
        {
            if (!followOceanWaves)
                return waterLevel;

            return waterLevel
                + (MakeGame.Systems.OceanWaves.VisualSurfaceY(transform.position, waterLevel) - waterLevel)
                * oceanWaveFollowScale;
        }

        /// <summary>
        /// WASD 입력으로 수평 이동을 처리하고, 중력/점프로 수직 이동을 처리한다.
        /// 골절 상태이면 이동 속도가 느려진다. 얕은 물에서는 바닥을 딛고 느리게 걷고, 가슴까지 잠기면 헤엄친다.
        /// </summary>
        private void HandleMove()
        {
            // 몸체가 꺼져 있으면(순간 이동 중이거나 시험 도구가 끈 경우) Move가 오류만 낸다.
            if (!controller.enabled)
                return;

            UpdateSprint();
            bool diveAltHeld = Input.GetKey(diveKeyAlt);
            if (!IsSwimming || !diveAltHeld)
                diveKeyCarriedIn = diveAltHeld;

            // [뗏목 조종] 이동 권한을 넘긴 동안에는 WASD/점프를 아예 읽지 않는다. 같은 키가 배 조종에
            // 쓰이므로 여기서 소비하면 갑판 위를 걸어 나가면서 배도 돌아간다. 자세 유지는 전적으로
            // RaftStructure.CarryRider가 맡는다(그쪽이 뗏목 로컬 좌표를 보존해 Move를 부른다).
            if (MovementSuspended)
            {
                // 중력 누적을 비워 둔다 - 조종을 그만두는 순간 그동안 쌓인 낙하 속도로 갑판을 뚫지 않게.
                verticalVelocity = Vector3.zero;
                StopSwimming();
                return;
            }

            // [신체 스킬 배선] 지상 이동 속도에 신체 스킬 배율을 곱한다(단일 소스:
            // PlayerSkills.GetPhysicalMoveSpeedMultiplier, Lv1 = 1.0 / Lv10 = 1.09).
            // Lv1에서 정확히 1f라 `moveSpeed * 1f == moveSpeed`가 되어 기존 동작과 비트 단위로 같다.
            // 여기(=지상 기본 속도)에 곱하므로 뒤에 붙는 골절 감속·구르기 경직·달리기 배율이 모두
            // 이 값 위에서 계산된다. 수영 속도(HandleSwimMove)와 구르기 대시(HandleDodgeMove)는 이
            // speed를 쓰지 않으므로 영향을 받지 않는다 - 신체 스킬 효과의 정의가 "지상 이동 속도"다.
            float speed = moveSpeed * (playerSkills != null ? playerSkills.GetPhysicalMoveSpeedMultiplier() : 1f);
            if (survivalStats != null && survivalStats.hasBrokenBone)
                speed *= brokenBoneSpeedMultiplier;

            // [회피] 구른 직후의 짧은 경직. 무적 프레임 대신 이것이 회피의 대가다.
            if (dodgeRecoveryTimer > 0f)
                speed *= Mathf.Clamp01(dodgeRecoverySpeedMultiplier);

            float h = Input.GetAxis("Horizontal");
            float v = Input.GetAxis("Vertical");

            float submersion = CurrentWaterSurfaceY() - transform.position.y;
            bool wasSwimming = IsSwimming;
            IsSwimming = ledgeTimer > 0f
                || SwimMotion.NextSwimming(IsSwimming, submersion, controller.isGrounded);
            if (IsSwimming)
            {
                // 물에 들어가는 순간 구르기는 끝난다. 수영 이동은 중력도 접지도 쓰지 않아
                // 대시 벡터를 그대로 이어 붙이면 물 위로 튀어 오른다.
                CancelDodge();
                SetSwimNearPlane(true);
                if (!wasSwimming)
                    EnterWater();
                HandleSwimMove(h, v, submersion);
                return;
            }
            StopSwimming();
            speed *= SwimMotion.WadeSpeedFactor(submersion) * MakeGame.Systems.DragCrate.SpeedFactor;
            if (IsSprinting)
                speed *= runSpeedMultiplier;

            // [회피] 구르는 동안에는 WASD를 읽지 않는다(방향은 시작 시점에 고정).
            if (dodgeActiveTimer > 0f)
            {
                HandleDodgeMove();
                return;
            }

            Vector3 move = (transform.right * h + transform.forward * v).normalized * speed;

            if (controller.isGrounded)
            {
                verticalVelocity.y = -1f;
                if (Input.GetButtonDown("Jump"))
                    verticalVelocity.y = jumpForce;
            }
            else
            {
                verticalVelocity.y += gravity * Time.deltaTime;
            }

            Vector3 finalMove = move + verticalVelocity + ConsumePush();
            controller.Move(finalMove * Time.deltaTime);
        }

        /// <summary>이번 프레임에 더할 밀려나는 속도. 부를 때마다 잦아든다.</summary>
        private Vector3 ConsumePush()
        {
            Vector3 push = pushVelocity;
            pushVelocity *= Mathf.Exp(-6f * Time.deltaTime);
            return push;
        }

        /// <summary>
        /// 이번 프레임에 달리는지 정하고 기력을 줄이거나 채운다. 앞으로 갈 때만 달린다.
        /// 헤엄, 뗏목 조종, 구르기, 골절, 무릎보다 깊은 물에서는 달리지 못하고 그동안 기력이 찬다.
        /// 점프와 헤엄에는 기력을 쓰지 않는다.
        /// </summary>
        private void UpdateSprint()
        {
            bool canRun = !MovementSuspended && !IsSwimming && MakeGame.Systems.DragCrate.Dragged == null
                && dodgeActiveTimer <= 0f && dodgeRecoveryTimer <= 0f
                && (survivalStats == null || !survivalStats.hasBrokenBone)
                && CurrentWaterSurfaceY() - transform.position.y < 0.5f;
            IsSprinting = stamina.Tick(IsRunKeyHeld && canRun && Input.GetAxis("Vertical") > 0.1f, Time.deltaTime);
            MakeGame.UI.SurvivalHudUI.SetStamina(stamina.Ratio, stamina.Winded);
        }

        /// <summary>
        /// 물에 막 들어왔을 때의 상태를 정한다. 걷던 속도는 이어 가고, 높은 데서 떨어졌으면 그 기세로 잠긴다.
        /// </summary>
        private void EnterWater()
        {
            Vector3 entry = controller.velocity;
            float fall = Mathf.Min(0f, verticalVelocity.y);
            IsDiving = fall < -SwimMotion.PlungeSpeed;
            swimVelocity = Vector3.ClampMagnitude(new Vector3(entry.x, 0f, entry.z), swimSpeed)
                + Vector3.up * (IsDiving ? fall * SwimMotion.PlungeKeep : 0f);
        }

        /// <summary>
        /// 헤엄칠 때의 이동을 처리한다. 가만히 있으면 가슴까지 잠긴 채 수면에 떠서 파도를 따라 오르내린다.
        /// diveKey를 누르거나 크게 내려다보며 앞으로 가면 잠수하고, 물속에서는 보는 방향으로 헤엄친다.
        /// 점프 키로 떠오른다. 상태와 속도 계산은 SwimMotion이 한다.
        /// </summary>
        private void HandleSwimMove(float h, float v, float submersion)
        {
            // 오리발(소지 패시브) 보정. 캐시 갱신은 인벤토리 변경 이벤트에서만 일어난다(RefreshPassiveEquipment).
            // 부력(buoyancy)은 수면 가까이에서 "입력 없이 떠오르는" 수동적인 움직임이라 이동 속도 보정 대상에서 제외한다.
            float finMultiplier = hasSwimFins && finSwimSpeedMultiplier > 0f ? finSwimSpeedMultiplier : 1f;

            Vector3 direction = (transform.right * h + transform.forward * v).normalized;
            float speed = swimSpeed * finMultiplier * MakeGame.Systems.DragCrate.SpeedFactor;
            IsSwimStroking = direction != Vector3.zero;

            float verticalInput = 0f;
            if (Input.GetButton("Jump"))
                verticalInput += 1f;
            if (Input.GetKey(diveKey) || (Input.GetKey(diveKeyAlt) && !diveKeyCarriedIn))
                verticalInput -= 1f;

            IsDiving = SwimMotion.NextDiving(IsDiving, submersion, verticalInput, v, cameraPitch, swimVelocity.y);
            if (IsDiving)
            {
                Vector3 look = cameraTransform != null ? cameraTransform.forward : transform.forward;
                Vector3 stroke = SwimMotion.Stroke(Vector3.ClampMagnitude(transform.right * h + look * v, 1f),
                    speed, verticalInput * swimVerticalSpeed * finMultiplier);
                bool alongFloor = controller.isGrounded && stroke.y < 0f;
                if (alongFloor)
                    stroke = SwimMotion.AlongFloor(stroke);
                if (swimDashTimer > 0f)
                {
                    swimDashTimer -= Time.deltaTime;
                    swimVelocity = swimDashDirection * SwimDashSpeed;
                }
                swimVelocity = SwimMotion.DiveVelocity(swimVelocity, stroke, submersion, buoyancy, Time.deltaTime);
                if (alongFloor)
                    swimVelocity.y = -0.5f; // 살짝 눌러 두어야 다음 프레임에도 바닥에 닿은 것으로 나온다
            }
            else
            {
                swimDashTimer = 0f;
                float bob = Mathf.Sin(Time.time * 2.1f) * 0.05f;
                float rise = SwimMotion.VerticalSpeed(
                    submersion, verticalInput, buoyancy, swimVerticalSpeed * finMultiplier, bob);
                swimVelocity.y = 0f;
                swimVelocity = SwimMotion.DiveVelocity(swimVelocity, direction * speed, submersion, 0f, Time.deltaTime);
                swimVelocity.y = rise;
            }
            if (TickLedgeClimb(direction, verticalInput < 0f))
                swimVelocity = direction * speed
                    + Vector3.up * (transform.position.y < ledgeTopY ? LedgeClimbSpeed : 0f);

            CollisionFlags hit = controller.Move((swimVelocity + ConsumePush()) * Time.deltaTime);
            // 벽이나 바닥에 닿으면 막힌 쪽 속도를 버린다. 남겨 두면 돌아설 때 벽에 붙어 있는 느낌이 난다.
            if (hit != CollisionFlags.None && Time.deltaTime > 0f)
                swimVelocity = SwimMotion.AfterHit(swimVelocity, controller.velocity);
            if ((hit & CollisionFlags.Sides) != 0 && ledgeTimer <= 0f && verticalInput >= 0f
                && FindLedge(direction, submersion))
                ledgeTimer = LedgePushSeconds;

            // 수영 중에는 중력 누적을 초기화해, 물 밖으로 나가는 순간 급격히 낙하하지 않게 한다.
            verticalVelocity = Vector3.zero;
        }

        /// <summary>헤엄 상태를 푼다. 걷기로 돌아가거나 뗏목 조종에 이동을 넘길 때 부른다.</summary>
        private void StopSwimming()
        {
            IsSwimming = false;
            IsSwimStroking = false;
            IsDiving = false;
            swimDashTimer = 0f;
            ledgeTimer = 0f;
            SetSwimNearPlane(false);
        }

        /// <summary>
        /// 헤엄치는 동안 카메라의 가까운 면을 당긴다. 눈이 수면에 가까워, 원래 거리로는 내려다볼 때
        /// 화면 아래쪽이 수면을 뚫어 물이 사라져 보인다. 헤엄을 마치면 원래 값으로 되돌린다.
        /// </summary>
        private void SetSwimNearPlane(bool swimming)
        {
            if (swimming == (normalNearPlane > 0f) || cameraTransform == null)
                return;
            if (viewCamera == null && !cameraTransform.TryGetComponent(out viewCamera))
                return;

            if (swimming)
            {
                normalNearPlane = viewCamera.nearClipPlane;
                viewCamera.nearClipPlane = Mathf.Min(normalNearPlane, SwimNearPlane);
            }
            else
            {
                viewCamera.nearClipPlane = normalNearPlane;
                normalNearPlane = 0f;
            }
        }

        /// <summary>
        /// 턱에 올라서는 중이면 남은 시간을 줄이고 true를 돌려준다. 턱 높이에 이르기 전에는 시간을 줄이지 않는다.
        /// 키를 놓거나 잠수하거나, 턱이 사라지면(뗏목이 떠나면) 그만둔다.
        /// </summary>
        private bool TickLedgeClimb(Vector3 direction, bool diving)
        {
            if (ledgeTimer <= 0f)
                return false;

            if (direction == Vector3.zero || diving)
            {
                ledgeTimer = 0f;
                return false;
            }

            if (transform.position.y >= ledgeTopY)
                ledgeTimer -= Time.deltaTime;
            else if (!FindLedge(direction, CurrentWaterSurfaceY() - transform.position.y))
                ledgeTimer = 0f;
            return ledgeTimer > 0f;
        }

        /// <summary>
        /// 나아가는 쪽 바로 앞에 딛고 올라설 턱이 있는지 위에서 아래로 재고, 있으면 그 높이를 ledgeTopY에 적는다.
        /// 수면 위 LedgeReach보다 높은 것, 계단처럼 그냥 넘을 수 있는 것, 살아 있는 짐승의 등은 턱이 아니다.
        /// </summary>
        private bool FindLedge(Vector3 direction, float submersion)
        {
            if (direction == Vector3.zero || !SwimMotion.CanClimbOut(submersion))
                return false;

            float feetY = transform.position.y;
            float topY = Mathf.Max(feetY, feetY + submersion) + LedgeReach;
            Vector3 origin = transform.position + direction * (controller.radius + 0.35f);
            origin.y = topY;
            float reach = topY - feetY - controller.stepOffset;
            if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, reach,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                return false;
            if (hit.normal.y < 0.7f
                || hit.collider.GetComponentInParent<MakeGame.Systems.HazardSource>() != null
                || hit.collider.GetComponentInParent<MakeGame.Systems.HuntableCreature>() != null)
                return false;

            ledgeTopY = hit.point.y + 0.05f;
            return true;
        }
    }
}
