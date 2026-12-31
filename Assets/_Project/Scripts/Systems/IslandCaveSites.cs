using System;
using System.Collections.Generic;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>동굴의 종류(gameplay/TERRAIN.md 2.3절).</summary>
    public enum CaveKind
    {
        None,
        Hillside,   // 산허리 굴: 통로 끝에 방 하나. 집을 짓기 가장 좋다
        Collapsed,  // 무너진 천장 굴: 방 지붕이 크게 뚫려 나무와 덩굴이 자란다
        Tunnel,     // 관통 굴: 산자락을 뚫고 지나간다. 입구가 둘이다
        Sea,        // 해식 동굴: 바다 절벽 밑. 바닷물이 드나들고 안쪽에 모래밭이 있다
        Pool,       // 물웅덩이 굴: 큰 방과 넓은 물
    }

    /// <summary>
    /// 섬마다 동굴이 들어앉을 자리를 찾는다. 산을 깎거나 쌓지 않고, 이미 있는 산에서 지붕이 충분히 두껍고
    /// 앞마당까지 걸어서 닿는 곳을 고른다. 맞는 자리가 없으면 산허리 굴로 줄여 보고, 그래도 없으면 동굴이 없는 섬이 된다.
    ///
    /// UnityEngine을 쓰지 않는 순수 계산이다. 같은 지형이면 늘 같은 자리가 나온다.
    /// </summary>
    public static class IslandCaveSites
    {
        /// <summary>종류와 섬 크기에 따른 치수(m).</summary>
        public struct Plan
        {
            public CaveKind kind;
            public float width, height;       // 입구 폭과 높이
            public float corridor;            // 통로 길이(관통 굴은 전체 길이)
            public float room, roomHeight;    // 방 반지름과 천장 높이
            public float shaft;               // 천장 구멍의 반지름
        }

        /// <summary>큰 섬인지에 따라 치수를 고른다. big은 중형 이상(물웅덩이 굴은 특대)이다.</summary>
        public static Plan Size(CaveKind kind, bool big)
        {
            switch (kind)
            {
                case CaveKind.Collapsed:
                    return big
                        ? new Plan { kind = kind, width = 4f, height = 3.4f, corridor = 4f, room = 6f, roomHeight = 6f, shaft = 3.9f }
                        : new Plan { kind = kind, width = 3.4f, height = 3f, corridor = 3.5f, room = 4.6f, roomHeight = 4.6f, shaft = 2.9f };
                case CaveKind.Tunnel:
                    return big
                        ? new Plan { kind = kind, width = 4f, height = 3f, corridor = 34f, room = 0f, roomHeight = 0f, shaft = 1.1f }
                        : new Plan { kind = kind, width = 3.4f, height = 2.7f, corridor = 24f, room = 0f, roomHeight = 0f, shaft = 1.1f };
                case CaveKind.Sea:
                    return big
                        ? new Plan { kind = kind, width = 7f, height = 6.6f, corridor = 9f, room = 5.5f, roomHeight = 6f }
                        : new Plan { kind = kind, width = 5f, height = 5f, corridor = 7f, room = 4f, roomHeight = 4.4f };
                case CaveKind.Pool:
                    return big
                        ? new Plan { kind = kind, width = 3.8f, height = 2.7f, corridor = 10f, room = 9f, roomHeight = 6.5f, shaft = 1.1f }
                        : new Plan { kind = kind, width = 3.8f, height = 2.7f, corridor = 8f, room = 7.5f, roomHeight = 6f, shaft = 1.1f };
                default:
                    return big
                        ? new Plan { kind = CaveKind.Hillside, width = 3.8f, height = 2.7f, corridor = 5f, room = 5f, roomHeight = 5f, shaft = 1.7f }
                        : new Plan { kind = CaveKind.Hillside, width = 3.8f, height = 2.7f, corridor = 3.5f, room = 4.3f, roomHeight = 3.8f, shaft = 1.1f };
            }
        }

        /// <summary>섬 유형과 규모에 맞는 종류. 산이 낮은 유형의 작은 섬에는 굴을 파지 않는다.</summary>
        private static CaveKind KindFor(IslandArchetype archetype, IslandSize size)
        {
            if (size == IslandSize.Large || size == IslandSize.ExtraLarge)
                return CaveKind.Pool;
            switch (archetype)
            {
                case IslandArchetype.Tropical: return CaveKind.Hillside;
                case IslandArchetype.Jungle: return CaveKind.Collapsed;
                case IslandArchetype.Volcanic: return CaveKind.Tunnel;
                case IslandArchetype.Cliff: return CaveKind.Sea;
                default: return CaveKind.None;
            }
        }

        /// <summary>섬에 동굴 자리를 정해 준다. 시작 섬은 자리가 정해져 있어 치수만 적는다.</summary>
        public static void Place(IslandTerrainShape land, IslandArchetype archetype, IslandSize size)
        {
            if (land.form == IslandTerrainShape.Form.Start)
            {
                land.SetCave(Size(CaveKind.Hillside, true), land.cave, default, null);
                return;
            }
            land.SetCave(default, default, default, null);
            CaveKind kind = KindFor(archetype, size);
            if (kind == CaveKind.None)
                return;

            bool big = kind == CaveKind.Pool ? size == IslandSize.ExtraLarge : size != IslandSize.Small;
            Plan plan = Size(kind, big);
            bool found = TryFind(land, plan, out IslandTerrainShape.CaveSite front, out IslandTerrainShape.CaveSite back, out float[] shelf);
            if (!found && big)
            {
                plan = Size(kind, false);
                found = TryFind(land, plan, out front, out back, out shelf);
            }
            if (!found)
            {
                plan = Size(CaveKind.Hillside, false);
                found = TryFind(land, plan, out front, out back, out shelf);
            }
            if (found)
                land.SetCave(plan, front, back, shelf);
        }

        /// <summary>방이 통로 가운데선에서 옆으로 비킨 거리(m).</summary>
        public const float RoomOffset = 1.2f;

        /// <summary>입구선에서 방 가운데까지의 거리(m).</summary>
        public static float RoomDepth(Plan plan)
        {
            return plan.corridor + plan.room * 0.92f;
        }

        /// <summary>천장까지의 높이. ring은 방 가운데에서 벽까지를 1로 본 거리다(CaveShape.Air와 같은 곡선).</summary>
        private static float Ceiling(Plan plan, float ring)
        {
            return plan.roomHeight * MathF.Pow(Math.Max(0f, 1f - MathF.Pow(ring, 2.6f)), 1f / 2.2f);
        }

        /// <summary>해식 동굴 입구의 바닥 높이. 물이 허리 아래로 찬다.</summary>
        public const float SeaFloor = -0.8f;

        /// <summary>물가 길과 해식 동굴 안쪽 모래밭의 높이.</summary>
        public const float ShelfHeight = 0.8f;

        /// <summary>가장 좋은 자리를 찾는다. 없으면 false다. 지형에는 아직 동굴 앞마당이 없어야 한다.</summary>
        public static bool TryFind(IslandTerrainShape land, Plan plan, out IslandTerrainShape.CaveSite front,
            out IslandTerrainShape.CaveSite back, out float[] shelf)
        {
            front = back = default;
            shelf = null;
            float best = 0f;
            int limit = (int)(land.radius * 0.5f) * 2;
            bool sea = plan.kind == CaveKind.Sea;
            for (int z = -limit; z <= limit; z += 2)
                for (int x = -limit; x <= limit; x += 2)
                {
                    float here = land.TableHeight(x, z);
                    if (here < (sea ? -2f : 5f) || here > 24f)
                        continue;
                    for (int turn = 0; turn < 4; turn++)
                    {
                        float ox = turn == 0 ? 1f : turn == 1 ? -1f : 0f, oz = turn == 2 ? 1f : turn == 3 ? -1f : 0f;
                        IslandTerrainShape.CaveSite other = default;
                        float[] way = null;
                        float floor = SeaFloor;
                        float score = plan.kind == CaveKind.Tunnel ? TunnelScore(land, plan, x, z, ox, oz, best, out floor, out other)
                            : sea ? SeaScore(land, plan, x, z, ox, oz, best, out way)
                            : RoomScore(land, plan, x, z, ox, oz, out floor);
                        if (score <= best)
                            continue;
                        best = score;
                        front = new IslandTerrainShape.CaveSite
                        {
                            valid = true, mouthX = x, mouthZ = z, outX = ox, outZ = oz, floorY = floor,
                        };
                        back = other;
                        shelf = way;
                    }
                }
            return best > 0f;
        }

        /// <summary>
        /// 입구 하나를 본다. 앞마당은 걸어서 닿는 완만한 땅이고, 입구선에서는 산이 처마보다 높아야 한다.
        /// 나쁘면 0, 좋을수록 1에 가깝다.
        /// </summary>
        private static float MouthScore(IslandTerrainShape land, Plan plan, float x, float z, float ox, float oz, float floor)
        {
            float wall = land.TableHeight(x - ox, z - oz) - floor;
            if (wall < plan.height + 1.1f || wall > 12f)
                return 0f;
            for (int side = -1; side <= 1; side++)
            {
                float px = x - oz * side * 2.4f, pz = z + ox * side * 2.4f;
                if (land.TableHeight(px - ox * 1.5f, pz - oz * 1.5f) < floor + plan.height + 0.6f)
                    return 0f;
                // 앞마당은 깎기만 하고 쌓지 않으므로 바닥보다 낮은 데가 있으면 안 된다.
                for (float d = 1.5f; d <= 9f; d += 1.5f)
                {
                    float ground = land.TableHeight(px + ox * d, pz + oz * d) - floor;
                    if (ground < -0.45f - 0.12f * Math.Max(0f, d - 4f) || ground > 5.5f - d * 0.35f)
                        return 0f;
                }
            }
            if (!land.IsReachable(x + ox * 10f, z + oz * 10f) || land.IsOnRoute(x, z, 5f) || land.IsOnRoute(x + ox * 5f, z + oz * 5f, 3f))
                return 0f;
            return 1f - 0.05f * Math.Abs(wall - 6f);
        }

        /// <summary>앞마당의 높이에서 굴 바닥 높이를 정한다.</summary>
        private static float FloorAt(IslandTerrainShape land, float x, float z, float ox, float oz)
        {
            float low = float.MaxValue;
            for (int side = -1; side <= 1; side++)
                for (float d = 4f; d <= 8f; d += 2f)
                    low = Math.Min(low, land.TableHeight(x + ox * d - oz * side * 2f, z + oz * d + ox * side * 2f));
            return low + 0.25f;
        }

        /// <summary>통로와 방 하나로 된 굴이 이 자리에 맞는 정도.</summary>
        private static float RoomScore(IslandTerrainShape land, Plan plan, float x, float z, float ox, float oz, out float floor)
        {
            floor = FloorAt(land, x, z, ox, oz);
            if (floor < 2.4f || floor > 12f)
                return 0f;
            float score = MouthScore(land, plan, x, z, ox, oz, floor);
            if (score <= 0f)
                return 0f;
            for (float d = 2f; d <= plan.corridor; d += 1.5f)
            {
                if (land.TableHeight(x - ox * d, z - oz * d) < floor + plan.height + 1.3f)
                    return 0f;
            }

            float deep = RoomDepth(plan), rx = x - ox * deep + oz * RoomOffset, rz = z - oz * deep - ox * RoomOffset;
            bool open = plan.kind == CaveKind.Collapsed;
            float cover = float.MaxValue;
            for (int ring = 0; ring <= 4; ring++)
                for (int k = 0; k < (ring == 0 ? 1 : 10); k++)
                {
                    float r = ring * 0.25f * (plan.room + 0.6f), a = k * MathF.PI / 5f;
                    float px = rx + r * MathF.Cos(a), pz = rz + r * MathF.Sin(a);
                    float ground = land.TableHeight(px, pz);
                    // 뚫린 천장 위로 산길이 지나가면 안 된다. 다른 굴은 지붕이 두꺼우면 괜찮다.
                    if (land.IsOnRoute(px, pz, open ? 2.5f : 0f) && (open || ground < floor + plan.roomHeight + 4f))
                        return 0f;
                    if (open && r < plan.shaft)
                        continue;
                    cover = Math.Min(cover, ground - floor - Ceiling(plan, ring * 0.25f));
                }
            if (cover < (open ? 1.0f : 2.2f))
                return 0f;
            if (open)
            {
                // 구멍의 깊이. 너무 깊으면 굴이 어둡고 떨어질 때 다친다. 얕으면 천장이 남지 않는다.
                float depth = land.TableHeight(rx, rz) - floor;
                if (depth < plan.roomHeight + 0.6f || depth > plan.roomHeight + 5f)
                    return 0f;
                score += 1f - 0.2f * Math.Abs(depth - plan.roomHeight - 1.8f);
            }
            else
            {
                // 빛 구멍이 길면 빛이 바닥에 닿지 않는다. 지붕이 얇은 자리를 고른다.
                score -= 0.06f * Math.Max(0f, land.TableHeight(rx - ox * plan.room * 0.3f, rz - oz * plan.room * 0.3f) - floor - plan.roomHeight - 4f);
            }
            float away = MathF.Sqrt(x * x + z * z) / land.radius;
            return score + 0.25f * Math.Min(cover, 6f) / 6f + 0.6f * (1f - away) - 0.12f * Math.Abs(floor - 3.6f);
        }

        /// <summary>관통 굴의 곧은 입구 토막의 길이(m).</summary>
        public const float TunnelEnd = 5f;

        /// <summary>
        /// 관통 굴이 이 자리에 맞는 정도. 두 입구는 서로 반대쪽을 보고, 가운데 토막이 비스듬해 끝에서 끝이 보이지 않는다.
        /// </summary>
        private static float TunnelScore(IslandTerrainShape land, Plan plan, float x, float z, float ox, float oz, float best,
            out float floor, out IslandTerrainShape.CaveSite back)
        {
            back = default;
            floor = FloorAt(land, x, z, ox, oz);
            if (floor < 2.4f || floor > 14f || MouthScore(land, plan, x, z, ox, oz, floor) <= 0f)
                return 0f;
            float found = 0f, level = floor;
            for (float length = plan.corridor - 6f; length <= plan.corridor + 8f; length += 2f)
                for (float shift = -10f; shift <= 10f; shift += 2f)
                {
                    float bx = x - ox * length - oz * shift, bz = z - oz * length + ox * shift;
                    float far = FloorAt(land, bx, bz, -ox, -oz);
                    if (MathF.Abs(far - level) > 2.2f)
                        continue;
                    float low = Math.Min(level, far);
                    float a = MouthScore(land, plan, x, z, ox, oz, low), b = MouthScore(land, plan, bx, bz, -ox, -oz, low);
                    if (a <= 0f || b <= 0f)
                        continue;
                    float cover = float.MaxValue;
                    for (float d = 2f; d <= length - 2f; d += 1.5f)
                    {
                        float s = Math.Max(0f, Math.Min(1f, (d - TunnelEnd) / (length - TunnelEnd * 2f))) * shift;
                        for (int side = -1; side <= 1; side++)
                        {
                            float px = x - ox * d - oz * (s + side * 2f), pz = z - oz * d + ox * (s + side * 2f);
                            float ground = land.TableHeight(px, pz);
                            if (land.IsOnRoute(px, pz, 0f) && ground < low + plan.height + 4f)
                                ground = -99f;
                            cover = Math.Min(cover, ground - low - plan.height - 0.7f);
                        }
                    }
                    if (cover < 0.7f)
                        continue;
                    float away = MathF.Sqrt(x * x + z * z) / land.radius;
                    float score = a + b + 0.06f * MathF.Abs(shift) - 0.03f * MathF.Abs(length - plan.corridor) + 0.4f * (1f - away)
                        + 0.05f * Math.Min(cover, 4f)
                        - 0.05f * Math.Max(0f, land.TableHeight((x + bx) * 0.5f, (z + bz) * 0.5f) - low - plan.height - 5f);
                    if (score <= found || score <= best)
                        continue;
                    found = score;
                    floor = low;
                    back = new IslandTerrainShape.CaveSite { valid = true, mouthX = bx, mouthZ = bz, outX = -ox, outZ = -oz, floorY = low };
                }
            if (found > 0f)
                back.floorY = floor;
            return found;
        }

        /// <summary>해식 동굴이 이 자리에 맞는 정도. 앞은 바다, 뒤는 절벽이고 가까운 해변에서 물가 길로 이어진다.</summary>
        private static float SeaScore(IslandTerrainShape land, Plan plan, float x, float z, float ox, float oz, float best, out float[] shelf)
        {
            shelf = null;
            float top = SeaFloor + plan.height;
            for (int side = -1; side <= 1; side++)
            {
                float px = x - oz * side * (plan.width * 0.5f + 0.6f), pz = z + ox * side * (plan.width * 0.5f + 0.6f);
                if (land.TableHeight(px + ox * 5f, pz + oz * 5f) > -0.5f || land.TableHeight(px + ox * 9f, pz + oz * 9f) > -1.2f
                    || land.TableHeight(px - ox * 2.5f, pz - oz * 2.5f) < top + 0.8f)
                    return 0f;
            }
            for (float d = 4f; d <= plan.corridor; d += 1.5f)
            {
                if (land.TableHeight(x - ox * d, z - oz * d) < top + 1.6f)
                    return 0f;
            }
            float deep = RoomDepth(plan), rx = x - ox * deep + oz * RoomOffset, rz = z - oz * deep - ox * RoomOffset;
            float cover = float.MaxValue;
            for (int ring = 0; ring <= 4; ring++)
                for (int k = 0; k < (ring == 0 ? 1 : 10); k++)
                {
                    float r = ring * 0.25f * (plan.room + 0.6f), a = k * MathF.PI / 5f;
                    float px = rx + r * MathF.Cos(a), pz = rz + r * MathF.Sin(a), ground = land.TableHeight(px, pz);
                    if (land.IsOnRoute(px, pz, 0f) && ground < ShelfHeight + plan.roomHeight + 4f)
                        return 0f;
                    cover = Math.Min(cover, ground - ShelfHeight - Ceiling(plan, ring * 0.25f));
                }
            if (cover < 2f)
                return 0f;

            float score = 0f;
            for (int turn = -1; turn <= 1; turn += 2)
            {
                float[] way = Shelf(land, plan, x, z, ox, oz, turn, out float length);
                if (way == null)
                    continue;
                float s = 2f - length / 60f + 0.05f * Math.Min(cover, 6f);
                if (s <= score || s <= best)
                    continue;
                score = s;
                shelf = way;
            }
            return score;
        }

        /// <summary>입구 옆에서 해안을 따라 가장 가까운 해변까지 가는 물가 길. 60m 안에 해변이 없거나 길이 끊기면 null이다.</summary>
        private static float[] Shelf(IslandTerrainShape land, Plan plan, float x, float z, float ox, float oz, int turn, out float length)
        {
            length = 0f;
            var points = new List<float>();
            float bearing = MathF.Atan2(z, x);
            // 섬 가운데에서 볼 때 각이 turn 쪽으로 늘어나는 옆
            float side = (-MathF.Sin(bearing) * -oz + MathF.Cos(bearing) * ox) * turn >= 0f ? 1f : -1f;
            float offset = plan.width * 0.5f + 2.2f;
            float lastX = x - oz * side * offset + ox * 2f, lastZ = z + ox * side * offset + oz * 2f;
            points.Add(lastX); points.Add(lastZ); points.Add(ShelfHeight * 0.75f);
            float angle = MathF.Atan2(lastZ, lastX);
            for (int i = 0; i < 24 && length < 60f; i++)
            {
                angle += turn * 3.5f / land.radius;
                float cos = MathF.Cos(angle), sin = MathF.Sin(angle);
                float r = land.radius;
                while (r > 10f && land.TableHeight(cos * r, sin * r) < 0.3f)
                    r -= 0.5f;
                float px = cos * r, pz = sin * r;
                float step = MathF.Sqrt((px - lastX) * (px - lastX) + (pz - lastZ) * (pz - lastZ));
                if (step > 9f)
                    return null;
                length += step;
                points.Add(px); points.Add(pz); points.Add(ShelfHeight);
                lastX = px; lastZ = pz;
                float ix = cos * (r - 5f), iz = sin * (r - 5f), inner = land.TableHeight(ix, iz);
                if (inner < 2f && inner > 0.4f && land.IsReachable(ix, iz))
                {
                    points.Add(ix); points.Add(iz); points.Add(inner);
                    return points.ToArray();
                }
            }
            return null;
        }
    }
}
