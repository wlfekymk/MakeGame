using UnityEngine;
using MakeGame.Player;
using MakeGame.UI;

namespace MakeGame.Systems
{
    /// <summary>
    /// 일반 상어가 배를 들이받는 습격. 둘레를 돌며 지느러미를 보이고, 배를 향해 돌아서서 예고한 뒤 돌진한다.
    /// 배가 움직여도 놓치지 않도록 배를 기준으로 헤엄친다. 창에 맞으면 물러가고, 사람이 물에 빠지면 사람을 노린다.
    /// 끝나면 원래 살던 자리로 돌아간다.
    /// </summary>
    public partial class HazardBrain
    {
        private enum Raid { None, Approach, Orbit, Windup, Charge, Dive, Leave, Hunt }

        private const float FinDepth = 0.3f;          // 이 깊이에서 등지느러미가 물 위로 나온다
        private const float DiveDepth = 3f;
        private const float NoseLength = 1.4f;
        private const float LeaveSeconds = 9f;
        private const float HuntLeash = 65f;          // 물에 빠진 사람이 이만큼 멀어지면 집으로 돌아간다

        private Raid raid;
        private RaftStructure raidRaft;
        private Vector3 raidRaftLast;
        private Vector3 raidHome;
        private float raidTimer;
        private float raidSide = 1f;
        private int ramsLeft;
        private bool finNoticed;

        /// <summary>지금 배를 습격하러 보낼 수 있는지.</summary>
        internal bool CanRaid => ready && raid == Raid.None && style.swimming && Unaware;

        /// <summary>습격을 시작한다. from은 상어가 나타날 자리(배에서 떨어진 깊은 물).</summary>
        internal bool BeginRaid(RaftStructure raft, Vector3 from)
        {
            if (!CanRaid || raft == null)
                return false;
            raidHome = home;
            raidRaft = raft;
            raidRaftLast = raft.transform.position;
            ramsLeft = SharkRamRules.Rams(Roll());
            raidSide = Roll() < 0.5f ? -1f : 1f;
            finNoticed = false;
            push = Vector3.zero;
            from.y = seaLevel - DiveDepth;
            transform.position = from;
            Vector3 to = raidRaftLast - from;
            facing = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            SetRaid(Raid.Approach, 30f);
            return true;
        }

        private void SetRaid(Raid next, float seconds)
        {
            raid = next;
            raidTimer = seconds;
            // 몸의 자세(Menace)와 급소 판정은 평소의 단계를 그대로 따른다.
            phase = next == Raid.Windup ? Phase.Windup : next == Raid.Charge ? Phase.Strike
                : next == Raid.Dive ? Phase.Recover : Phase.Circle;
        }

        /// <summary>습격을 끝내고 원래 자리로 돌아간다.</summary>
        private void EndRaid(bool goHome)
        {
            raid = Raid.None;
            raidRaft = null;
            home = raidHome;
            if (goHome)
            {
                transform.position = home;
                push = Vector3.zero;
                Enter(Phase.Idle);
            }
        }

        /// <summary>습격 중이면 한 프레임 움직이고 true. 평소의 생각을 해야 하면 false다.</summary>
        private bool TickRaid(float dt)
        {
            if (raid == Raid.None)
                return false;
            if (!hazard.IsActive || hazard.IsDying)
            {
                EndRaid(false);      // 죽은 자리에 그대로 두고, 되살아날 때 원래 자리로 간다
                return false;
            }
            if (raid == Raid.Hunt)
            {
                Transform prey = GroundWalker.FindPlayer();
                if (prey != null && (prey.position - transform.position).sqrMagnitude > HuntLeash * HuntLeash)
                    EndRaid(true);
                return false;
            }
            if (raid != Raid.Leave && !SharkRaid.CanRam(raidRaft))
            {
                // 배에서 떨어진 사람이 물에 있으면 이제 그 사람을 노린다. 아니면 물러간다.
                if (raidRaft != null && !raidRaft.IsRiderAboard && SharkRaid.IsDeep(transform.position))
                {
                    home = transform.position;
                    raid = Raid.Hunt;
                    Enter(Phase.Approach);
                    return false;
                }
                SetRaid(Raid.Leave, LeaveSeconds);
            }
            if (hazard.IsStaggered)
            {
                if (raidRaft != null)
                    raidRaftLast = raidRaft.transform.position;
                return false;
            }

            raidTimer -= dt;
            Vector3 offset = Vector3.zero;
            if (raid != Raid.Leave)
            {
                // 배가 간 만큼 함께 간다. 지도 이동처럼 훌쩍 옮겨졌으면 그만둔다.
                Vector3 drift = raidRaft.transform.position - raidRaftLast;
                raidRaftLast = raidRaft.transform.position;
                drift.y = 0f;
                if (drift.magnitude > 30f)
                {
                    EndRaid(true);
                    return true;
                }
                transform.position += drift;
                Vector2 middle = raidRaft.BuoyancyCenterLocal;
                offset = transform.position - raidRaft.transform.TransformPoint(new Vector3(middle.x, 0f, middle.y));
                offset.y = 0f;
            }

            switch (raid)
            {
                case Raid.Approach:
                    Face(-offset, dt);
                    RaidSwim(SharkRamRules.ApproachSpeed, FinDepth, dt);
                    if (offset.magnitude < SharkRamRules.OrbitRadius + 3f)
                        SetRaid(Raid.Orbit, SharkRamRules.OrbitSeconds(true, Roll()));
                    else if (raidTimer <= 0f)
                        SetRaid(Raid.Leave, LeaveSeconds);
                    if (!finNoticed && offset.magnitude < 30f)
                    {
                        finNoticed = true;
                        CombatHudUI.ShowNotice("상어 지느러미가 배를 따라온다");
                        CombatSounds.PlayAt(CombatSound.WaterRush, transform.position, 0.9f);
                    }
                    break;

                case Raid.Orbit:
                    Face(SharkRamRules.OrbitHeading(offset, raidSide), dt);
                    RaidSwim(SharkRamRules.OrbitSpeed, FinDepth, dt);
                    if (raidTimer <= 0f)
                    {
                        SetRaid(Raid.Windup, SharkRamRules.WindupSeconds);
                        CombatHudUI.ShowNotice("상어가 배로 돌아선다");
                        CombatSounds.PlayAt(CombatSound.WaterRush, transform.position, 1f);
                    }
                    break;

                case Raid.Windup:
                    Face(-offset, dt);
                    RaidSwim(0.8f, FinDepth, dt);
                    if (raidTimer <= 0f && (Vector3.Angle(Forward, -offset) < 12f || raidTimer < -1.5f))
                        SetRaid(Raid.Charge, SharkRamRules.ChargeSeconds);
                    break;

                case Raid.Charge:
                    Face(-offset, dt, 0.5f);
                    RaidSwim(SharkRamRules.ChargeSpeed, FinDepth + 0.25f, dt);
                    Vector3 nose = transform.position + Forward * NoseLength;
                    if (SurfaceSpot.OverTile(raidRaft, nose) || offset.magnitude < NoseLength)
                    {
                        RamRaft(nose);
                        FinishCharge();
                    }
                    else if (raidTimer <= 0f)
                        FinishCharge();
                    break;

                case Raid.Dive:
                    // 배 밑으로 빠져 반대쪽에서 다시 떠오른다.
                    RaidSwim(SharkRamRules.OrbitSpeed, DiveDepth, dt);
                    if (raidTimer <= 0f)
                    {
                        if (ramsLeft > 0)
                            SetRaid(Raid.Orbit, SharkRamRules.OrbitSeconds(false, Roll()));
                        else
                            SetRaid(Raid.Leave, LeaveSeconds);
                    }
                    break;

                case Raid.Leave:
                    if (raidRaft != null)
                        Face(transform.position - raidRaft.transform.position, dt);
                    RaidSwim(SharkRamRules.ApproachSpeed, DiveDepth * 2f, dt);
                    if (raidTimer <= 0f)
                        EndRaid(true);
                    break;
            }
            hazard.IncomingScale = 1f;
            Pose(dt);
            return true;
        }

        private void FinishCharge()
        {
            ramsLeft--;
            SetRaid(Raid.Dive, SharkRamRules.DiveSeconds);
        }

        /// <summary>창에 맞으면 습격을 그만두고 물러난다.</summary>
        private bool BreakRaid()
        {
            if (raid == Raid.None || raid == Raid.Hunt)
                return false;
            if (raid != Raid.Leave)
            {
                SetRaid(Raid.Leave, LeaveSeconds);
                CombatHudUI.ShowNotice("상어가 물러난다");
            }
            return true;
        }

        /// <summary>배를 친다. 작고 가벼운 배일수록 크게 기울고, 타고 있는 사람도 그만큼 휘청인다.</summary>
        private void RamRaft(Vector3 point)
        {
            float tilt = raidRaft.Sailing.Jolt(point, SharkRamRules.Strength(Roll()));
            CombatSounds.PlayAt(CombatSound.HitWood, point, 1f);
            CombatSounds.PlayAt(CombatSound.WaterRush, point, 1f);
            CombatHudUI.ShowNotice("상어가 배를 들이받았다");

            Transform rider = GroundWalker.FindPlayer();
            var player = rider != null ? rider.GetComponentInParent<PlayerController>() : null;
            if (player == null)
                return;
            player.AddPush(Forward * (tilt * 0.35f));
            player.AddViewKick(-tilt * 0.3f, raidSide * tilt * 0.35f);
            Camera view = Camera.main;
            if (view != null && view.TryGetComponent(out CameraShake shake))
                shake.Shake(Mathf.Clamp01(0.3f + tilt * 0.07f), 0.35f);
        }

        /// <summary>머리 방향으로 헤엄친다. 배 밑을 지나야 해서 충돌체는 보지 않고, 바닥과 수면만 지킨다.</summary>
        private void RaidSwim(float speed, float depth, float dt)
        {
            Vector3 next = transform.position + Forward * (speed * dt);
            float y = OceanWaves.VisualSurfaceY(next, seaLevel) - depth;
            if (SeabedGenerator.TrySampleSeabed(next, out float bed))
                y = Mathf.Max(y, bed + 0.8f);
            next.y = Mathf.MoveTowards(next.y, y, 3f * dt);
            transform.position = next;
            gait += speed * dt;
        }
    }
}
