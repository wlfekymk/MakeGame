using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MakeGame.Systems
{
    /// <summary>
    /// 캔 나무와 돌에서 튀는 조각, 베인 대나무가 쓰러지는 모습, 바위에 가는 금. 모두 보이기만 하고
    /// 충돌이나 저장에는 관계가 없다. 조각은 미리 정한 수만 돌려 쓴다.
    /// </summary>
    public class BreakDebris : MonoBehaviour
    {
        private const int MaxShards = 72;
        private const float Gravity = 9.8f;
        private const float LeafFallSpeed = 1.1f;
        private const float FadeSeconds = 0.5f;
        private const float FallAngle = 86f;
        private const float LieSeconds = 0.7f;
        private const float SinkSeconds = 1.1f;

        private class Shard
        {
            public Transform transform;
            public MeshFilter filter;
            public MeshRenderer renderer;
            public Vector3 velocity, spinAxis, scale;
            public float spin, ground, life;
            public bool leaf;
        }

        private class Falling
        {
            public Transform pivot;
            public Vector3 foot, axis;
            public float angle, angularSpeed, length, girth, rest;
            public bool landed;
        }

        private static BreakDebris instance;
        private static Material lightCrack, heavyCrack;
        private static bool crackMissing;

        private readonly List<Shard> shards = new List<Shard>();
        private readonly List<Falling> fallen = new List<Falling>();
        private int next;

        private static BreakDebris Instance
        {
            get
            {
                if (instance == null)
                    instance = new GameObject("BreakDebris").AddComponent<BreakDebris>();
                return instance;
            }
        }

        /// <summary>금이 간 바위에 덧그리는 재질. 셰이더를 못 찾으면 null이고 금은 보이지 않는다.</summary>
        internal static Material CrackMaterial(bool heavy)
        {
            if (lightCrack == null && !crackMissing)
            {
                Shader shader = Resources.Load<Shader>("Shaders/MGCracks");
                crackMissing = shader == null;
                if (shader != null)
                {
                    lightCrack = new Material(shader) { name = "RockCrackLight" };
                    lightCrack.SetFloat("_Amount", 0.45f);
                    heavyCrack = new Material(shader) { name = "RockCrackHeavy" };
                    heavyCrack.SetFloat("_Amount", 1f);
                }
            }
            return heavy ? heavyCrack : lightCrack;
        }

        /// <summary>조각을 튀긴다. away는 캔 사람의 반대쪽, last는 이번에 다 캤는지, size는 나뭇조각의 크기 배율, leaf면 얇은 잎 조각이 떠올랐다가 나풀거리며 내려온다.</summary>
        internal static void Burst(Vector3 at, float footY, float spread, Vector3 away, Material material, bool rock, bool last, float size = 1f, bool leaf = false)
        {
            BreakDebris owner = Instance;
            if (leaf)
            {
                owner.Scatter(at, footY, spread, away, material, last ? 16 : 9);
                EffectBuilder.PlayBreakDust(at, new Color(0.56f, 0.60f, 0.36f), last ? 0.4f : 0.1f);
                return;
            }
            int count = last ? (rock ? 14 : 12) : (rock ? 6 : 7);
            for (int i = 0; i < count; i++)
            {
                Vector3 side = Random.insideUnitSphere;
                side.y = Mathf.Abs(side.y);
                Vector3 scale = rock
                    ? new Vector3(Random.Range(0.6f, 1.2f), Random.Range(0.5f, 1f), Random.Range(0.6f, 1.2f))
                        * (last ? Random.Range(0.05f, 0.15f) : Random.Range(0.025f, 0.06f))
                    : new Vector3(Random.Range(0.012f, 0.03f), Random.Range(0.006f, 0.014f), Random.Range(0.05f, last ? 0.16f : 0.11f)) * size;
                // 때린 쪽(캔 사람 쪽)으로 조금 더 튄다.
                Vector3 velocity = (side - away * 0.35f) * Random.Range(0.8f, last ? 2.2f : 1.9f) + Vector3.up * Random.Range(0.8f, 2.0f);
                owner.Launch(at + Random.insideUnitSphere * spread, velocity, scale, footY, material,
                    rock ? ResourceVisualLibrary.RockChunkUnit(i % 4) : ResourceVisualLibrary.StoneFlakeUnit(i % 3));
            }

            Color dust = rock ? new Color(0.66f, 0.63f, 0.58f) : new Color(0.72f, 0.64f, 0.48f);
            EffectBuilder.PlayBreakDust(at, dust, last ? 1f : rock ? 0.35f : 0.1f);
        }

        private void Scatter(Vector3 at, float footY, float spread, Vector3 away, Material material, int count)
        {
            for (int i = 0; i < count; i++)
            {
                Vector2 side = Random.insideUnitCircle * 1.5f;
                var velocity = new Vector3(side.x - away.x * 0.4f, Random.Range(3.2f, 5.0f), side.y - away.z * 0.4f);
                var scale = new Vector3(Random.Range(0.035f, 0.065f), 0.006f, Random.Range(0.14f, 0.28f));
                Launch(at + Random.insideUnitSphere * spread, velocity, scale, footY, material,
                    ResourceVisualLibrary.StoneFlakeUnit(i % 3), true);
            }
        }

        private void Launch(Vector3 at, Vector3 velocity, Vector3 scale, float footY, Material material, Mesh mesh, bool leaf = false)
        {
            if (mesh == null || material == null)
                return;

            Shard shard;
            if (shards.Count < MaxShards)
            {
                var go = new GameObject("Shard");
                go.transform.SetParent(transform, false);
                shard = new Shard { transform = go.transform, filter = go.AddComponent<MeshFilter>(), renderer = go.AddComponent<MeshRenderer>() };
                shards.Add(shard);
            }
            else
            {
                shard = shards[next];
                next = (next + 1) % MaxShards;
            }

            // 떨어질 자리의 땅 높이만 한 번 잰다. 지형을 못 맞히면 채집물의 바닥 높이를 쓴다.
            Vector3 landing = at + new Vector3(velocity.x, 0f, velocity.z) * 0.5f;
            landing.y = footY;
            Vector3 ground = TerrainSampler.SnapToGround(landing);
            float groundY = ground.y + ForestDecor.CoverLift(ground);
            shard.ground = (Mathf.Abs(groundY - footY) < 1.5f ? groundY : footY) + scale.y * 0.4f;
            shard.velocity = velocity;
            shard.leaf = leaf;
            shard.scale = scale;
            shard.spinAxis = Random.onUnitSphere;
            shard.spin = Random.Range(200f, 700f);
            shard.life = Random.Range(2.6f, 4.2f);
            shard.filter.sharedMesh = mesh;
            shard.renderer.sharedMaterial = material;
            shard.transform.SetPositionAndRotation(at, Random.rotation);
            shard.transform.localScale = scale;
            shard.transform.gameObject.SetActive(true);
        }

        /// <summary>지금 보이는 모습을 그대로 본떠 밑동에서 away 쪽으로 쓰러뜨린다. 부르는 쪽은 곧바로 밑동만 남긴다.</summary>
        internal static void Topple(ResourceNode node, Vector3 foot, Vector3 away)
        {
            var pivot = new GameObject("FallingTrunk").transform;
            pivot.SetParent(Instance.transform, false);
            pivot.position = foot;

            float top = 0f, girth = 0f;
            foreach (MeshRenderer part in node.GetComponentsInChildren<MeshRenderer>())
            {
                // 먼 모델(LOD)까지 본뜨면 겹쳐 보인다.
                if (!part.enabled || part.name.Contains("Far") || !part.TryGetComponent(out MeshFilter filter))
                    continue;
                var copy = new GameObject(part.name);
                copy.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                copy.AddComponent<MeshRenderer>().sharedMaterials = part.sharedMaterials;
                copy.transform.SetPositionAndRotation(part.transform.position, part.transform.rotation);
                copy.transform.localScale = part.transform.lossyScale;
                copy.transform.SetParent(pivot, true);
                top = Mathf.Max(top, part.bounds.max.y - foot.y);
                girth = Mathf.Max(girth, part.bounds.extents.x, part.bounds.extents.z);
            }
            if (top <= 0f)
            {
                Destroy(pivot.gameObject);
                return;
            }
            Instance.fallen.Add(new Falling
            {
                pivot = pivot, foot = foot, axis = Vector3.Cross(Vector3.up, away), angle = 3f, angularSpeed = 14f, length = top, girth = girth
            });
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;
            for (int i = 0; i < shards.Count; i++)
            {
                if (shards[i].life > 0f)
                    Move(shards[i], dt);
            }
            for (int i = fallen.Count - 1; i >= 0; i--)
            {
                if (Fall(fallen[i], dt))
                    continue;
                Destroy(fallen[i].pivot.gameObject);
                fallen.RemoveAt(i);
            }
        }

        private static void Move(Shard shard, float dt)
        {
            shard.life -= dt;
            if (shard.life <= 0f)
            {
                shard.transform.gameObject.SetActive(false);
                return;
            }

            if (shard.spin > 0f)
            {
                shard.velocity.y -= Gravity * dt;
                if (shard.leaf && shard.velocity.y < -LeafFallSpeed)
                {
                    shard.velocity.y = -LeafFallSpeed;
                    shard.spin = Mathf.Min(shard.spin, 260f);
                }
                Vector3 position = shard.transform.position + shard.velocity * dt;
                if (position.y <= shard.ground && shard.velocity.y < 0f)
                {
                    position.y = shard.ground;
                    shard.velocity = new Vector3(shard.velocity.x * 0.45f, -shard.velocity.y * 0.28f, shard.velocity.z * 0.45f);
                    shard.spin = shard.velocity.y > 0.35f ? shard.spin * 0.4f : 0f; // 힘이 다하면 눕는다
                }
                shard.transform.position = position;
                shard.transform.Rotate(shard.spinAxis, shard.spin * dt, Space.World);
            }
            if (shard.life < FadeSeconds)
                shard.transform.localScale = shard.scale * (shard.life / FadeSeconds);
        }

        /// <summary>쓰러지는 줄기 하나를 움직인다. 땅속으로 다 가라앉으면 false다.</summary>
        private static bool Fall(Falling trunk, float dt)
        {
            if (!trunk.landed)
            {
                // 밑동을 축으로 넘어지는 막대. 처음에는 천천히, 기울수록 빨라진다.
                trunk.angularSpeed += 1.5f * Gravity / Mathf.Max(1f, trunk.length) * Mathf.Sin(trunk.angle * Mathf.Deg2Rad) * Mathf.Rad2Deg * dt;
                trunk.angle += trunk.angularSpeed * dt;
                if (trunk.angle >= FallAngle)
                {
                    trunk.landed = true;
                    trunk.angle = FallAngle;
                    Vector3 middle = trunk.foot + Vector3.Cross(trunk.axis, Vector3.up) * (trunk.length * 0.5f);
                    EffectBuilder.PlayBreakDust(middle + Vector3.up * 0.15f, new Color(0.70f, 0.64f, 0.52f), 0.8f);
                }
            }
            else
            {
                trunk.rest += dt;
            }

            // 땅에 닿은 뒤 한 번 작게 튄다.
            float bounce = trunk.landed ? 4f * Mathf.Exp(-5f * trunk.rest) * Mathf.Abs(Mathf.Sin(trunk.rest * 11f)) : 0f;
            float sink = Mathf.Max(0f, trunk.rest - LieSeconds) / SinkSeconds;
            trunk.pivot.SetPositionAndRotation(trunk.foot + Vector3.down * (sink * sink * (trunk.girth + 0.4f)),
                Quaternion.AngleAxis(trunk.angle - bounce, trunk.axis));
            // 누운 잎은 사람 키만큼 두꺼우므로 가라앉으며 함께 오그라든다.
            trunk.pivot.localScale = Vector3.one * Mathf.Lerp(1f, 0.35f, Mathf.Clamp01(sink));
            return sink < 1f;
        }
    }
}
