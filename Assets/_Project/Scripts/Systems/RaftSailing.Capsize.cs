using System.Collections.Generic;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 배가 완전히 뒤집히는 것(사용자 결정 2027-01-01, Stranded Deep 참고).
    ///
    ///  · 짐, 사람, 파도, 부딪힘을 합친 기울기가 <see cref="CapsizeTilt"/>를 넘은 채로 버티면 뒤집힌다.
    ///    바로 뒤집지 않고 <see cref="CapsizeSeconds"/>초를 주며, 그동안 소리와 글로 알린다.
    ///  · 뒤집히면 타고 있던 사람은 물에 떨어지고, 상자마다 짐의 절반이 쏟아져 물에 뜨고, 불이 꺼진다.
    ///    배와 그 위에 지은 것은 부서지지 않는다.
    ///  · 물에서 배를 보고 E로 몇 번 밀면 다시 선다.
    ///  · 얕은 물이나 사람이 타지 않은 배는 뒤집히지 않는다.
    /// </summary>
    public partial class RaftSailing
    {
        /// <summary>이 각(도)을 넘으면 뒤집힐 위험이 쌓인다.</summary>
        public const float CapsizeTilt = 15f;

        /// <summary>위험이 시작되고 뒤집힐 때까지(초). 아주 심하게 쏠리면 절반까지 줄어든다.</summary>
        public const float CapsizeSeconds = 8f;

        /// <summary>이 각을 넘으면 갑판에 서 있지 못하고 물에 떨어진다(도).</summary>
        public const float ThrowOffAngle = 55f;

        private const float RollSeconds = 1.9f;

        /// <summary>다시 세운 뒤 이 시간(초) 동안은 뒤집히지 않는다. 짐을 옮길 틈이다.</summary>
        private const float RightedGraceSeconds = 20f;

        /// <summary>이보다 얕으면 돛대가 바닥에 닿아 뒤집힐 수 없다(m).</summary>
        private const float CapsizeMinDepth = 2.5f;

        private const float PushInterval = 0.5f;
        private const float PushForgetSeconds = 5f;

        /// <summary>뒤집힌 채 떠 있거나 그리로 넘어가는 중인가.</summary>
        public bool Capsized { get; private set; }

        /// <summary>배가 돌아간 각(도). 0이면 바로 서 있고 180이면 완전히 뒤집혔다.</summary>
        public float CapsizeAngle { get; private set; }

        /// <summary>도는 축(로컬).</summary>
        public Vector3 CapsizeAxis { get; private set; } = Vector3.forward;

        /// <summary>뒤집힌 배의 통나무 바닥이 물 위로 드러나게 띄우는 높이(m).</summary>
        public float CapsizeLift =>
            0.3f * Mathf.Clamp01((CapsizeAngle <= 180f ? CapsizeAngle : 360f - CapsizeAngle) / 180f);

        /// <summary>곧 뒤집힌다. 지금 짐이나 자리를 옮기면 막을 수 있다.</summary>
        public bool CapsizeDanger { get; private set; }

        private Vector2 rawListDegrees;
        private Vector2 heelDegrees;
        private float capsizeDangerSeconds;
        private float capsizeRate = 1f;
        private float creakTimer;
        private float depthTimer;
        private bool deepEnough;
        private float rollProgress;
        private bool rolling;
        private bool thrownOff;
        private float rightedGrace;
        private int pushes;
        private float pushCooldown;
        private float pushForget;
        private readonly List<Campfire> fireBuffer = new List<Campfire>();

        /// <summary>배를 세우는 데 필요한 밀기 횟수. 큰 배일수록 많다.</summary>
        private int PushesNeeded => Mathf.Clamp(Mathf.CeilToInt(raft.BaseTileCount / 3f) + 1, 2, 6);

        private void UpdateCapsizeDanger(float dt)
        {
            rightedGrace = Mathf.Max(0f, rightedGrace - dt);

            Vector2 heel = heelDegrees + SwayDegrees + raft.WaveTiltDegrees * 0.5f;
            bool tipping = raft.BaseTileCount > 0 && rightedGrace <= 0f && !IsBeached
                && heel.magnitude >= CapsizeTilt && raft.IsRiderAboard && IsDeepEnough(dt);

            if (!tipping)
            {
                capsizeDangerSeconds = Mathf.Max(0f, capsizeDangerSeconds - dt);
                CapsizeDanger = false;
                return;
            }

            capsizeRate = Mathf.Lerp(1f, 2f, Mathf.InverseLerp(CapsizeTilt, CapsizeTilt * 2f, heel.magnitude));
            capsizeDangerSeconds += dt * capsizeRate;

            if (!CapsizeDanger)
            {
                CapsizeDanger = true;
                creakTimer = 0f;
                MakeGame.UI.SaveNoticeUI.Show(DescribeCapsizeDanger());
            }

            // 삐걱거리는 소리가 점점 잦아진다.
            creakTimer -= dt;
            if (creakTimer <= 0f)
            {
                creakTimer = Mathf.Lerp(2f, 0.6f, capsizeDangerSeconds / CapsizeSeconds);
                AudioManager.Instance?.PlayHit();
            }

            if (capsizeDangerSeconds >= CapsizeSeconds)
                StartCapsize(heel);
        }

        private bool IsDeepEnough(float dt)
        {
            depthTimer -= dt;
            if (depthTimer <= 0f)
            {
                depthTimer = 1f;
                float ground = raft.SampleTerrainHeight(raft.HullBasePosition, out bool hit);
                deepEnough = !hit || ground < raft.HullBasePosition.y - CapsizeMinDepth;
            }
            return deepEnough;
        }

        private void StartCapsize(Vector2 heel)
        {
            // 가라앉은 쪽(로컬). +roll은 오른쪽을 들고 +pitch는 뱃머리를 내린다.
            // 배는 옆으로 넘어가는 편이 쉬우므로 앞뒤로만 쏠린 때가 아니면 옆으로 넘긴다.
            Vector3 low = Mathf.Abs(heel.y) >= Mathf.Abs(heel.x) * 0.35f
                ? new Vector3(heel.y < 0f ? 1f : -1f, 0f, 0f)
                : new Vector3(0f, 0f, heel.x > 0f ? 1f : -1f);

            CapsizeAxis = Vector3.Cross(Vector3.up, low);
            Capsized = true;
            rolling = true;
            thrownOff = false;
            rollProgress = 0f;
            CapsizeAngle = 0.01f;
            CapsizeDanger = false;
            capsizeDangerSeconds = 0f;
            pushes = 0;
            Speed = 0f;
            ExitSteering();
            AudioManager.Instance?.PlayBreak();
        }

        /// <summary>뒤집혔거나 도는 중이면 그 처리만 하고 true. 이동안 항해와 침수는 쉰다.</summary>
        private bool TickCapsized(float dt)
        {
            if (!Capsized && CapsizeAngle <= 0f)
                return false;

            Speed = 0f;
            ActivePropulsion = RaftPart.None;
            FloodUnits = 0f;
            FloodWarning = false;
            StabilityWarning = false;
            SwayDegrees = Vector2.zero;
            swayVelocity = Vector2.zero;
            heelDegrees = Vector2.zero;

            float ease = 1f - Mathf.Exp(-ListFollowRate * 2f * dt);
            HullSinkMeters = Mathf.Lerp(HullSinkMeters, 0f, ease);
            ListDegrees = ListDegrees * (1f - ease);

            pushCooldown = Mathf.Max(0f, pushCooldown - dt);
            pushForget = Mathf.Max(0f, pushForget - dt);
            if (pushForget <= 0f)
                pushes = 0;

            if (!rolling)
                return true;

            rollProgress = Mathf.Min(1f, rollProgress + dt / RollSeconds);
            float eased = rollProgress * rollProgress * (3f - 2f * rollProgress);

            if (Capsized)
            {
                CapsizeAngle = Mathf.Max(0.01f, 180f * eased);
                if (!thrownOff && CapsizeAngle > ThrowOffAngle)
                {
                    thrownOff = true;
                    raft.ThrowRiderOff();
                    SpillCargo();
                    DouseFires();
                    MakeGame.UI.SaveNoticeUI.Show("배가 뒤집혔습니다. 물에서 배를 보고 E로 밀어 세우세요.");
                }
            }
            else
            {
                CapsizeAngle = 180f + 180f * eased;
            }

            if (rollProgress < 1f)
                return true;

            rolling = false;
            if (!Capsized)
            {
                CapsizeAngle = 0f;
                rightedGrace = RightedGraceSeconds;
                InvalidateLoadScan();
            }
            return true;
        }

        /// <summary>상자마다 짐의 절반이 바다에 쏟아져 꾸러미로 떠 있다. 나머지는 상자 안에 걸려 남는다.</summary>
        private void SpillCargo()
        {
            var spilled = new List<MakeGame.Player.InventoryItem>();
            for (int i = 0; i < chestBuffer.Count; i++)
            {
                StorageChest chest = chestBuffer[i];
                if (chest == null || chest.State.items.Count <= 0)
                    continue;

                int lost = (chest.State.items.Count + 1) / 2;
                for (int at = LastLosable(chest); lost > 0 && at >= 0; lost--, at = LastLosable(chest))
                {
                    spilled.Add(chest.State.items[at]);
                    chest.State.items.RemoveAt(at);
                }
                chest.NotifyChanged();
            }
            GroundBundle.Spill(spilled, raft.transform.position);
            InvalidateLoadScan();
        }

        /// <summary>상자에서 잃을 수 있는 맨 뒤의 짐 자리. 다시 구할 수 없는 물건은 건너뛴다. 없으면 -1.</summary>
        private static int LastLosable(StorageChest chest)
        {
            for (int i = chest.State.items.Count - 1; i >= 0; i--)
            {
                var item = chest.State.items[i];
                if (item == null || item.data == null || !SecretRecipes.StaysInCargo(item.data.itemName))
                    return i;
            }
            return -1;
        }

        private static bool RemoveLastLosable(StorageChest chest)
        {
            int at = LastLosable(chest);
            if (at < 0)
                return false;
            chest.State.items.RemoveAt(at);
            return true;
        }

        private void DouseFires()
        {
            raft.GetComponentsInChildren(true, fireBuffer);
            for (int i = 0; i < fireBuffer.Count; i++)
                fireBuffer[i].isLit = false;
            fireBuffer.Clear();
        }

        /// <summary>뒤집힌 배를 한 번 민다. 이어서 몇 번 밀면 바로 선다.</summary>
        public void PushUpright()
        {
            if (!Capsized || rolling || pushCooldown > 0f)
                return;

            pushCooldown = PushInterval;
            pushForget = PushForgetSeconds;
            pushes++;
            AudioManager.Instance?.PlayHit();

            if (pushes < PushesNeeded)
                return;

            pushes = 0;
            Capsized = false;
            rolling = true;
            rollProgress = 0f;
            CapsizeAngle = 180f;
            raft.ThrowRiderOff(); // 바닥에 올라서 있었다면 돌아오는 갑판에 끼이지 않게 옆으로 뺀다.
            AudioManager.Instance?.PlayCraftSuccess();
        }

        /// <summary>저장된 뒤집힌 상태를 그대로 되살린다.</summary>
        public void RestoreCapsized()
        {
            Capsized = true;
            rolling = false;
            CapsizeAxis = Vector3.forward;
            CapsizeAngle = 180f;
        }

        public string DescribeCapsizeDanger()
        {
            float left = Mathf.Max(0f, CapsizeSeconds - capsizeDangerSeconds) / Mathf.Max(1f, capsizeRate);
            return $"[위험] 배가 뒤집히려 한다 - 반대쪽으로 가거나 짐을 옮겨라 · {Mathf.CeilToInt(left)}초";
        }

        public string DescribeRighting()
        {
            return rolling
                ? "배가 도는 중"
                : $"이어서 밀면 바로 선다 ({pushes}/{PushesNeeded}) · 상자의 짐은 물속에서도 꺼낼 수 있다";
        }
    }
}
