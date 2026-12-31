using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MakeGame.Systems
{
    /// <summary>
    /// 섬 하나의 작은 생물: 해변의 달랑게, 풀밭의 나비, 얕은 물의 물고기 떼.
    ///
    /// 재질을 실행 중에 만들므로 빌드가 인스턴싱 변형을 빼지 않게 Materials/MGCritterKeeper가 붙들어 둔다.
    /// 수가 많아서 오브젝트를 만들지 않고 한 종류를 한 번에 그린다(종류마다 드로우콜 하나). 콜라이더도 수확물도 없는
    /// 구경거리이며, 먹을 수 있는 게와 생선(CreatureSpawner)보다 작고 색이 다르다. WildlifeIsland가 만든다.
    /// </summary>
    public class WildlifeCritters : MonoBehaviour
    {
        /// <summary>오프닝처럼 섬 생물을 보이지 않아야 하는 동안 true.</summary>
        public static bool Hidden { get; set; }

        private enum Kind { Crab, Butterfly, Fish }

        private const int KindCount = 3;
        private const int MaxDrawn = 250;          // 종류별로 한 프레임에 그리는 한도
        private const float CrabSink = 0.16f;      // 굴로 들어갈 때 내려가는 깊이
        private static readonly float[] DrawDistance = { 48f, 42f, 45f };
        private static readonly string[] ModelNames = { "critter_crab", "critter_butterfly", "critter_fish" };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Hidden = false;

        /// <summary>한 마리. Group마다 배열로 갖고 있다.</summary>
        private struct Critter
        {
            public Vector3 position, home;
            public float yaw, scale, phase, tint;
            public float amount;       // 움직이는 세기 0~1
            public float timer;
            public float heading;      // 나아가는 방위(도)
            public float hide;         // 게가 굴에 들어간 정도 0~1
            public bool moving, hiding;
        }

        /// <summary>함께 사는 무리. 멀리 있는 무리는 통째로 건너뛴다.</summary>
        private class Group
        {
            public Kind kind;
            public Vector3 center;
            public float reach;
            public Critter[] members;
            public Vector3 drift;      // 물고기 떼가 도는 중심의 치우침
            public float alarm;        // 물고기 떼가 놀란 정도 0~1
        }

        private struct Look
        {
            public Mesh mesh;
            public Material material;
            public MaterialPropertyBlock block;
            public Matrix4x4[] matrices;
            public Vector4[] poses;
            public int count;
        }

        private static readonly int PoseId = Shader.PropertyToID("_MGPose");

        private readonly List<Group> groups = new List<Group>();
        private readonly Look[] looks = new Look[KindCount];
        private System.Random rng;
        private SurvivalClock clock;
        private float seaLevel;
        private bool ready;

        /// <summary>그릴 준비를 한다. 셰이더나 모델이 없으면 아무것도 그리지 않는다.</summary>
        public static WildlifeCritters Create(Transform parent, int seed, float seaLevel)
        {
            var go = new GameObject("Critters");
            go.transform.SetParent(parent, false);
            var critters = go.AddComponent<WildlifeCritters>();
            critters.rng = new System.Random(seed);
            critters.seaLevel = seaLevel;
            critters.ready = critters.BuildLooks();
            return critters;
        }

        private bool BuildLooks()
        {
            Shader shader = Resources.Load<Shader>("Shaders/MGCritter");
            if (shader == null || !shader.isSupported || !SystemInfo.supportsInstancing)
                return false;
            for (int k = 0; k < KindCount; k++)
            {
                Mesh[] meshes = Resources.LoadAll<Mesh>("Models/" + ModelNames[k]);
                if (meshes.Length == 0)
                    return false;
                var material = new Material(shader) { name = StructureVisualBuilder.RuntimeMaterialPrefix + ModelNames[k], enableInstancing = true };
                material.SetFloat("_Kind", k);
                Paint(material, (Kind)k);
                looks[k] = new Look
                {
                    mesh = meshes[0],
                    material = material,
                    block = new MaterialPropertyBlock(),
                    matrices = new Matrix4x4[MaxDrawn],
                    poses = new Vector4[MaxDrawn],
                };
            }
            return true;
        }

        private static void Paint(Material material, Kind kind)
        {
            switch (kind)
            {
                case Kind.Crab:
                    // 모래빛 달랑게. 잡을 수 있는 주황색 게와 헷갈리지 않게 옅게 둔다.
                    SetColors(material, new Color(0.80f, 0.68f, 0.50f), new Color(0.66f, 0.55f, 0.42f), new Color(0.84f, 0.62f, 0.50f),
                        new Color(0.93f, 0.90f, 0.82f), new Color(0.74f, 0.58f, 0.42f), 0.38f);
                    break;
                case Kind.Butterfly:
                    SetColors(material, new Color(0.95f, 0.50f, 0.10f), new Color(0.95f, 0.88f, 0.45f), new Color(0.24f, 0.51f, 0.85f),
                        new Color(0.95f, 0.90f, 0.75f), new Color(0.09f, 0.07f, 0.07f), 0.15f);
                    break;
                default:
                    SetColors(material, new Color(0.93f, 0.76f, 0.25f), new Color(0.45f, 0.72f, 0.86f), new Color(0.95f, 0.50f, 0.22f),
                        new Color(0.95f, 0.93f, 0.85f), new Color(0.13f, 0.20f, 0.44f), 0.62f);
                    break;
            }
        }

        private static void SetColors(Material material, Color a, Color b, Color c, Color belly, Color mark, float smoothness)
        {
            material.SetColor("_Color0", a);
            material.SetColor("_Color0B", b);
            material.SetColor("_Color0C", c);
            material.SetColor("_Color1", belly);
            material.SetColor("_Color2", mark);
            material.SetFloat("_Smoothness", smoothness);
        }

        private float Roll()
        {
            if (rng == null)
                rng = new System.Random(GetHashCode());
            return (float)rng.NextDouble();
        }

        private float Roll(float min, float max) => Mathf.Lerp(min, max, Roll());

        // ── 배치 ─────────────────────────────────────────────────────────────────────

        /// <summary>해변 한 곳 둘레에 게를 흩는다. 물속이나 비탈 위에 걸린 자리는 뺀다.</summary>
        public void AddCrabs(Vector3 beach, int count, float spread)
        {
            var members = new List<Critter>(count);
            for (int i = 0; i < count * 3 && members.Count < count; i++)
            {
                Vector3 at = beach + Scatter(spread);
                if (!Ground(at, out float y) || y < seaLevel + 0.12f || y > seaLevel + 1.7f)
                    continue;
                at.y = y;
                members.Add(NewCritter(at, Roll(0.85f, 1.45f)));
            }
            AddGroup(Kind.Crab, beach, spread + 3f, members);
        }

        /// <summary>풀밭 한 곳 위에 나비를 띄운다.</summary>
        public void AddButterflies(Vector3 meadow, int count)
        {
            var members = new List<Critter>(count);
            for (int i = 0; i < count; i++)
            {
                Vector3 at = meadow + Scatter(4f);
                if (!Ground(at, out float y) || y < seaLevel + 0.3f)
                    continue;
                at.y = y + Roll(0.5f, 1.5f);
                members.Add(NewCritter(at, Roll(1.0f, 1.5f)));
            }
            AddGroup(Kind.Butterfly, meadow, 8f, members);
        }

        /// <summary>얕은 바다 한 곳에 물고기 떼를 푼다. water의 높이가 헤엄치는 높이다.</summary>
        public void AddFish(Vector3 water, int count)
        {
            var members = new List<Critter>(count);
            float tint = Roll();                    // 한 떼는 같은 종류다
            for (int i = 0; i < count; i++)
            {
                Critter fish = NewCritter(water, Roll(0.8f, 1.35f));
                Vector3 offset = Scatter(1.5f);
                offset.y = Roll(-0.14f, 0.08f);
                fish.home = offset;                 // 떼 중심에서 떨어진 자리
                fish.position = water + offset;
                fish.tint = tint;
                members.Add(fish);
            }
            AddGroup(Kind.Fish, water, 6f, members);
        }

        private Critter NewCritter(Vector3 at, float scale)
        {
            return new Critter
            {
                position = at, home = at, scale = scale, yaw = Roll(0f, 360f), heading = Roll(0f, 360f),
                phase = Roll(0f, 6.28f), tint = Roll(), timer = Roll(0f, 5f),
            };
        }

        private void AddGroup(Kind kind, Vector3 center, float reach, List<Critter> members)
        {
            if (members.Count > 0)
                groups.Add(new Group { kind = kind, center = center, reach = reach, members = members.ToArray() });
        }

        private Vector3 Scatter(float radius)
        {
            float a = Roll(0f, 6.2832f);
            float r = Mathf.Sqrt(Roll()) * radius;
            return new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
        }

        private static bool Ground(Vector3 at, out float y)
        {
            at.y = 0f;
            Vector3 snapped = SpawnLandPlacement.SnapToGroundWithHit(at, out bool hit);
            y = hit ? snapped.y + ForestDecor.CoverLift(snapped) : snapped.y;
            return hit;
        }

        // ── 움직임 ───────────────────────────────────────────────────────────────────

        private void Start()
        {
            clock = FindAnyObjectByType<SurvivalClock>();
        }

        private void Update()
        {
            Camera view = Camera.main;
            if (!ready || Hidden || view == null)
                return;

            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            Vector3 eye = view.transform.position;
            Transform player = GroundWalker.FindPlayer();
            Vector3 person = player != null ? player.position : eye;
            bool night = clock != null && !clock.IsDaytime;
            for (int k = 0; k < KindCount; k++)
                looks[k].count = 0;

            foreach (Group group in groups)
            {
                float far = DrawDistance[(int)group.kind] + group.reach;
                if ((group.center - eye).sqrMagnitude > far * far || (night && group.kind == Kind.Butterfly))
                    continue;
                if (group.kind == Kind.Fish)
                    UpdateSchool(group, person, dt);
                for (int i = 0; i < group.members.Length; i++)
                {
                    ref Critter critter = ref group.members[i];
                    if (dt > 0f)
                    {
                        if (group.kind == Kind.Crab)
                            UpdateCrab(ref critter, person, dt);
                        else if (group.kind == Kind.Butterfly)
                            UpdateButterfly(ref critter, person, dt);
                        else
                            UpdateFish(ref critter, group, dt);
                    }
                    if (critter.hide < 0.99f)
                        Queue(ref looks[(int)group.kind], group.kind, ref critter);
                }
            }

            var bounds = new Bounds(eye, Vector3.one * 130f);
            for (int k = 0; k < KindCount; k++)
            {
                if (looks[k].count == 0)
                    continue;
                looks[k].block.SetVectorArray(PoseId, looks[k].poses);
                var rparams = new RenderParams(looks[k].material)
                {
                    worldBounds = bounds,
                    matProps = looks[k].block,
                    shadowCastingMode = k == (int)Kind.Crab ? ShadowCastingMode.On : ShadowCastingMode.Off,
                    receiveShadows = true,
                };
                Graphics.RenderMeshInstanced(rparams, looks[k].mesh, 0, looks[k].matrices, looks[k].count);
            }
        }

        private static void Queue(ref Look look, Kind kind, ref Critter critter)
        {
            if (look.count >= MaxDrawn)
                return;
            Vector3 position = critter.position;
            if (kind == Kind.Crab)
                position.y -= critter.hide * CrabSink * critter.scale;
            look.matrices[look.count] = Matrix4x4.TRS(position, Quaternion.Euler(0f, critter.yaw, 0f), Vector3.one * critter.scale);
            look.poses[look.count] = new Vector4(critter.phase, critter.amount, critter.tint, 0f);
            look.count++;
        }

        /// <summary>
        /// 게: 옆으로 짧게 달리다 멈춘다. 사람이 다가오면 자기 굴로 달려가 모래 속으로 들어가고, 멀어지면 다시 나온다.
        /// </summary>
        private void UpdateCrab(ref Critter crab, Vector3 person, float dt)
        {
            Vector3 toPerson = person - crab.position;
            toPerson.y = 0f;
            float distance = toPerson.sqrMagnitude;
            crab.timer -= dt;
            float speed = 0f;

            if (crab.hiding)
            {
                Vector3 toHole = crab.home - crab.position;
                toHole.y = 0f;
                if (toHole.sqrMagnitude > 0.01f)
                {
                    speed = 2.3f;
                    crab.heading = Mathf.Atan2(toHole.x, toHole.z) * Mathf.Rad2Deg;
                }
                else
                {
                    crab.hide = Mathf.MoveTowards(crab.hide, 1f, dt * 4f);
                    if (distance > 6f * 6f && crab.timer <= 0f)
                    {
                        crab.hiding = false;
                        crab.timer = Roll(1f, 3f);
                    }
                }
            }
            else
            {
                crab.hide = Mathf.MoveTowards(crab.hide, 0f, dt * 1.2f);
                if (distance < 2.6f * 2.6f)
                {
                    crab.hiding = true;
                    crab.timer = Roll(4f, 10f);
                }
                else if (crab.timer <= 0f)
                {
                    crab.moving = !crab.moving;
                    crab.timer = crab.moving ? Roll(0.4f, 1.6f) : Roll(1f, 6f);
                    // 굴에서 멀어졌으면 돌아온다.
                    Vector3 back = crab.home - crab.position;
                    crab.heading = back.sqrMagnitude > 2.2f * 2.2f ? Mathf.Atan2(back.x, back.z) * Mathf.Rad2Deg : Roll(0f, 360f);
                }
                if (crab.moving)
                    speed = 0.75f;
            }

            crab.amount = Mathf.MoveTowards(crab.amount, speed > 0f ? 1f : 0f, dt * 8f);
            if (speed <= 0f)
                return;
            float step = speed * dt;
            if (crab.hiding)
                step = Mathf.Min(step, new Vector2(crab.home.x - crab.position.x, crab.home.z - crab.position.z).magnitude);
            Vector3 next = crab.position + Quaternion.Euler(0f, crab.heading, 0f) * Vector3.forward * step;
            if (Ground(next, out float y) && y > seaLevel + 0.08f && Mathf.Abs(y - crab.position.y) < 0.35f)
            {
                next.y = y;
                crab.position = next;
            }
            else if (crab.hiding)
                crab.position = crab.home;          // 길이 막히면 바로 굴 자리로 간다
            else
                crab.moving = false;
            crab.yaw = Mathf.MoveTowardsAngle(crab.yaw, crab.heading + 90f, 540f * dt);   // 옆걸음
            crab.phase = Mathf.Repeat(crab.phase + speed * 34f * dt, 6.2832f);
        }

        /// <summary>나비: 자기 자리 둘레를 갈팡질팡 난다. 사람이 다가오면 조금 비켜 오른다.</summary>
        private void UpdateButterfly(ref Critter fly, Vector3 person, float dt)
        {
            fly.timer -= dt;
            Vector3 back = fly.home - fly.position;
            if (fly.timer <= 0f)
            {
                fly.timer = Roll(0.3f, 1.3f);
                bool away = back.x * back.x + back.z * back.z > 3f * 3f;
                fly.heading = away ? Mathf.Atan2(back.x, back.z) * Mathf.Rad2Deg + Roll(-40f, 40f) : fly.heading + Roll(-110f, 110f);
            }
            Vector3 fromPerson = fly.position - person;
            fromPerson.y = 0f;
            bool scared = fromPerson.sqrMagnitude < 1.6f * 1.6f;
            if (scared)
                fly.heading = Mathf.Atan2(fromPerson.x, fromPerson.z) * Mathf.Rad2Deg;
            fly.yaw = Mathf.MoveTowardsAngle(fly.yaw, fly.heading, 260f * dt);
            fly.phase = Mathf.Repeat(fly.phase + (scared ? 80f : 52f) * dt, 6.2832f);
            fly.amount = 1f;
            Vector3 move = Quaternion.Euler(0f, fly.yaw, 0f) * Vector3.forward * ((scared ? 1.7f : 0.8f) * dt);
            float bob = Mathf.Sin(Time.time * 2.1f + fly.tint * 40f) * 0.25f + Mathf.Sin(fly.phase) * 0.02f;
            move.y = (fly.home.y + bob - fly.position.y) * Mathf.Min(1f, 3f * dt);
            fly.position += move;
        }

        /// <summary>물고기 떼 전체가 천천히 돌고, 사람이 물에 들어와 다가오면 반대쪽으로 쏠린다.</summary>
        private static void UpdateSchool(Group school, Vector3 person, float dt)
        {
            Vector3 away = school.center + school.drift - person;
            away.y = 0f;
            float distance = away.magnitude;
            school.alarm = Mathf.MoveTowards(school.alarm, distance < 3.5f ? 1f : 0f, dt * (distance < 3.5f ? 5f : 0.5f));
            Vector3 wanted = distance < 5f && distance > 0.01f
                ? school.drift + away / distance * 2f
                : new Vector3(Mathf.Sin(Time.time * 0.21f + school.center.x), 0f, Mathf.Cos(Time.time * 0.17f + school.center.z)) * 0.9f;
            wanted = Vector3.ClampMagnitude(wanted, 2.6f);
            school.drift = Vector3.MoveTowards(school.drift, wanted, dt * (0.35f + 3f * school.alarm));
        }

        private void UpdateFish(ref Critter fish, Group school, float dt)
        {
            // 떼 안에서 자기 자리를 천천히 돈다. 놀라면 흩어진다.
            float spin = 0.45f + 0.5f * school.alarm;
            fish.home = Quaternion.Euler(0f, spin * 57.3f * dt, 0f) * fish.home;
            Vector3 target = school.center + school.drift + new Vector3(fish.home.x * (1f + school.alarm * 0.6f), fish.home.y, fish.home.z * (1f + school.alarm * 0.6f));
            Vector3 step = (target - fish.position) * Mathf.Min(1f, 4f * dt);
            fish.position += step;
            float speed = new Vector2(step.x, step.z).magnitude / Mathf.Max(dt, 0.001f);
            if (speed > 0.05f)
                fish.yaw = Mathf.MoveTowardsAngle(fish.yaw, Mathf.Atan2(step.x, step.z) * Mathf.Rad2Deg, 420f * dt);
            fish.amount = Mathf.MoveTowards(fish.amount, Mathf.Clamp(speed, 0.45f, 1f), 3f * dt);
            fish.phase = Mathf.Repeat(fish.phase - (6f + 9f * Mathf.Min(speed, 2f)) * dt, 6.2832f);
        }

        private void OnDestroy()
        {
            foreach (Look look in looks)
            {
                if (look.material != null)
                    Destroy(look.material);
            }
        }
    }
}
