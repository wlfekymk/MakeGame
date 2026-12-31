using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 갈매기와 금강앵무 한 마리. 정해진 자리 둘레를 돌며 날다가 내려앉아 쉬고, 사람이 다가오면 날아오른다.
    /// 콜라이더가 없는 구경거리라 채집·사냥·이동을 방해하지 않는다.
    /// </summary>
    public class WildlifeBird : MonoBehaviour
    {
        private enum Mood { Fly, Land, Sit }

        private const float ScareDistance = 9f;
        /// <summary>앵무가 앉을 수 있는 자리의 땅 위 최소 높이(m). 낮은 바위나 상자에는 앉지 않는다.</summary>
        private const float PerchMinHeight = 1.8f;

        private bool gull;
        private Vector3 center;
        private float orbitRadius;
        private float cruiseHeight;
        private float cruiseSpeed;
        private float orbitSign;
        private float seaLevel;
        private System.Random rng;
        private Color tint;
        private float phaseSeed;

        private WildlifeVisual flying;
        private WildlifeVisual sitting;
        private SurvivalClock clock;
        private Mood mood = Mood.Fly;
        private Vector3 velocity;
        private Vector3 perch;
        private float timer;
        private float groundTimer;
        private float groundY;
        private float angle;
        private float bank;
        private float glide;
        private float headTimer;
        private float headYaw;
        private float headPitch;

        /// <summary>새 한 마리를 만든다. center는 맴도는 자리의 중심(높이는 땅에서 다시 잰다).</summary>
        public static void Spawn(Transform parent, bool gull, Vector3 center, int seed)
        {
            var go = new GameObject(gull ? "Wild_Gull" : "Wild_Macaw");
            go.transform.SetParent(parent, false);
            var bird = go.AddComponent<WildlifeBird>();
            bird.gull = gull;
            bird.center = center;
            bird.rng = new System.Random(seed);
            bird.phaseSeed = bird.Roll();
            bird.orbitRadius = gull ? Mathf.Lerp(16f, 40f, bird.Roll()) : Mathf.Lerp(12f, 26f, bird.Roll());
            bird.cruiseHeight = gull ? Mathf.Lerp(8f, 19f, bird.Roll()) : Mathf.Lerp(9f, 14f, bird.Roll());
            bird.cruiseSpeed = gull ? Mathf.Lerp(6f, 8f, bird.Roll()) : Mathf.Lerp(8f, 10f, bird.Roll());
            bird.orbitSign = bird.Roll() < 0.5f ? -1f : 1f;
            bird.angle = bird.Roll() * 6.28f;
            float shade = Mathf.Lerp(0.90f, 1.05f, bird.Roll());
            bird.tint = new Color(shade, shade, shade);
            bird.timer = 5f + bird.Roll() * 30f;
        }

        private float Roll()
        {
            if (rng == null)
                rng = new System.Random(GetHashCode());
            return (float)rng.NextDouble();
        }

        private void Start()
        {
            seaLevel = SpawnLandPlacement.ResolveSeaLevel();
            clock = FindAnyObjectByType<SurvivalClock>();
        }

        /// <summary>두 모습을 만들고 날거나 앉은 상태로 시작한다. 차례가 온 프레임에 한 번 불린다.</summary>
        private void Build()
        {
            flying = WildlifeVisual.Create(transform, gull ? WildlifeModel.GullFlying : WildlifeModel.MacawFlying, tint, phaseSeed);
            sitting = WildlifeVisual.Create(transform, gull ? WildlifeModel.GullSitting : WildlifeModel.MacawSitting, tint, phaseSeed);
            if (flying == null || sitting == null)
            {
                enabled = false;
                return;
            }

            groundY = GroundAt(center);
            transform.position = OrbitPoint(0f);
            velocity = Tangent() * cruiseSpeed;

            // 절반쯤은 이미 앉아 있는 채로 시작한다. 모두 하늘에 있으면 해변이 비어 보인다.
            if (Roll() < 0.5f && FindPerch(out perch))
            {
                transform.SetPositionAndRotation(perch, Quaternion.Euler(0f, Roll() * 360f, 0f));
                StartSit();
            }
            else
                Show(true);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            if (flying == null)
            {
                if (WildlifeVisual.ClaimBuildFrame())
                    Build();
                return;
            }

            Transform player = GroundWalker.FindPlayer();
            Vector3 fromPlayer = player != null ? transform.position - player.position : Vector3.one * 999f;
            (mood == Mood.Sit ? sitting : flying).SetDistance(fromPlayer.magnitude);
            bool scared = fromPlayer.sqrMagnitude < ScareDistance * ScareDistance;
            bool night = clock != null && !clock.IsDaytime;

            timer -= dt;
            switch (mood)
            {
                case Mood.Fly:
                    angle += orbitSign * cruiseSpeed / orbitRadius * dt;
                    Steer(OrbitPoint(0.35f), cruiseSpeed, 1.3f, dt);
                    if (timer <= 0f)
                    {
                        timer = night ? 5f : 12f + Roll() * 25f;
                        if (FindPerch(out perch) && !TooCloseToPlayer(perch, player))
                        {
                            mood = Mood.Land;
                            timer = 25f;
                        }
                    }
                    break;

                case Mood.Land:
                {
                    Vector3 toPerch = perch - transform.position;
                    float distance = toPerch.magnitude;
                    float speed = Mathf.Lerp(1.6f, cruiseSpeed, distance / 14f);
                    Steer(perch, speed, distance < 10f ? 5f : 1.8f, dt);
                    if (TooCloseToPlayer(perch, player) || timer <= 0f)
                        TakeOff(fromPlayer);
                    else if (distance < 0.35f)
                    {
                        transform.SetPositionAndRotation(perch, Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
                        StartSit();
                    }
                    break;
                }

                default:
                    UpdateSitting(dt);
                    if (scared || (timer <= 0f && !night))
                        TakeOff(fromPlayer);
                    break;
            }
        }

        /// <summary>목표 쪽으로 방향을 틀며 난다. 도는 만큼 몸을 기울이고, 갈매기는 자주 날개를 펴고 미끄러진다.</summary>
        private void Steer(Vector3 target, float speed, float turnRate, float dt)
        {
            Vector3 wanted = (target - transform.position).normalized * speed;
            Vector3 before = velocity;
            velocity = Vector3.RotateTowards(velocity, wanted, turnRate * dt, 6f * dt);
            transform.position += velocity * dt;

            float turn = Vector3.SignedAngle(new Vector3(before.x, 0f, before.z), new Vector3(velocity.x, 0f, velocity.z), Vector3.up) / dt;
            bank = Mathf.Lerp(bank, Mathf.Clamp(-turn * 0.55f, -45f, 45f), 1f - Mathf.Exp(-3f * dt));
            var flat = new Vector3(velocity.x, 0f, velocity.z);
            if (flat.sqrMagnitude > 0.01f)
            {
                float climb = Mathf.Atan2(velocity.y, flat.magnitude) * Mathf.Rad2Deg;
                transform.rotation = Quaternion.LookRotation(flat) * Quaternion.Euler(-climb * 0.6f, 0f, bank);
            }

            glide = Mathf.PerlinNoise(phaseSeed * 91f, Time.time * 0.22f);
            float effort = mood == Mood.Land || velocity.y > 0.8f ? 1f : (gull ? (glide > 0.52f ? 0f : 0.7f) : (glide > 0.72f ? 0.15f : 0.9f));
            flying.PoseFlight(dt, effort, gull ? 2.6f : 3.6f);
        }

        private void UpdateSitting(float dt)
        {
            headTimer -= dt;
            if (headTimer <= 0f)
            {
                headTimer = 0.6f + Roll() * 2.5f;
                headYaw = (Roll() - 0.5f) * 100f;
                headPitch = Roll() < 0.25f ? 45f : (Roll() - 0.5f) * 16f;    // 가끔 바닥을 쫀다
            }
            sitting.PoseGround(dt, 0f, headPitch, headYaw, 0f);
        }

        private void StartSit()
        {
            mood = Mood.Sit;
            timer = 10f + Roll() * 35f;
            Show(false);
        }

        private void TakeOff(Vector3 fromPlayer)
        {
            mood = Mood.Fly;
            timer = 15f + Roll() * 30f;
            fromPlayer.y = 0f;
            Vector3 away = fromPlayer.sqrMagnitude > 0.01f && fromPlayer.sqrMagnitude < 10000f ? fromPlayer.normalized : transform.forward;
            velocity = away * (cruiseSpeed * 0.6f) + Vector3.up * 3.5f;
            Vector3 offset = transform.position - center;
            angle = Mathf.Atan2(offset.z, offset.x);
            Show(true);
        }

        private void Show(bool fly)
        {
            flying.gameObject.SetActive(fly);
            sitting.gameObject.SetActive(!fly);
        }

        /// <summary>맴도는 길에서 지금보다 조금 앞선 점. 아래 땅이 높아지면 함께 높아져 산에 박히지 않는다.</summary>
        private Vector3 OrbitPoint(float lead)
        {
            float a = angle + orbitSign * lead;
            Vector3 point = center + new Vector3(Mathf.Cos(a) * orbitRadius, 0f, Mathf.Sin(a) * orbitRadius);
            groundTimer -= Time.deltaTime;
            if (groundTimer <= 0f)
            {
                groundTimer = 0.4f;
                groundY = GroundAt(point);
            }
            float wave = Mathf.Sin(Time.time * 0.35f + phaseSeed * 20f) * 1.8f;
            point.y = groundY + cruiseHeight + wave;
            return point;
        }

        private Vector3 Tangent() => new Vector3(-Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * orbitSign;

        private float GroundAt(Vector3 point)
        {
            point.y = 0f;
            Vector3 snapped = SpawnLandPlacement.SnapToGroundWithHit(point, out bool hit);
            return hit ? Mathf.Max(snapped.y, seaLevel) : seaLevel;
        }

        private static bool TooCloseToPlayer(Vector3 point, Transform player)
        {
            return player != null && (point - player.position).sqrMagnitude < ScareDistance * ScareDistance * 1.8f;
        }

        /// <summary>
        /// 앉을 자리를 찾는다. 갈매기는 물 밖의 땅, 앵무는 나무처럼 땅에서 높이 솟은 것의 꼭대기.
        /// 못 찾으면 false이고, 새는 그냥 계속 난다.
        /// </summary>
        private bool FindPerch(out Vector3 point)
        {
            for (int i = 0; i < 6; i++)
            {
                float a = Roll() * 6.2832f;
                float r = Mathf.Sqrt(Roll()) * (gull ? 22f : 30f);
                Vector3 candidate = center + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                candidate.y = 0f;
                Vector3 ground = SpawnLandPlacement.SnapToGroundWithHit(candidate, out bool hitGround);
                if (!hitGround || ground.y < seaLevel + 0.15f)
                    continue;

                bool struck = Physics.Raycast(ground + Vector3.up * 30f, Vector3.down, out RaycastHit hit, 30.5f, ~0, QueryTriggerInteraction.Ignore);
                if (gull)
                {
                    // 위에 무언가 덮여 있으면(지붕, 바위) 그 자리는 건너뛴다.
                    if (struck && hit.point.y > ground.y + 0.3f)
                        continue;
                    point = ground + Vector3.up * ForestDecor.CoverLift(ground);
                    return true;
                }
                if (struck && hit.point.y > ground.y + PerchMinHeight && hit.normal.y > 0.5f
                    && hit.collider.GetComponentInParent<WildlifeAgent>() == null)
                {
                    point = hit.point - Vector3.up * 0.05f;
                    return true;
                }
            }
            point = default;
            return false;
        }
    }
}
