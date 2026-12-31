using System;
using System.Collections.Generic;

namespace MakeGame.Systems
{
    /// <summary>
    /// 걸어 들어가는 동굴 하나의 모양. 섬 로컬 좌표에서 "여기가 빈 곳인가"를 Air 한 함수로 답한다.
    /// CaveMesher가 이 함수로 벽 메시를 만들고 지면에 구멍을 낸다. 방과 입구 목록은 CaveVolume에 그대로 들어간다.
    ///
    /// UnityEngine을 쓰지 않는 순수 계산이라 Tools/terrain/preview에서도 같은 코드를 돌린다.
    /// </summary>
    public sealed class CaveShape
    {
        /// <summary>방 하나. 가운데 바닥 자리, 바닥 반지름(가로, 세로), 천장 높이.</summary>
        public struct Chamber
        {
            public float x, z, floorY, radiusX, radiusZ, height;
        }

        /// <summary>곧은 통로 한 토막. 폭과 높이는 양 끝 값 사이에서 변한다.</summary>
        public struct Passage
        {
            public float x0, z0, x1, z1, floorY;
            public float width0, width1, height0, height1;
            public float before, after; // 양 끝에서 더 이어지는 길이(m)
            public float rise;          // x0에서 x1까지 바닥이 오르는 높이(m)
            public bool inner;          // 바깥에 닿지 않는 토막. 벽 요철을 줄이지 않는다
        }

        /// <summary>천장에서 하늘까지 뚫린 구멍.</summary>
        public struct Shaft
        {
            public float x, z, radius, bottomY;
            public bool barred; // 바위가 걸쳐 사람이 빠지지 않는 구멍
        }

        /// <summary>바깥과 통하는 입구. yaw는 안에서 밖을 보는 방향(0 = +Z, 시계 방향).</summary>
        public struct Mouth
        {
            public float x, z, floorY, yaw, width, height;
        }

        /// <summary>얕은 물웅덩이.</summary>
        public struct Pool
        {
            public float x, z, radius, depth, surfaceY;
        }

        public readonly List<Chamber> chambers = new List<Chamber>();
        public readonly List<Passage> passages = new List<Passage>();
        public readonly List<Shaft> shafts = new List<Shaft>();
        public readonly List<Mouth> mouths = new List<Mouth>();
        public readonly List<Pool> pools = new List<Pool>();

        /// <summary>벽 요철의 크기(m).</summary>
        public float roughness = 0.62f;

        /// <summary>동굴의 종류.</summary>
        public CaveKind kind = CaveKind.Hillside;

        private readonly int salt;
        private IslandTerrainShape land; // 빛 구멍에 걸친 바위를 지면 높이에 맞출 때 읽는다

        /// <summary>빈 동굴을 만든다. salt가 다르면 벽 요철이 달라진다.</summary>
        public CaveShape(int salt)
        {
            this.salt = salt;
        }

        /// <summary>
        /// 산허리 굴: 좁은 입구, 곧은 통로, 넓은 방, 천장의 빛 구멍, 안쪽 물웅덩이. 집을 짓기 가장 좋은 굴이다.
        /// 통로 가운데선은 월드 짝수 좌표에 있어 벽 한 칸과 문 한 칸으로 입구가 막힌다.
        /// </summary>
        public static CaveShape Hillside(IslandTerrainShape land, float corridor, float roomRadius, float roomHeight, int salt)
        {
            IslandTerrainShape.CaveSite site = land.cave;
            var cave = new CaveShape(salt) { land = land };
            float inX = -site.outX, inZ = -site.outZ;
            float sideX = -inZ, sideZ = inX;
            const float Width = 3.8f, Height = 2.7f;

            cave.passages.Add(new Passage
            {
                x0 = site.mouthX, z0 = site.mouthZ,
                x1 = site.mouthX + inX * corridor, z1 = site.mouthZ + inZ * corridor,
                floorY = site.floorY, width0 = Width, width1 = Width + 0.3f, height0 = Height, height1 = Height + 0.7f,
                before = EntryReach(land, site), after = 1.8f,
            });
            // 방은 통로 끝에서 옆으로 조금 비켜, 밖에서 안쪽 끝이 한눈에 보이지 않는다.
            float deep = corridor + roomRadius * 0.92f;
            float roomX = site.mouthX + inX * deep + sideX * 1.2f, roomZ = site.mouthZ + inZ * deep + sideZ * 1.2f;
            cave.chambers.Add(new Chamber
            {
                x = roomX, z = roomZ, floorY = site.floorY,
                radiusX = roomRadius + 0.6f, radiusZ = roomRadius + 0.6f, height = roomHeight,
            });
            cave.shafts.Add(new Shaft
            {
                x = roomX - inX * roomRadius * 0.38f, z = roomZ - inZ * roomRadius * 0.38f,
                radius = 1.7f, bottomY = site.floorY + roomHeight * 0.6f, barred = true,
            });
            cave.pools.Add(new Pool
            {
                x = roomX + inX * roomRadius * 0.62f + sideX * roomRadius * 0.52f,
                z = roomZ + inZ * roomRadius * 0.62f + sideZ * roomRadius * 0.52f,
                radius = roomRadius * 0.28f, depth = 0.2f, surfaceY = site.floorY - 0.085f,
            });
            cave.mouths.Add(new Mouth
            {
                x = site.mouthX, z = site.mouthZ, floorY = site.floorY,
                yaw = MathF.Atan2(site.outX, site.outZ) * 180f / MathF.PI, width = Width, height = Height,
            });
            return cave;
        }

        /// <summary>섬의 동굴을 만든다. 종류와 자리와 치수는 지형에 적힌 것(IslandCaveSites)을 쓴다.</summary>
        public static CaveShape Create(IslandTerrainShape land, int salt)
        {
            IslandCaveSites.Plan plan = land.cavePlan;
            switch (plan.kind)
            {
                case CaveKind.Collapsed: return Collapsed(land, plan, salt);
                case CaveKind.Tunnel: return Tunnel(land, plan, salt);
                case CaveKind.Sea: return Sea(land, plan, salt);
                case CaveKind.Pool: return Lake(land, plan, salt);
                default: return Hillside(land, plan.corridor, plan.room, plan.roomHeight, salt);
            }
        }

        /// <summary>입구, 곧은 통로, 옆으로 조금 비킨 방까지 놓는다. 종류마다 구멍과 물을 더한다. rise는 통로 바닥이 오르는 높이다.</summary>
        private static CaveShape Room(IslandTerrainShape land, IslandCaveSites.Plan plan, int salt, float rise)
        {
            IslandTerrainShape.CaveSite site = land.cave;
            var cave = new CaveShape(salt) { land = land, kind = plan.kind };
            float deep = IslandCaveSites.RoomDepth(plan);
            cave.passages.Add(new Passage
            {
                x0 = site.mouthX, z0 = site.mouthZ,
                x1 = site.mouthX - site.outX * plan.corridor, z1 = site.mouthZ - site.outZ * plan.corridor,
                floorY = site.floorY, rise = rise, width0 = plan.width, width1 = plan.width + 0.3f,
                height0 = plan.height, height1 = Math.Min(plan.height + 0.7f, plan.roomHeight) - rise * 0.5f,
                before = EntryReach(land, site), after = 1.8f,
            });
            cave.chambers.Add(new Chamber
            {
                x = site.mouthX - site.outX * deep + site.outZ * IslandCaveSites.RoomOffset,
                z = site.mouthZ - site.outZ * deep - site.outX * IslandCaveSites.RoomOffset,
                floorY = site.floorY + rise, radiusX = plan.room + 0.6f, radiusZ = plan.room + 0.6f, height = plan.roomHeight,
            });
            cave.AddMouth(site, plan);
            return cave;
        }

        /// <summary>
        /// 입구선 바깥으로 굴 바닥을 이어 내는 길이. 큰 섬의 지면 칸(1.6~2m)은 바위벽 밑동을 앞마당 쪽으로 비스듬히 끌어내려
        /// 0.3m를 넘는 턱을 남긴다. 그 턱이 끝나는 데까지 지면을 잘라 내고 굴 바닥을 깐다. 시작 섬은 칸이 1.25m라 짧게 둔다.
        /// </summary>
        private static float EntryReach(IslandTerrainShape land, IslandTerrainShape.CaveSite site)
        {
            if (land.form == IslandTerrainShape.Form.Start)
                return 1.6f;
            // 앞마당이 바깥으로 오르는 곳에서는 바닥 끝이 도로 턱이 되므로, 땅이 바닥보다 0.12m 높아지기 전에 멈춘다.
            float reach = 1.6f;
            while (reach < 3.3f && land.Height(site.mouthX + site.outX * (reach + 0.1f), site.mouthZ + site.outZ * (reach + 0.1f)) < site.floorY + 0.12f)
                reach += 0.1f;
            return reach;
        }

        /// <summary>입구 하나를 적는다.</summary>
        private void AddMouth(IslandTerrainShape.CaveSite site, IslandCaveSites.Plan plan)
        {
            mouths.Add(new Mouth
            {
                x = site.mouthX, z = site.mouthZ, floorY = site.floorY,
                yaw = MathF.Atan2(site.outX, site.outZ) * 180f / MathF.PI, width = plan.width, height = plan.height,
            });
        }

        /// <summary>무너진 천장 굴: 방 한가운데 지붕이 크게 뚫려 햇빛과 비가 든다. 떨어져도 입구로 걸어 나온다.</summary>
        private static CaveShape Collapsed(IslandTerrainShape land, IslandCaveSites.Plan plan, int salt)
        {
            CaveShape cave = Room(land, plan, salt, 0f);
            Chamber room = cave.chambers[0];
            cave.shafts.Add(new Shaft { x = room.x, z = room.z, radius = plan.shaft, bottomY = room.floorY + plan.roomHeight * 0.5f });
            return cave;
        }

        /// <summary>물웅덩이 굴: 큰 방 안쪽에 넓은 물이 있고, 그 위 갈라진 틈으로 빛이 든다. 입구 쪽 바닥은 말라 있다.</summary>
        private static CaveShape Lake(IslandTerrainShape land, IslandCaveSites.Plan plan, int salt)
        {
            CaveShape cave = Room(land, plan, salt, 0f);
            Chamber room = cave.chambers[0];
            IslandTerrainShape.CaveSite site = land.cave;
            float inward = plan.room * 0.46f, side = plan.room * 0.16f, size = plan.room * 0.42f;
            float x = room.x - site.outX * inward - site.outZ * side, z = room.z - site.outZ * inward + site.outX * side;
            cave.pools.Add(new Pool { x = x, z = z, radius = size, depth = 0.85f, surfaceY = room.floorY - 0.10f });
            cave.shafts.Add(new Shaft
            {
                x = x + site.outX * size * 0.3f, z = z + site.outZ * size * 0.3f,
                radius = plan.shaft, bottomY = room.floorY + plan.roomHeight * 0.6f, barred = true,
            });
            return cave;
        }

        /// <summary>해식 동굴: 바닷물이 드는 높은 입구에서 안쪽 모래밭으로 바닥이 오른다.</summary>
        private static CaveShape Sea(IslandTerrainShape land, IslandCaveSites.Plan plan, int salt)
        {
            CaveShape cave = Room(land, plan, salt, IslandCaveSites.ShelfHeight - IslandCaveSites.SeaFloor);
            cave.roughness = 0.8f; // 파도가 깎은 벽이라 더 거칠다
            return cave;
        }

        /// <summary>관통 굴: 산자락을 뚫고 반대쪽으로 나간다. 용암이 흐른 자리라 벽이 둥글고, 가운데에 빛 구멍이 하나 있다.</summary>
        private static CaveShape Tunnel(IslandTerrainShape land, IslandCaveSites.Plan plan, int salt)
        {
            var cave = new CaveShape(salt) { land = land, kind = plan.kind, roughness = 0.5f };
            IslandTerrainShape.CaveSite a = land.cave, b = land.caveBack;
            const float End = IslandCaveSites.TunnelEnd;
            float ax = a.mouthX - a.outX * End, az = a.mouthZ - a.outZ * End;
            float bx = b.mouthX - b.outX * End, bz = b.mouthZ - b.outZ * End;
            float wide = plan.width + 0.8f, tall = plan.height + 0.7f;
            cave.passages.Add(new Passage
            {
                x0 = a.mouthX, z0 = a.mouthZ, x1 = ax, z1 = az, floorY = a.floorY, width0 = plan.width, width1 = wide,
                height0 = plan.height, height1 = tall, before = EntryReach(land, a), after = 1.2f,
            });
            cave.passages.Add(new Passage
            {
                x0 = b.mouthX, z0 = b.mouthZ, x1 = bx, z1 = bz, floorY = a.floorY, width0 = plan.width, width1 = wide,
                height0 = plan.height, height1 = tall, before = EntryReach(land, b), after = 1.2f,
            });
            cave.passages.Add(new Passage
            {
                x0 = ax, z0 = az, x1 = bx, z1 = bz, floorY = a.floorY, width0 = wide, width1 = wide,
                height0 = tall, height1 = tall, before = 1.2f, after = 1.2f, inner = true,
            });
            cave.shafts.Add(new Shaft
            {
                x = (ax + bx) * 0.5f, z = (az + bz) * 0.5f, radius = plan.shaft, bottomY = a.floorY + plan.height * 0.7f, barred = true,
            });
            cave.AddMouth(a, plan);
            cave.AddMouth(b, plan);
            return cave;
        }

        // ── 빈 곳 ───────────────────────────────────────────────────────────────

        /// <summary>
        /// (x, y, z)가 동굴의 빈 곳이면 양수, 바위 속이면 음수. 값은 벽까지의 거리(m)에 가깝다.
        /// </summary>
        public float Air(float x, float y, float z)
        {
            float air = -4f, core = -4f, calm = 0f, wall = 0f, seam = 0f, floor = 0f, floorWeight = 0f;
            for (int i = 0; i < chambers.Count; i++)
            {
                Chamber c = chambers[i];
                float dx = (x - c.x) / c.radiusX, dz = (z - c.z) / c.radiusZ;
                float ring = MathF.Sqrt(dx * dx + dz * dz);
                float up = Math.Max(0f, y - c.floorY) / c.height;
                // 바닥 가까이는 벽이 서 있고 위로 갈수록 둥글게 모인다.
                float k = MathF.Pow(MathF.Pow(ring, 2.6f) + MathF.Pow(up, 2.2f), 1f / 2.4f);
                float d = (1f - k) * Math.Min(c.height, c.radiusX) * 0.85f;
                air = SmoothMax(air, d, 0.7f);
                wall = Math.Max(wall, Beside(d));
                Accumulate(ref floor, ref floorWeight, c.floorY, d);
            }
            for (int i = 0; i < passages.Count; i++)
            {
                Passage p = passages[i];
                float ax = p.x1 - p.x0, az = p.z1 - p.z0;
                float length = MathF.Sqrt(ax * ax + az * az);
                ax /= length; az /= length;
                float along = (x - p.x0) * ax + (z - p.z0) * az;
                float across = MathF.Abs(-(x - p.x0) * az + (z - p.z0) * ax);
                float s = Clamp01(along / length);
                float half = Lerp(p.width0, p.width1, s) * 0.5f, height = Lerp(p.height0, p.height1, s);
                float level = p.floorY + p.rise * s;
                float up = Math.Max(0f, y - level) / height;
                float k = MathF.Pow(MathF.Pow(across / half, 4f) + MathF.Pow(up, 3.4f), 1f / 3.8f);
                float d = Math.Min((1f - k) * Math.Min(half, height * 0.6f),
                    Math.Min(along + p.before, length + p.after - along));
                // 넓게 섞어 방과 만나는 모서리를 둥글린다. 좁게 섞으면 두 벽 사이에 얇고 뾰족한 바위가 남는다.
                air = SmoothMax(air, d, 1.8f);
                seam = Math.Max(seam, Math.Min(wall, Beside(d)));
                wall = Math.Max(wall, Beside(d));
                Accumulate(ref floor, ref floorWeight, level, d);
                // 사람이 서서 지나갈 만큼(폭 2.1m, 높이 2.5m)은 요철이 막지 못하게 남긴다.
                float over = Math.Max(0f, y - level - 1.5f);
                core = Math.Max(core, Math.Min(1.05f - MathF.Sqrt(across * across + over * over), Math.Min(along + p.before, length + p.after - along)));
                // 입구 둘레의 요철은 작게 해, 지은 벽과 문이 틈 없이 맞는다.
                if (!p.inner)
                    calm = Math.Max(calm, 1f - Smooth(2.5f, 5.5f, along));
            }

            for (int i = 0; i < shafts.Count; i++)
            {
                Shaft s = shafts[i];
                float dx = x - s.x, dz = z - s.z;
                float r = MathF.Sqrt(dx * dx + dz * dz);
                float d = Math.Min(s.radius + (s.barred ? 0.25f : 0.2f * s.radius) * Noise(x * 0.8f, y * 0.5f, z * 0.8f, 5) - r, y - s.bottomY);
                air = SmoothMax(air, d, 0.5f);
            }

            // 가로로 늘인 무늬라 벽에 층과 턱이 생긴다.
            if (air > -1.6f && air < 1.6f)
            {
                float rough = roughness * (1f - 0.72f * calm) * (1f - 0.85f * seam);
                air += rough * (Noise(x * 0.42f, y * 0.95f, z * 0.42f, 1) + 0.55f * Noise(x * 1.05f, y * 1.9f, z * 1.05f, 2)
                    + 0.22f * Noise(x * 2.4f, y * 2.9f, z * 2.4f, 3));
                air = SmoothMax(air, core, 0.3f);
            }

            for (int i = 0; i < shafts.Count; i++)
            {
                if (shafts[i].barred)
                    air = Math.Min(air, BarGap(shafts[i], x, y, z));
            }

            if (floorWeight > 0f)
                air = Math.Min(air, y - FloorHeight(floor / floorWeight, x, z));
            return air;
        }

        /// <summary>벽에 가까운 정도(0~1). 두 곳의 벽이 만나는 모서리에서 요철을 줄여 바위가 가시처럼 남지 않게 한다.</summary>
        private static float Beside(float distance)
        {
            return 1f - Smooth(0.5f, 1.7f, MathF.Abs(distance));
        }

        /// <summary>바닥 높이. 거의 평평하고 물웅덩이 자리만 팬다.</summary>
        private float FloorHeight(float level, float x, float z)
        {
            float y = level - 0.015f + 0.035f * Noise(x * 0.7f, 0.5f, z * 0.7f, 4) - 0.03f;
            for (int i = 0; i < pools.Count; i++)
            {
                Pool p = pools[i];
                float dx = x - p.x, dz = z - p.z;
                float r = MathF.Sqrt(dx * dx + dz * dz) / (p.radius * (1f + 0.22f * Noise(x * 0.6f, 9.5f, z * 0.6f, 6)));
                y -= p.depth * (1f - Smooth(0.55f, 1.25f, r));
            }
            return y;
        }

        /// <summary>빛 구멍에 걸친 바위. 틈은 0.8m를 넘지 않고, 둘레 지면 바로 아래를 따라 누워 있어 위에 올라서도
        /// 걸어 나올 수 있다. 반환값은 바위 바깥이면 양수다.</summary>
        private float BarGap(Shaft s, float x, float y, float z)
        {
            float best = 10f;
            float rx = x - s.x, rz = z - s.z;
            if (rx * rx + rz * rz > (s.radius + 1f) * (s.radius + 1f))
                return best;
            float level = land.Height(x, z) - 0.62f;
            if (y < level - 1f)
                return best;
            for (int k = 0; k < 4; k++)
            {
                // 두 개씩 나란히, 두 층으로 엇갈려 걸친다.
                float a = 0.6f + (k >> 1) * 1.5f, shift = ((k & 1) - 0.5f) * 1.25f;
                float dx = x - s.x, dz = z - s.z;
                float across = -dx * MathF.Sin(a) + dz * MathF.Cos(a) - shift;
                float along = dx * MathF.Cos(a) + dz * MathF.Sin(a);
                if (MathF.Abs(along) > s.radius + 1.6f)
                    continue;
                float dy = y - (level + (k >> 1) * 0.42f);
                float thick = 0.30f + 0.10f * Noise(x * 1.3f, y * 1.3f, z * 1.3f, 7);
                best = Math.Min(best, MathF.Sqrt(across * across + dy * dy) - thick);
            }
            return best;
        }

        /// <summary>가까운 방과 통로의 바닥 높이를 섞을 무게를 더한다.</summary>
        private static void Accumulate(ref float floor, ref float weight, float level, float distance)
        {
            float w = MathF.Exp(Math.Max(-8f, Math.Min(4f, distance)) * 1.5f);
            floor += level * w;
            weight += w;
        }

        // ── 종유석 ──────────────────────────────────────────────────────────────

        /// <summary>천장에서 내려온 종유석이나 바닥에서 솟은 석순 하나. 뿌리에서 끝까지 가늘어지는 돌기둥이다.</summary>
        public struct Spike
        {
            public float x, y, z;       // 뿌리(천장이나 바닥)
            public float length, radius;
            public bool up;             // 석순이면 true
        }

        /// <summary>
        /// 방 천장에 종유석을, 벽 가까운 바닥에 석순을 놓는다. 끝은 바닥에서 clearance 위라 걷거나 짓는 데 걸리지 않는다.
        /// </summary>
        public List<Spike> Spikes(float clearance, float density)
        {
            var spikes = new List<Spike>();
            for (int c = 0; c < chambers.Count; c++)
            {
                Chamber room = chambers[c];
                int count = (int)(room.radiusX * room.radiusZ * density);
                for (int i = 0; i < count; i++)
                {
                    // 몇 군데에 뭉쳐 난다.
                    int cluster = (int)(Hash(i, c, 3, 40) * 6f);
                    float a = (Hash(cluster, c, 5, 41) + 0.07f * (Hash(i, c, 6, 42) - 0.5f) * 3f) * MathF.PI * 2f;
                    float d = 0.25f + 0.6f * Hash(cluster, c, 7, 43) + 0.32f * (Hash(i, c, 8, 44) - 0.5f);
                    float x = room.x + MathF.Cos(a) * d * room.radiusX, z = room.z + MathF.Sin(a) * d * room.radiusZ;
                    float y = room.floorY + 1.6f;
                    if (Air(x, y, z) < 0.15f)
                        continue;
                    while (y < room.floorY + room.height + 2f && Air(x, y, z) > 0f)
                        y += 0.1f;
                    float free = y - room.floorY - clearance;
                    float size = Hash(i, c, 9, 45);
                    if (free < 0.35f || NearShaft(x, z))
                        continue;
                    float length = Math.Min(free, 0.35f + 1.5f * size * size);
                    spikes.Add(new Spike { x = x, y = y + 0.15f, z = z, length = length + 0.15f, radius = 0.07f + 0.13f * length });

                    // 큰 종유석 아래 벽 쪽 바닥에는 석순이 자란다.
                    if (d > 0.8f && size > 0.55f && !OnWay(x, z))
                        spikes.Add(new Spike { x = x, y = room.floorY - 0.15f, z = z, length = 0.4f + 0.6f * size, radius = 0.17f + 0.1f * size, up = true });
                }
            }
            return spikes;
        }

        /// <summary>통로에서 방으로 걸어 들어가는 자리인가. 그 자리에는 석순을 두지 않는다.</summary>
        private bool OnWay(float x, float z)
        {
            for (int i = 0; i < passages.Count; i++)
            {
                Passage p = passages[i];
                float ax = p.x1 - p.x0, az = p.z1 - p.z0, length = MathF.Sqrt(ax * ax + az * az);
                float along = ((x - p.x0) * ax + (z - p.z0) * az) / length;
                float across = MathF.Abs((z - p.z0) * ax - (x - p.x0) * az) / length;
                if (along > -1f && along < length + 5f && across < p.width1 * 0.5f + 0.5f)
                    return true;
            }
            return false;
        }

        /// <summary>천장 구멍 바로 밑인가. 그 자리에는 종유석을 두지 않는다.</summary>
        private bool NearShaft(float x, float z)
        {
            for (int i = 0; i < shafts.Count; i++)
            {
                float dx = x - shafts[i].x, dz = z - shafts[i].z;
                if (dx * dx + dz * dz < (shafts[i].radius + 0.5f) * (shafts[i].radius + 0.5f))
                    return true;
            }
            return false;
        }

        // ── 바깥 ────────────────────────────────────────────────────────────────

        /// <summary>동굴을 감싸는 상자(섬 로컬). 위쪽은 지면이 자르므로 top까지로 둔다.</summary>
        public void Bounds(float top, out float x0, out float y0, out float z0, out float x1, out float y1, out float z1)
        {
            x0 = z0 = y0 = float.MaxValue;
            x1 = z1 = float.MinValue;
            y1 = top;
            for (int i = 0; i < chambers.Count; i++)
            {
                Chamber c = chambers[i];
                Grow(ref x0, ref x1, c.x, c.radiusX + 1f);
                Grow(ref z0, ref z1, c.z, c.radiusZ + 1f);
                y0 = Math.Min(y0, c.floorY - 1f);
            }
            for (int i = 0; i < passages.Count; i++)
            {
                Passage p = passages[i];
                float reach = Math.Max(p.width0, p.width1) * 0.5f + 1f;
                Grow(ref x0, ref x1, p.x0, reach + p.before);
                Grow(ref x0, ref x1, p.x1, reach + p.after);
                Grow(ref z0, ref z1, p.z0, reach + p.before);
                Grow(ref z0, ref z1, p.z1, reach + p.after);
                y0 = Math.Min(y0, p.floorY - 1f);
            }
            // 웅덩이는 방 바닥보다 깊다. 상자가 얕으면 웅덩이 바닥에 면이 생기지 않는다.
            for (int i = 0; i < pools.Count; i++)
                y0 = Math.Min(y0, pools[i].surfaceY - pools[i].depth - 1f);
        }

        /// <summary>구간을 center 둘레 reach까지 넓힌다.</summary>
        private static void Grow(ref float low, ref float high, float center, float reach)
        {
            low = Math.Min(low, center - reach);
            high = Math.Max(high, center + reach);
        }

        /// <summary>
        /// 그 자리에 드는 하늘빛 0~1. 입구와 천장 구멍이 보이는 만큼만 밝다. 막힌 쪽은 되비친 빛만 조금 준다.
        /// </summary>
        public float Daylight(float x, float y, float z)
        {
            float light = 0f;
            for (int i = 0; i < mouths.Count; i++)
            {
                Mouth m = mouths[i];
                light += Seen(x, y, z, m.x, m.floorY + m.height * 0.55f, m.z, m.width * m.height * 1.3f);
            }
            for (int i = 0; i < shafts.Count; i++)
            {
                Shaft s = shafts[i];
                float area = MathF.PI * s.radius * s.radius * (s.barred ? 1.1f : 1.6f);
                light += Seen(x, y, z, s.x, s.bottomY + 0.5f, s.z, area);
            }
            return Clamp01(light);
        }

        /// <summary>넓이 area인 구멍이 보내는 빛의 비율. 사이에 바위가 있으면 약해진다.</summary>
        private float Seen(float x, float y, float z, float hx, float hy, float hz, float area)
        {
            float dx = hx - x, dy = hy - y, dz = hz - z;
            float square = dx * dx + dy * dy + dz * dz;
            float clear = 1f;
            const int Steps = 6;
            for (int i = 1; i < Steps; i++)
            {
                float t = (float)i / Steps;
                clear = Math.Min(clear, 0.16f + Smooth(-0.8f, 0.5f, Air(x + dx * t, y + dy * t, z + dz * t)));
            }
            return Math.Min(1f, clear) * area / (area * 0.8f + 2.2f * square);
        }

        // ── 계산 도구 ───────────────────────────────────────────────────────────

        /// <summary>두 거리값을 k(m) 폭으로 부드럽게 합치는 최댓값.</summary>
        private static float SmoothMax(float a, float b, float k)
        {
            float h = Math.Max(0f, k - MathF.Abs(a - b)) / k;
            return Math.Max(a, b) + h * h * k * 0.25f;
        }

        /// <summary>0~1로 자른다.</summary>
        private static float Clamp01(float v)
        {
            return v < 0f ? 0f : v > 1f ? 1f : v;
        }

        /// <summary>직선 보간.</summary>
        private static float Lerp(float a, float b, float t)
        {
            return a + (b - a) * t;
        }

        /// <summary>a에서 0, b에서 1이 되는 부드러운 계단.</summary>
        private static float Smooth(float a, float b, float v)
        {
            float t = Clamp01((v - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        /// <summary>-1~1의 3차원 값 노이즈. 채널이 다르면 서로 무관하다.</summary>
        private float Noise(float x, float y, float z, int channel)
        {
            int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y), iz = (int)MathF.Floor(z);
            float fx = x - ix, fy = y - iy, fz = z - iz;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            fz = fz * fz * (3f - 2f * fz);
            float a = Lerp(Lerp(Hash(ix, iy, iz, channel), Hash(ix + 1, iy, iz, channel), fx),
                Lerp(Hash(ix, iy + 1, iz, channel), Hash(ix + 1, iy + 1, iz, channel), fx), fy);
            float b = Lerp(Lerp(Hash(ix, iy, iz + 1, channel), Hash(ix + 1, iy, iz + 1, channel), fx),
                Lerp(Hash(ix, iy + 1, iz + 1, channel), Hash(ix + 1, iy + 1, iz + 1, channel), fx), fy);
            return Lerp(a, b, fz) * 2f - 1f;
        }

        /// <summary>격자점과 채널에서 0~1 값을 만든다.</summary>
        private float Hash(int x, int y, int z, int channel)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + z * 1274126177 + channel * 974711 + salt * 1103515245);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777215f;
            }
        }
    }
}
