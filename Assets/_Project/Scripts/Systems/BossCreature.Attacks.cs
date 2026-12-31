using UnityEngine;
using MakeGame.UI;

namespace MakeGame.Systems
{
    /// <summary>
    /// 보스의 공격. 모든 공격은 예고, 공격, 빈틈의 순서로 흐르고, 피해는 공격이 닿는 순간에만 들어간다.
    ///
    /// 물기는 처음부터 쓴다. 2단계(체력 70% 아래)부터는 멀리서 몸을 겨눈 뒤 곧게 돌진하고, 대왕 곰치는
    /// 두 번 이어 물며, 심해 괴수는 가까이 붙은 플레이어를 촉수로 휩쓴다. 방향은 예고가 끝나는 순간에 정해지므로
    /// 물속 대시로 옆으로 비키면 빗나가고, 그 뒤의 빈틈에는 피해가 더 들어간다.
    /// </summary>
    public partial class BossCreature
    {
        private enum Act { None, BiteWindup, Bite, ChargeWindup, Charge, SweepWindup, Rest }

        private static readonly float[] BiteWindups = { 0.65f, 0.5f, 0.75f };
        private static readonly float[] BiteSpeeds = { 9f, 9f, 7f };
        private const float BiteSeconds = 0.35f;
        private const float BiteStartReach = 3.8f;      // 입 앞 이 거리(m) 안에서 물기를 시작한다
        private const float TurnAroundDistance = 14f;
        private const float PassDistance = 4.5f;
        private const float BiteRest = 1.3f;
        private const float ChargeWindupSeconds = 0.9f;
        private const float ChargeRest = 1.8f;
        private const float SweepWindupSeconds = 1.1f;
        private const float SweepRadius = 7f;
        private const float SweepCooldownSeconds = 9f;
        private const float RestDamage = 1.5f;          // 빈틈에 맞으면 이만큼 더 아프다
        private const float SinkSeconds = 3.2f;

        private Act act;
        private float actTimer;
        private float attackCooldown;
        private float sweepCooldown;
        private int bitesLeft;
        private bool landed;
        private bool passing;           // 플레이어를 지나쳐 거리를 벌리는 중
        private Vector3 lungeDirection;

        private float sinkTimer = -1f;
        private Vector3 sinkFrom;
        private Quaternion sinkRotation;

        /// <summary>공격을 멈추고 처음 상태로 돌아간다. 쫓기를 그만두거나 쓰러졌을 때.</summary>
        private void StopAttack()
        {
            act = Act.None;
            hazard.IncomingScale = 1f;
            if (visual != null)
                visual.AttackJaw = -1f;
        }

        private void Enter(Act next, float seconds)
        {
            act = next;
            actTimer = seconds;
            landed = false;
            hazard.IncomingScale = next == Act.Rest ? RestDamage : 1f;
            if (visual != null)
                visual.AttackJaw = next == Act.None ? -1f : next == Act.Bite ? 0f : next == Act.Rest ? 0.4f : 1f;
            if (next == Act.BiteWindup)
                CombatSounds.PlayAt(CombatSound.Growl, transform.position, 0.9f, 0.7f);
            else if (next == Act.ChargeWindup || next == Act.SweepWindup)
                CombatSounds.PlayAt(CombatSound.BossRoar, transform.position);
            else if (next == Act.Bite || next == Act.Charge)
                CombatSounds.PlayAt(CombatSound.WaterRush, transform.position);
        }

        /// <summary>
        /// 쫓는 동안의 한 프레임. 어디를 향해 얼마나 빠르게 움직일지 정하고, 때가 되면 공격한다.
        /// </summary>
        private void UpdateChase(float dt, Vector3 aim, float playerDistance)
        {
            CombatHudUI.ShowBoss(hazard, this);
            attackCooldown -= dt;
            sweepCooldown -= dt;
            chargeCooldownTimer -= dt;
            actTimer -= dt;
            float chaseSpeed = ChaseSpeeds[kind] * PhaseSpeedScale[phase - 1];

            switch (act)
            {
                case Act.None:
                    // 몸에 붙은 플레이어는 물 수 없다. 앞으로 지나쳐 거리를 벌린 뒤, 속도를 죽이고 돌아서서 다시 덤빈다.
                    // 그냥 쫓기만 하면 플레이어 둘레를 맴돌게 된다.
                    float nose = HitboxSizes[kind].z * 0.5f;
                    if (playerDistance < nose + 0.8f)
                        passing = true;
                    else if (playerDistance > nose + PassDistance)
                        passing = false;
                    if (passing)
                        Steer(dt, transform.position + transform.forward * 10f, chaseSpeed);
                    else if (playerDistance < TurnAroundDistance && Vector3.Angle(transform.forward, aim - transform.position) > 30f)
                        Steer(dt * 1.5f, aim, chaseSpeed * 0.2f);
                    else
                        Steer(dt, aim, chaseSpeed);
                    ChooseAttack(aim, playerDistance);
                    break;

                case Act.BiteWindup:
                    Steer(dt, aim, chaseSpeed * 0.45f);
                    if (actTimer <= 0f)
                    {
                        lungeDirection = transform.forward;
                        Enter(Act.Bite, BiteSeconds);
                    }
                    break;

                case Act.Bite:
                    Steer(dt, transform.position + lungeDirection * 10f, BiteSpeeds[kind]);
                    TryLand(aim, HitboxSizes[kind].z * 0.5f - 1.8f);
                    if (actTimer > 0f)
                        break;
                    if (--bitesLeft > 0)
                        Enter(Act.BiteWindup, 0.35f);
                    else
                        Rest(BiteRest);
                    break;

                case Act.ChargeWindup:
                    // 제자리에서 몸을 돌려 겨눈다. 끝나는 순간의 방향으로 곧게 나아간다.
                    Steer(dt * 1.6f, aim, 0f);
                    if (actTimer <= 0f)
                    {
                        lungeDirection = transform.forward;
                        Enter(Act.Charge, ChargeSeconds);
                    }
                    break;

                case Act.Charge:
                    Steer(dt, transform.position + lungeDirection * 10f, ChargeSpeeds[kind]);
                    TryLand(aim, -HitboxSizes[kind].z * 0.5f);
                    if (actTimer <= 0f)
                    {
                        chargeCooldownTimer = ChargeCooldownSeconds;
                        Rest(landed ? BiteRest : ChargeRest);
                    }
                    break;

                case Act.SweepWindup:
                    Steer(dt, aim, 0f);
                    if (actTimer > 0f)
                        break;
                    EffectBuilder.PlayHitBurst(transform.position + transform.forward * 2f);
                    CombatSounds.PlayAt(CombatSound.WaterRush, transform.position, 1f, 0.7f);
                    if (playerDistance <= SweepRadius)
                        hazard.Strike(6f);
                    sweepCooldown = SweepCooldownSeconds;
                    Rest(ChargeRest);
                    break;

                case Act.Rest:
                    Steer(dt * 0.35f, aim, 1.6f);
                    if (actTimer <= 0f)
                    {
                        attackCooldown = BaseAttackCooldowns[kind] * PhaseCooldownScale[phase - 1] * 0.5f;
                        Enter(Act.None, 0f);
                    }
                    break;
            }
        }

        private void Rest(float seconds) => Enter(Act.Rest, seconds);

        /// <summary>거리와 단계에 맞는 공격을 고른다. 맞지 않으면 계속 쫓는다.</summary>
        private void ChooseAttack(Vector3 aim, float playerDistance)
        {
            if (attackCooldown > 0f)
                return;

            Vector3 mouth = transform.position + transform.forward * (HitboxSizes[kind].z * 0.5f);
            bool ahead = Vector3.Angle(transform.forward, aim - transform.position) < 32f;
            if (phase >= 2 && kind == (int)BossKind.AbyssHorror && sweepCooldown <= 0f && playerDistance < SweepRadius - 1f)
                Enter(Act.SweepWindup, SweepWindupSeconds);
            else if (ahead && (aim - mouth).magnitude < BiteStartReach)
            {
                bitesLeft = phase >= 2 && kind == (int)BossKind.GiantMoray ? 2 : 1;
                Enter(Act.BiteWindup, BiteWindups[kind]);
            }
            else if (phase >= 2 && chargeCooldownTimer <= 0f && playerDistance > ChargeMinRange && playerDistance < ChargeMaxRange)
                Enter(Act.ChargeWindup, ChargeWindupSeconds);
        }

        /// <summary>몸 앞쪽(fromZ부터 입 앞까지)에 플레이어가 들어왔으면 한 번 맞힌다.</summary>
        private void TryLand(Vector3 aim, float fromZ)
        {
            if (landed)
                return;
            Vector3 local = transform.InverseTransformPoint(aim);
            Vector3 half = HitboxSizes[kind] * 0.5f;
            if (Mathf.Abs(local.x) > half.x + 0.6f || Mathf.Abs(local.y) > half.y + 0.7f || local.z < fromZ || local.z > half.z + 1.2f)
                return;
            landed = true;
            hazard.Strike(6f);
        }

        /// <summary>쓰러진 몸이 뒤집히며 가라앉는다. 다 가라앉으면 true다.</summary>
        private bool UpdateSinking()
        {
            if (sinkTimer < 0f)
            {
                sinkTimer = 0f;
                sinkFrom = transform.position;
                sinkRotation = transform.rotation;
                StopAttack();
                GetComponent<Collider>().enabled = false;
                CombatSounds.PlayAt(CombatSound.BossRoar, sinkFrom, 1f, 0.7f);
            }
            sinkTimer += Time.deltaTime;
            float t = Mathf.Clamp01(sinkTimer / SinkSeconds);
            float floor = SeabedGenerator.TrySampleSeabed(sinkFrom, out float seabed) ? seabed + 0.5f : sinkFrom.y - 8f;
            transform.SetPositionAndRotation(
                new Vector3(sinkFrom.x, Mathf.Max(Mathf.Min(floor, sinkFrom.y), sinkFrom.y - 6f * t * t), sinkFrom.z),
                sinkRotation * Quaternion.Euler(0f, 0f, 165f * Mathf.SmoothStep(0f, 1f, t)));
            return sinkTimer >= SinkSeconds;
        }
    }
}
