using System;
using System.Collections.Generic;

namespace MakeGame.Systems
{
    /// <summary>
    /// 섬 어디가 숲이고 어디가 트인 들판인지, 큰 나무가 어디에 서는지를 정한다.
    ///
    /// Unity 없이도 돌아가는 순수 계산이라 Tools/terrain/preview.py와 Tools/blender/units/flora_scene.py가 같은
    /// 결과로 그림을 그린다. 좌표는 모두 섬 가운데 기준(m)이고, 같은 지형과 시드면 늘 같은 숲이다.
    /// 큰 나무(ForestCanopy)와 바닥 식물(ForestDecor)이 같은 값을 쓰므로 나무 밑이 늘 바닥 식물로 찬다.
    /// </summary>
    public sealed class ForestField
    {
        /// <summary>나무 종류. 앞의 넷은 활엽수(tree_a~d), 뒤의 넷은 야자다.</summary>
        public const int KindCount = 8;
        public const int FirstPalm = 4;
        private const int SmallTree = 2;      // tree_c
        private const int EmergentTree = 3;   // tree_d

        public struct Tree
        {
            public float x, z, scale, yaw;
            public float lean, leanBearing;   // 기우는 각(도)과 방위. 야자만 쓴다
            public byte kind;
        }

        /// <summary>나무를 심을 자리의 간격(m). 수관 지름이 8~13m라 숲에서는 지붕이 이어진다.</summary>
        private const float TreeSpacing = 5.2f;
        private const float MaxTreeSlope = 40f;

        // 시작 화면(방위 304도)의 구도. 바다 틈에는 숲을 두지 않고, 산이 보이는 틈에는 낮은 나무만 둔다.
        private const float SeaGapFrom = 298f, SeaGapTo = 352f;
        // 새 게임이 시작되는 해변과 그때 보는 방위(StartSpot의 X, Z, Yaw와 같은 값). 잔해의 연기와 산이 보여야
        // 하므로 앞 25m에는 큰 나무를 두지 않고, 그 뒤의 숲은 산 위쪽 절반이 드러나는 높이로 누른다.
        private const float BeachX = 37f, BeachZ = 21f, BeachHeading = 203f;
        private const float BeachClear = 25f, BeachSkyline = 0.135f;

        // 불시착하는 비행기가 미끄러지는 띠(StartSpot.IsCrashPath와 같은 값). 바다 쪽 끝, 섬 쪽 끝, 반폭.
        private const float PathSeaX = 64f, PathSeaZ = -39.3f, PathLandX = 16.6f, PathLandZ = -7.7f, PathHalfWidth = 20f;

        private const float SummitGapFrom = 266f, SummitGapTo = 298f, SummitGapReach = 36f;

        private readonly IslandTerrainShape shape;
        private readonly uint seed;
        private readonly float cover;
        private readonly float palmShare;
        private readonly bool isStart;
        private readonly float[] kindHeights;

        /// <param name="cover">숲이 덮는 정도(0~1). 0.5면 뭍의 절반쯤이다.</param>
        /// <param name="palmShare">숲에서 야자가 차지하는 비율(0~1).</param>
        /// <param name="kindHeights">종류별 모델 높이(m). KindCount개.</param>
        public ForestField(IslandTerrainShape shape, uint seed, float cover, float palmShare, bool isStart, float[] kindHeights)
        {
            this.shape = shape;
            this.seed = seed;
            this.cover = isStart ? Math.Max(cover, 0.58f) : cover;
            this.palmShare = palmShare;
            this.isStart = isStart;
            this.kindHeights = kindHeights;
        }

        /// <summary>
        /// 시작 해변에서 잔해의 연기와 산을 보는 시야를 가리지 않는 나무 높이의 한계(m). 시야 밖이면 아주 큰 값,
        /// 나무를 두면 안 되는 앞쪽이면 0이다.
        /// </summary>
        public float StartViewLimit(float x, float z)
        {
            if (!isStart)
                return float.MaxValue;
            if (IsCrashPath(x, z))
                return 0f;
            float dx = x - BeachX, dz = z - BeachZ;
            float distance = MathF.Sqrt(dx * dx + dz * dz);
            float off = MathF.Abs(MathF.IEEERemainder(Bearing(dx, dz) - BeachHeading, 360f));
            if (off > 50f)
                return distance < 5f ? 0f : float.MaxValue;
            if (distance < BeachClear)
                return 0f;
            if (distance > 78f)
                return float.MaxValue; // 산 위의 나무는 산의 윤곽이다
            float rise = shape.Height(x, z) - shape.Height(BeachX, BeachZ);
            return Math.Max(0f, 1.6f + BeachSkyline * distance - rise);
        }

        /// <summary>시작 섬에서 비행기가 미끄러지는 띠 안인가. 키 큰 식물은 두지 않는다.</summary>
        public bool IsCrashPath(float x, float z)
        {
            if (!isStart)
                return false;
            float ax = PathLandX - PathSeaX, az = PathLandZ - PathSeaZ;
            float length = MathF.Sqrt(ax * ax + az * az);
            float dx = x - PathSeaX, dz = z - PathSeaZ;
            float along = (dx * ax + dz * az) / length, across = (dx * az - dz * ax) / length;
            return along >= 0f && along <= length && MathF.Abs(across) <= PathHalfWidth;
        }

        /// <summary>길, 집터, 동굴 앞, 비탈길, 시작 자리의 가장자리까지 거리(m). 그 안이면 음수다.</summary>
        public float OpenDistance(float x, float z)
        {
            return shape.OpenDistance(x, z);
        }

        /// <summary>큰 바위가 놓인 자리인가. 바위는 다가갈 때 생기므로 물리로 묻지 않고 지형에 적힌 자리를 본다.</summary>
        public bool IsUnderBoulder(float x, float z)
        {
            return shape.IsUnderBoulder(x, z);
        }

        /// <summary>2m 높이표에서 읽은 지면 높이(m, 섬 로컬). 물리로 재기 전에 싸게 걸러 낼 때 쓴다.</summary>
        public float GroundHeight(float x, float z)
        {
            return shape.TableHeight(x, z);
        }

        /// <summary>동굴 안에 심을 식물(무너진 천장 굴). 없으면 빈 목록이다.</summary>
        public List<IslandTerrainShape.CavePlant> CavePlants
        {
            get { return shape.cavePlants; }
        }

        /// <summary>숲이면 1, 트인 들판이면 0. 경계는 약 5m에 걸쳐 바뀐다.</summary>
        public float Forest(float x, float z)
        {
            float height = shape.Height(x, z);
            if (height < 1.3f)
                return 0f;
            return Forest(x, z, height);
        }

        /// <summary>지면 높이를 이미 아는 곳에서 쓴다. 높이를 다시 계산하지 않아 훨씬 싸다.</summary>
        public float Forest(float x, float z, float height)
        {
            float v = 0.64f * Noise(x, z, 34f, 1u) + 0.36f * Noise(x, z, 12f, 2u);
            v += (cover - 0.5f) * 0.7f + 0.16f * Smooth(6f, 13f, height);
            if (isStart)
            {
                float bearing = Bearing(x, z), distance = MathF.Sqrt(x * x + z * z);
                // 산자락은 빽빽하게, 바다 틈은 비운다. 틈의 가장자리는 잡음으로 흐트러뜨린다.
                float edge = (Noise(x, z, 9f, 3u) - 0.5f) * 14f;
                float west = Smooth(196f, 212f, bearing + edge) * (1f - Smooth(SeaGapFrom - 6f, SeaGapFrom + 2f, bearing + edge));
                float sea = Smooth(SeaGapFrom - 4f, SeaGapFrom + 4f, bearing + edge) * (1f - Smooth(SeaGapTo - 4f, SeaGapTo + 4f, bearing + edge));
                v += 0.22f + 0.18f * west * (1f - Smooth(46f, 60f, distance)) - 0.7f * sea;
            }
            float open = shape.OpenDistance(x, z);
            return Smooth(0.38f, 0.50f, v) * Smooth(0.5f, 4.5f, open)
                * Smooth(1.5f, 2.6f, height + (Noise(x, z, 7f, 6u) - 0.5f) * 0.9f); // 모래와 만나는 선을 흐트러뜨린다
        }

        /// <summary>섬 전체의 큰 나무 자리.</summary>
        public List<Tree> PlaceTrees()
        {
            var trees = new List<Tree>();
            int half = (int)(shape.radius / TreeSpacing) + 1;
            for (int gz = -half; gz <= half; gz++)
            {
                for (int gx = -half; gx <= half; gx++)
                {
                    float x = (gx + (Hash(gx, gz, 10u) - 0.5f) * 0.85f) * TreeSpacing;
                    float z = (gz + (Hash(gx, gz, 11u) - 0.5f) * 0.85f) * TreeSpacing;
                    if (TryTree(gx, gz, x, z, out Tree tree))
                        trees.Add(tree);
                }
            }
            if (isStart)
            {
                AddSummitTrees(trees);
                AddBeachPalms(trees);
            }
            return trees;
        }

        private bool TryTree(int gx, int gz, float x, float z, out Tree tree)
        {
            tree = default;
            if (x * x + z * z > shape.radius * shape.radius)
                return false;
            float height = shape.Height(x, z);
            float open = shape.OpenDistance(x, z);
            if (height < 1.0f || open < 1.4f)
                return false;

            float forest = Forest(x, z, height);
            float roll = Hash(gx, gz, 12u);
            float shore = 1f - Smooth(2.4f, 3.4f, height);
            bool seaGap = isStart && Bearing(x, z) > SeaGapFrom && Bearing(x, z) < SeaGapTo;

            // 물가에는 야자가 무리 지어 서고, 들판에는 드문드문 한 그루씩 선다.
            float clump = Noise(x, z, 15f, 4u);
            float lone = shore > 0.5f ? (seaGap ? 0.10f : 0.55f) * Smooth(0.50f, 0.62f, clump) : seaGap ? 0.012f : 0.05f;
            if (roll >= Math.Max(forest * 0.94f, lone))
                return false;

            float slope = shape.SlopeDegrees(x, z);
            if (slope > MaxTreeSlope)
                return false;

            float size = Hash(gx, gz, 14u), pick = Hash(gx, gz, 13u);
            bool palm = forest < 0.25f || shore > 0.5f || pick < palmShare * (0.4f + 1.2f * Noise(x, z, 22f, 5u));
            int kind;
            float scale;
            if (palm)
            {
                kind = FirstPalm + Math.Min(3, (int)(Hash(gx, gz, 15u) * 4f));
                scale = 0.78f + 0.34f * size;
            }
            else
            {
                // 숲 가장자리와 비탈에는 낮은 나무, 안쪽에는 큰 나무, 가끔 지붕 위로 솟는 나무를 둔다.
                float edge = Math.Max(1f - forest, Smooth(24f, 36f, slope));
                float variety = Hash(gx, gz, 16u);
                kind = variety < 0.20f + 0.65f * edge ? SmallTree : variety > 0.90f ? EmergentTree : variety > 0.55f ? 1 : 0;
                scale = 0.80f + 0.38f * size;
            }

            if (isStart)
            {
                float bearing = Bearing(x, z), distance = MathF.Sqrt(x * x + z * z);
                if (distance < SummitGapReach && bearing > SummitGapFrom && bearing < SummitGapTo)
                {
                    if (!palm)
                        kind = SmallTree;
                    scale *= palm ? 0.62f : 0.72f;
                }
            }
            float limit = StartViewLimit(x, z);
            if (limit < kindHeights[kind] * scale)
            {
                // 키를 눌러야 하는 자리에는 낮은 종류를 쓴다. 그래도 넘치면 비우고 바닥 식물에 맡긴다.
                kind = palm ? FirstPalm : SmallTree;
                scale = Math.Min(scale, limit / kindHeights[kind]);
                if (scale < 0.55f)
                    return false;
            }

            float yaw = Hash(gx, gz, 17u) * 360f;
            tree = new Tree { x = x, z = z, kind = (byte)kind, scale = scale, yaw = yaw };
            if (palm)
            {
                // 야자는 조금씩 다른 쪽으로 기울고, 물가에서는 바다 쪽으로 더 눕는다.
                tree.lean = 7f * size + 7f * shore;
                tree.leanBearing = shore > 0.5f ? Bearing(x, z) + (pick - 0.5f) * 50f : Hash(gx, gz, 18u) * 360f;
            }
            return true;
        }

        /// <summary>
        /// 시작 섬 꼭대기에는 작은 야자 한 그루만 둔다. 큰 나무는 산을 작아 보이게 하고, 가운데는 표식 바위의 자리다.
        /// </summary>
        private static void AddSummitTrees(List<Tree> trees)
        {
            trees.RemoveAll(t => (t.x + 53f) * (t.x + 53f) + (t.z - 8f) * (t.z - 8f) < 64f);
            AddNear(trees, -50.6f, 4.6f, FirstPalm, 0.60f);
        }

        /// <summary>시작 해변의 야자 세 그루. 둘은 가운데로 휘어 들고, 하나는 정상을 가리지 않게 화면 밖으로 눕는다.</summary>
        private static void AddBeachPalms(List<Tree> trees)
        {
            AddBeachPalm(trees, 33f, 9.5f, FirstPalm + 1, 0.92f, 17f, -80f);
            AddBeachPalm(trees, 53f, 13f, FirstPalm + 2, 0.86f, 12f, 90f);
            AddBeachPalm(trees, 25f, 16f, FirstPalm, 0.95f, 20f, -80f);
        }

        private static void AddBeachPalm(List<Tree> trees, float offset, float distance, int kind, float scale, float lean, float toward)
        {
            float a = (BeachHeading + offset) / 57.29578f;
            AddNear(trees, BeachX + MathF.Sin(a) * distance, BeachZ + MathF.Cos(a) * distance, kind, scale);
            Tree tree = trees[trees.Count - 1];
            tree.lean = lean;
            tree.leanBearing = BeachHeading + toward;
            trees[trees.Count - 1] = tree;
        }

        private static void AddNear(List<Tree> trees, float x, float z, int kind, float scale)
        {
            for (int i = trees.Count - 1; i >= 0; i--)
            {
                float dx = trees[i].x - x, dz = trees[i].z - z;
                if (dx * dx + dz * dz < 9f)
                    trees.RemoveAt(i);
            }
            trees.Add(new Tree { x = x, z = z, kind = (byte)kind, scale = scale, yaw = 40f });
        }

        private static float Bearing(float x, float z)
        {
            float b = MathF.Atan2(x, z) * 57.29578f;
            return b < 0f ? b + 360f : b;
        }

        private static float Smooth(float a, float b, float v)
        {
            float t = Math.Min(1f, Math.Max(0f, (v - a) / (b - a)));
            return t * t * (3f - 2f * t);
        }

        private float Hash(int x, int z, uint salt)
        {
            unchecked
            {
                uint h = (uint)(x * 73856093) ^ (uint)(z * 19349663) ^ (seed + salt) * 0x9E3779B9u;
                h ^= h >> 16;
                h *= 0x7FEB352Du;
                h ^= h >> 15;
                h *= 0x846CA68Bu;
                h ^= h >> 16;
                return (h & 0xFFFFFFu) / (float)0x1000000u;
            }
        }

        private float Noise(float x, float z, float wavelength, uint salt)
        {
            float fx = x / wavelength, fz = z / wavelength;
            int x0 = (int)MathF.Floor(fx), z0 = (int)MathF.Floor(fz);
            float tx = fx - x0, tz = fz - z0;
            tx = tx * tx * (3f - 2f * tx);
            tz = tz * tz * (3f - 2f * tz);
            float a = Hash(x0, z0, salt + 100u), b = Hash(x0 + 1, z0, salt + 100u);
            float c = Hash(x0, z0 + 1, salt + 100u), d = Hash(x0 + 1, z0 + 1, salt + 100u);
            return (a + (b - a) * tx) * (1f - tz) + (c + (d - c) * tx) * tz;
        }
    }
}
