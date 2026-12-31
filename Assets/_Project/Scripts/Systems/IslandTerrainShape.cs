using System;
using System.Collections.Generic;

namespace MakeGame.Systems
{
    /// <summary>
    /// 섬 하나의 높이 함수. 좌표는 섬 로컬(m), x는 동쪽, z는 북쪽, y = 0이 해수면이다.
    ///
    /// 큰 모양은 네 가지로 만든다.
    ///  · 해안선: 방위별 해안 거리. 만과 곶, 절벽 해안과 모래 해안을 여기서 정한다.
    ///  · 산: 봉우리, 능선, 탁상 고원. 서로 부드럽게 겹치고 바다 쪽 절벽에서 잘린다.
    ///  · 결: 산에는 굵은 골과 잔 골, 평지에는 얕은 굴곡.
    ///  · 사람이 쓰는 자리: 가운데 평지, 집터, 정상까지 걸어 오르는 길, 동굴 앞마당.
    ///    마지막에 덮으므로 결이 어떻게 나와도 걸을 수 있다.
    ///
    /// 난수 대신 (월드 시드, 섬 번호) 해시만 써서 같은 월드는 늘 같은 지형이 된다. UnityEngine을 쓰지 않아
    /// 여러 스레드에서 불러도 되고, Tools/terrain/preview가 이 파일을 그대로 컴파일해 그림을 그린다.
    /// </summary>
    public sealed class IslandTerrainShape
    {
        /// <summary>섬 윤곽의 종류. 이웃한 섬끼리 겹치지 않게 IslandTerrainForms가 나눠 준다.</summary>
        public enum Form
        {
            Start,      // 시작 섬: 서쪽 봉우리, 서쪽 바다 절벽, 남동쪽 넓은 만
            Peak,       // 봉우리 하나가 치솟은 섬
            Mesa,       // 한쪽이 절벽인 탁상 섬
            Crescent,   // 가운데가 만으로 파인 초승달 섬
            Spine,      // 한쪽 해안을 따라 긴 능선
            Atoll,      // 얕은 석호를 두른 낮은 산호섬
            TwinInlet,  // 봉우리 둘 사이로 좁은 만이 들어온 섬
            Hills,      // 언덕과 곶이 여럿인 섬
        }

        /// <summary>동굴을 넣을 자리. 지면은 앞마당과 바위벽까지만 만들고, 굴 안쪽은 동굴 모델이 맡는다.</summary>
        public struct CaveSite
        {
            public bool valid;
            public float mouthX, mouthZ;   // 입구 가운데
            public float outX, outZ;       // 입구가 열린 방향. 건축 격자에 맞게 늘 동서남북 중 하나
            public float floorY;           // 앞마당과 입구 바닥 높이
        }

        private struct Peak
        {
            public float x, z, height, radius, power, gullies, gullyDepth, phase;
        }

        private struct Ridge
        {
            public float x0, z0, h0, x1, z1, h1, width;
        }

        private struct Mesa
        {
            public float x, z, radius, height, wall;
        }

        private struct Pad
        {
            public float x, z, halfX, halfZ, height, shoulder;
        }

        /// <summary>해변으로 곧게 내려가는 비탈길. 여객기 자리와 뗏목 자리에 쓴다.</summary>
        private struct Slipway
        {
            public float dirX, dirZ, from, shore, halfWidth, shoulder;
        }

        private const int CoastSamples = 720;
        private const int SoftSpan = 16; // 넓게 펼 때 양옆으로 보는 표본 수
        private const float Tau = 6.2831853f;
        private const float MaxLandHeight = 45f;

        /// <summary>가운데 평지의 높이(m).</summary>
        public const float SpawnHeight = 3.2f;

        public readonly Form form;
        public readonly float radius;
        public CaveSite cave;

        /// <summary>반대쪽으로 난 두 번째 입구. 관통 굴에만 있다.</summary>
        public CaveSite caveBack;

        /// <summary>이 섬 동굴의 종류와 치수. IslandCaveSites가 자리와 함께 정한다.</summary>
        public IslandCaveSites.Plan cavePlan;

        /// <summary>동굴 안에 자라는 식물 하나. 높이까지 정해져 있어 지면을 다시 재지 않는다(섬 로컬).</summary>
        public struct CavePlant
        {
            public bool tree;       // true면 species는 ForestField의 나무 종류, 아니면 ForestDecor의 식물 번호
            public byte species;
            public float x, y, z, yaw, scale;
        }

        /// <summary>동굴을 만들 때 IslandCaves가 채우고, 숲과 바닥 식물이 심는다.</summary>
        public readonly List<CavePlant> cavePlants = new List<CavePlant>();

        /// <summary>지면에 뚫린 구멍 둘레(섬 로컬). 이 안에는 풀, 초목, 자원, 동물을 놓지 않는다.</summary>
        public struct Opening
        {
            public float x, z, radius;
        }

        /// <summary>동굴을 놓을 때 IslandCaves가 채운다. 비어 있으면 동굴이 없는 섬이다.</summary>
        public readonly List<Opening> openings = new List<Opening>();

        private readonly uint seed;
        private readonly float[] coast = new float[CoastSamples];
        private readonly float[] coastWobble = new float[CoastSamples];
        private readonly float[] coastSoft = new float[CoastSamples]; // 넓게 편 해안 거리와 절벽 정도.
        private readonly float[] cliffSoft = new float[CoastSamples]; // 물가에서 멀어질수록 이쪽을 쓴다.
        private readonly float[] coastCos = new float[CoastSamples];
        private readonly float[] cliff = new float[CoastSamples];
        private readonly List<Peak> peaks = new List<Peak>();
        private readonly List<Ridge> ridges = new List<Ridge>();
        private readonly List<Mesa> mesas = new List<Mesa>();
        private readonly List<Pad> pads = new List<Pad>();
        private readonly List<float[]> path = new List<float[]>();
        private readonly List<Slipway> slipways = new List<Slipway>();

        private float plainHeight = 3.4f;
        private float cliffTop = 8f;
        private float relief = 1f;
        private float warp = 3f;
        private float beachWidth = 16f;
        private float lagoonX, lagoonZ, lagoonRadius, lagoonDepth;
        private float rolling = 1.5f;

        /// <summary>섬 하나의 모양을 정한다. heightScale과 roughness는 섬 유형(아키타입)의 배율이다.</summary>
        public IslandTerrainShape(int worldSeed, int islandId, float radius, Form form,
            float heightScale, float roughness)
        {
            unchecked { seed = Mix((uint)worldSeed * 0x9E3779B1u ^ (uint)islandId * 0x85EBCA77u ^ 0x7A3D1Fu); }
            this.radius = radius;
            this.form = form;
            relief = roughness;

            if (form == Form.Start)
                BuildStart();
            else
            {
                BuildOther(heightScale);
                // 물가와 메시 끝 사이에 얕은 바다가 들어갈 10m를 남긴다(물고기 자리, 해저와 이어지는 곳).
                for (int i = 0; i < CoastSamples; i++)
                {
                    float over = coast[i] - (radius - 18f);
                    if (over > 0f)
                        coast[i] = radius - 18f + 8f * (1f - MathF.Exp(-over / 8f));
                }
            }

            for (int i = 0; i < CoastSamples; i++)
            {
                float total = 0f;
                for (int k = -SoftSpan; k <= SoftSpan; k++)
                {
                    float weight = SoftSpan + 1 - Math.Abs(k);
                    int j = (i + k + CoastSamples) % CoastSamples;
                    coastSoft[i] += coast[j] * weight;
                    cliffSoft[i] += cliff[j] * weight;
                    total += weight;
                }
                coastSoft[i] /= total;
                cliffSoft[i] /= total;
            }

            for (int i = 0; i < CoastSamples; i++)
            {
                float slope = (coast[(i + 1) % CoastSamples] - coast[(i + CoastSamples - 1) % CoastSamples])
                    / (2f * Tau / CoastSamples);
                float ratio = slope / Math.Max(1f, coast[i]);
                coastCos[i] = Math.Max(0.45f, 1f / MathF.Sqrt(1f + ratio * ratio));
            }
        }

        // ── 시작 섬 ─────────────────────────────────────────────────────────────

        /// <summary>
        /// 시작 섬은 손으로 정한 모양이다(gameplay/TERRAIN.md 1절, gfx/STAGE3.md 구도 기준).
        /// 봉우리는 시작 화면(방위 304도)의 왼쪽, 바다 틈은 오른쪽, 여객기와 넓은 만은 남동쪽(124도)에 있다.
        /// </summary>
        private void BuildStart()
        {
            // 방위(북 0도, 시계 방향)와 해안 거리(m).
            SetCoastByBearing(new float[]
            {
                0, 63, 14, 68, 28, 75, 42, 74, 54, 62, 68, 50, 82, 44, 96, 42, 110, 44, 124, 46, 140, 51,
                154, 61, 166, 73, 176, 74, 188, 66, 202, 63, 218, 67, 234, 71, 250, 70, 266, 69, 280, 67,
                291, 69, 304, 72, 318, 70, 334, 61, 348, 59,
            }, 1.3f);
            SetCliff(246f, 38f, 16f);
            AddCliff(39f, 10f, 13f);
            AddCliff(171f, 6f, 10f);
            cliffTop = 9f;
            warp = 1.8f;
            rolling = 0.75f;

            Polar(279f, 54f, out float px, out float pz);
            AddPeak(px, pz, 29f, 31f, 1.15f, 5, 0.24f);
            Polar(229f, 49f, out float sx, out float sz);
            AddPeak(sx, sz, 18f, 22f, 1.1f, 5, 0.26f);
            // 정상과 어깨 봉우리 사이는 안장처럼 꺼진다. 시작 화면에서 능선이 수평 담으로 보이지 않게 한다.
            AddRidge(px, pz, 22f, -43f, -18f, 11.5f, 11f);
            AddRidge(-43f, -18f, 11.5f, sx, sz, 14f, 9f);
            // 동굴이 들어앉을 산자락. 봉우리에서 시작 자리 쪽으로 뻗는다.
            Polar(99f, 1f, out float ox, out float oz);
            AddRidge(px + ox * 6f, pz + oz * 6f, 21f, px + ox * 27f, pz + oz * 27f, 9.5f, 15f);
            // 만을 감싸는 두 곶의 낮은 바위 언덕.
            Polar(37f, 60f, out float cx, out float cz);
            AddPeak(cx, cz, 10f, 21f, 1.0f, 3, 0.2f);
            Polar(170f, 61f, out float dx, out float dz);
            AddPeak(dx, dz, 6.5f, 17f, 1.0f, 3, 0.2f);

            AddPath(0f, 0f, SpawnHeight, -13f, -11f, 4.6f, -25f, -22f, 9.2f, -36f, -26f, 13.6f,
                -43f, -18.5f, 12.6f, -50f, -9f, 17.2f, -45f, 0f, 21.6f, -46.5f, 8f, 25.9f, px, pz, 28.8f);
            AddSlipway(124f, 10f, 47f, 11f, 7f);
            AddSlipway(304f, 44f, 72f, 6f, 9f);
            pads.Add(new Pad { x = 10f, z = 30f, halfX = 9f, halfZ = 7.5f, height = 4f, shoulder = 9f });
            pads.Add(new Pad { x = px, z = pz, halfX = 1.2f, halfZ = 1.2f, height = 28.8f, shoulder = 2.5f });
            pads.Add(new Pad { x = 0f, z = 0f, halfX = 7f, halfZ = 7f, height = SpawnHeight, shoulder = 9f });

            cave = new CaveSite
            {
                valid = true, mouthX = -28f, mouthZ = 4f, outX = 1f, outZ = 0f, floorY = 3.6f,
            };
        }

        // ── 나머지 섬 ───────────────────────────────────────────────────────────

        /// <summary>유형별 모양. 방향과 크기는 섬마다 해시로 다르게 정하고, 가운데는 늘 평지로 남긴다.</summary>
        private void BuildOther(float heightScale)
        {
            float R = radius;
            float back = Hash(1) * 360f;               // 산이 있는 쪽의 방위
            float side = Hash(2) < 0.5f ? -1f : 1f;
            float big = Math.Min(42f, (17f + R * 0.135f) * heightScale * (0.88f + 0.24f * Hash(3)));
            float cape = 0.05f + 0.05f * Hash(4);
            float baseCoast = 0.86f;
            float px, pz, qx, qz;

            switch (form)
            {
                case Form.Peak:
                    SetCoastHarmonic(baseCoast, 0.05f, 0.06f, cape);
                    AddLobe(back, 38f, 0.08f);
                    AddLobe(back + side * 120f, 34f, -0.24f);
                    SetCliff(back, 40f, 14f);
                    cliffTop = 7f + R * 0.03f;
                    Polar(back, R * 0.44f, out px, out pz);
                    AddPeak(px, pz, big * 1.1f, R * 0.46f, 1.25f, 6, 0.2f);
                    Polar(back + side * 52f, R * 0.52f, out qx, out qz);
                    AddPeak(qx, qz, big * 0.5f, R * 0.30f, 1.1f, 4, 0.18f);
                    AddRidge(px, pz, big * 0.8f, qx, qz, big * 0.36f, R * 0.14f);
                    Climb(px, pz, big * 1.1f, R * 0.46f, -side);
                    break;

                case Form.Mesa:
                    SetCoastHarmonic(baseCoast, 0.07f, 0.04f, cape);
                    AddLobe(back + side * 150f, 40f, -0.22f);
                    SetCliff(back, 62f, 14f);
                    cliffTop = big * 0.62f;
                    Polar(back, R * 0.52f, out px, out pz);
                    mesas.Add(new Mesa { x = px, z = pz, radius = R * 0.30f, height = big * 0.74f - SpawnHeight, wall = 5f });
                    Polar(back + side * 38f, R * 0.60f, out qx, out qz);
                    mesas.Add(new Mesa { x = qx, z = qz, radius = R * 0.17f, height = big - SpawnHeight, wall = 4f });
                    Climb(px, pz, big * 0.74f, R * 0.30f + 13f, -side, R * 0.30f - 7f);
                    break;

                case Form.Crescent:
                    SetCoastHarmonic(baseCoast + 0.04f, 0.03f, 0.03f, cape);
                    AddLobe(back + 180f, 34f, -0.66f);
                    AddLobe(back + 180f + side * 62f, 20f, 0.08f);
                    SetCliff(back, 46f, 14f);
                    cliffTop = big * 0.4f;
                    AddArcRidge(back - 95f, back + 95f, R * 0.55f, big * 0.42f, big * 0.92f, R * 0.17f);
                    Polar(back - side * 24f, R * 0.55f, out px, out pz);
                    AddPeak(px, pz, big, R * 0.27f, 1.1f, 5, 0.18f);
                    Climb(px, pz, big, R * 0.30f, side);
                    break;

                case Form.Spine:
                    SetCoastHarmonic(0.76f, 0f, 0.04f, cape);
                    AddLobe(back + 90f, 36f, 0.22f);
                    AddLobe(back - 90f, 36f, 0.22f);
                    AddLobe(back + 180f, 40f, -0.18f);
                    SetCliff(back, 66f, 14f);
                    cliffTop = big * 0.45f;
                    AddSpine(back, side, big);
                    break;

                case Form.Atoll:
                    SetCoastHarmonic(baseCoast + 0.02f, 0.05f, 0.05f, cape * 0.7f);
                    AddLobe(back + side * 28f, 8f, -0.46f);
                    SetCliff(back + 180f, 14f, 8f);
                    cliffTop = 5f;
                    plainHeight = 2.9f;
                    beachWidth = 24f;
                    Polar(back, R * 0.45f, out lagoonX, out lagoonZ);
                    lagoonRadius = R * 0.29f;
                    lagoonDepth = 3.2f;
                    Polar(back + 180f, R * 0.58f, out px, out pz);
                    AddPeak(px, pz, 8.5f, R * 0.22f, 0.9f, 4, 0.2f);
                    break;

                case Form.TwinInlet:
                    SetCoastHarmonic(baseCoast + 0.03f, 0.04f, 0.04f, cape);
                    AddLobe(back, 13f, -0.62f);
                    AddLobe(back + 180f, 38f, -0.20f);
                    SetCliff(back, 58f, 12f);
                    cliffTop = big * 0.4f;
                    Polar(back + side * 42f, R * 0.56f, out px, out pz);
                    AddPeak(px, pz, big, R * 0.36f, 1.15f, 5, 0.2f);
                    Polar(back - side * 46f, R * 0.56f, out qx, out qz);
                    AddPeak(qx, qz, big * 0.58f, R * 0.32f, 1.05f, 4, 0.18f);
                    Climb(px, pz, big, R * 0.38f, side);
                    break;

                default: // Hills
                    SetCoastHarmonic(baseCoast - 0.02f, 0.03f, 0.05f, cape + 0.06f);
                    SetCliff(back, 24f, 10f);
                    AddCliff(back + 145f, 16f, 9f);
                    cliffTop = big * 0.3f;
                    int count = 4 + (int)(R / 45f);
                    for (int i = 0; i < count; i++)
                    {
                        float bearing = back + (i + 0.6f * (Hash(20 + i) - 0.5f)) * 360f / count;
                        float distance = R * (0.46f + 0.18f * Hash(40 + i));
                        float height = i == 0 ? big * 0.72f : big * (0.22f + 0.3f * Hash(60 + i));
                        Polar(bearing, distance, out qx, out qz);
                        AddPeak(qx, qz, height, R * (0.20f + 0.09f * Hash(80 + i)) + height * 0.5f, 0.95f, 3, 0.12f);
                        if (i == 0)
                            Climb(qx, qz, height, R * 0.27f + height * 0.5f, side);
                    }
                    break;
            }

            // 산이 없는 쪽에도 낮은 언덕을 둬 넓은 땅이 한 장으로 보이지 않게 한다.
            if (form != Form.Hills)
            {
                int knolls = 2 + (int)(R / 40f);
                for (int i = 0; i < knolls; i++)
                {
                    float bearing = back + 180f + ((i + 0.5f) / knolls - 0.5f) * 210f + (Hash(160 + i) - 0.5f) * 24f;
                    float height = form == Form.Atoll ? 4.6f + 1.2f * Hash(170 + i) : 6f + (3f + R * 0.03f) * Hash(170 + i);
                    Polar(bearing, R * (0.40f + 0.22f * Hash(180 + i)), out qx, out qz);
                    AddPeak(qx, qz, height, R * 0.10f + 9f + height, 0.9f, 3, 0.15f);
                }
            }

            float spawn = 9f + R * 0.03f;
            pads.Add(new Pad { x = 0f, z = 0f, halfX = spawn, halfZ = spawn, height = SpawnHeight, shoulder = 10f });
        }

        /// <summary>해안을 따라 달리는 능선. 마루가 셋이고 사이마다 안부가 있다.</summary>
        private void AddSpine(float back, float side, float big)
        {
            float R = radius;
            float[] along = { -0.62f, -0.30f, 0.02f, 0.34f, 0.64f };
            float[] crest = { 0.40f, 0.72f, 0.56f, 1.0f, 0.46f };
            Polar(back, R * 0.40f, out float cx, out float cz);
            Polar(back + 90f, side, out float ax, out float az);
            Polar(back, 1f, out float bx, out float bz);
            float lastX = 0f, lastZ = 0f, lastH = 0f;
            for (int i = 0; i < along.Length; i++)
            {
                float bend = (Hash(100 + i) - 0.5f) * R * 0.10f - along[i] * along[i] * R * 0.30f;
                float x = cx + ax * along[i] * R + bx * bend;
                float z = cz + az * along[i] * R + bz * bend;
                float h = big * crest[i];
                if (i > 0)
                    AddRidge(lastX, lastZ, lastH, x, z, h, R * 0.19f);
                AddPeak(x, z, h * 1.04f, R * 0.20f, 1.1f, 4, 0.16f);
                if (i == 3)
                    Climb(x, z, h * 1.04f, R * 0.24f, side);
                lastX = x; lastZ = z; lastH = h;
            }
        }

        /// <summary>방위 a0에서 a1까지 원호를 그리는 능선. 가운데가 높고 양 끝이 낮다.</summary>
        private void AddArcRidge(float a0, float a1, float distance, float endHeight, float midHeight, float width)
        {
            const int Steps = 8;
            float lastX = 0f, lastZ = 0f, lastH = 0f;
            for (int i = 0; i <= Steps; i++)
            {
                float t = (float)i / Steps;
                float swell = MathF.Sin(t * MathF.PI);
                float h = Lerp(endHeight, midHeight, swell) * (0.84f + 0.32f * Hash(120 + i));
                Polar(Lerp(a0, a1, t), distance * (0.93f + 0.14f * Hash(140 + i)), out float x, out float z);
                if (i > 0)
                    AddRidge(lastX, lastZ, lastH, x, z, h, width);
                lastX = x; lastZ = z; lastH = h;
            }
        }

        /// <summary>
        /// 가운데 평지에서 산꼭대기까지 오르는 길. 산을 감아 돌며 기울기를 약 22도로 맞춘다.
        /// 산이 가운데를 향한 면에서 시작하고 turn 방향으로 돈다. 산자락의 빈 쪽은 동굴 자리로 쓴다.
        /// </summary>
        private void Climb(float peakX, float peakZ, float height, float foot, float turn, float end = 1.5f)
        {
            const float Grade = 0.40f;
            float toCenter = MathF.Atan2(-peakZ, -peakX) + turn * 0.35f;
            float distance = MathF.Sqrt(peakX * peakX + peakZ * peakZ);
            float start = Math.Min(foot, distance - 6f);
            float rise = height - SpawnHeight;
            float length = rise / Grade;

            var points = new List<float> { 0f, 0f, SpawnHeight };
            // 반지름을 일정하게 줄이면서 길이가 모자란 만큼 옆으로 돈다. 바다 쪽 절벽에는 닿지 않게 100도에서 되돌아온다.
            const int Steps = 14;
            float angle = 0f, direction = turn;
            float previousRadius = start;
            points.Add(peakX + MathF.Cos(toCenter) * start);
            points.Add(peakZ + MathF.Sin(toCenter) * start);
            points.Add(SpawnHeight + 0.4f);
            for (int i = 1; i <= Steps; i++)
            {
                float t = (float)i / Steps;
                float r = Lerp(start, end, t);
                float inward = previousRadius - r;
                float step = length / Steps;
                float sideways = MathF.Sqrt(Math.Max(0f, step * step - inward * inward));
                angle += direction * sideways / Math.Max(3f, (r + previousRadius) * 0.5f);
                if (MathF.Abs(angle) > 1.6f)
                    direction = angle > 0f ? -1f : 1f;
                points.Add(peakX + MathF.Cos(toCenter + angle) * r);
                points.Add(peakZ + MathF.Sin(toCenter + angle) * r);
                points.Add(Lerp(SpawnHeight + 0.4f, height * 0.985f, t));
                previousRadius = r;
            }
            AddPath(points.ToArray());

            // 동굴 자리: 길이 도는 반대쪽 산자락. 벽 뒤로 방이 들어갈 만큼 산이 높아야 한다.
            if (height < 15f)
                return;
            float mouthAngle = toCenter - turn * 1.0f;
            float ox = MathF.Cos(mouthAngle), oz = MathF.Sin(mouthAngle);
            float reach = Math.Max(foot * 0.66f, end + 10f);
            AddRidge(peakX, peakZ, height * 0.8f, peakX + ox * reach, peakZ + oz * reach, 9.5f, 14f);
            // 건축 격자가 월드 2m 칸이라 굴은 동서나 남북으로 곧게, 가운데선은 짝수 좌표에 둔다.
            bool eastWest = MathF.Abs(ox) >= MathF.Abs(oz);
            cave = new CaveSite
            {
                valid = true,
                mouthX = 2f * MathF.Round((peakX + ox * reach) * 0.5f),
                mouthZ = 2f * MathF.Round((peakZ + oz * reach) * 0.5f),
                outX = eastWest ? MathF.Sign(ox) : 0f, outZ = eastWest ? 0f : MathF.Sign(oz), floorY = 3.8f,
            };
        }

        // ── 높이 ────────────────────────────────────────────────────────────────

        /// <summary>섬 로컬 (x, z)의 높이(m). 0보다 낮으면 바다다.</summary>
        public float Height(float x, float z)
        {
            float r = MathF.Sqrt(x * x + z * z);
            float a = MathF.Atan2(z, x);
            if (a < 0f) a += Tau;
            float f = a / Tau * CoastSamples;
            int i0 = (int)f % CoastSamples;
            int i1 = (i0 + 1) % CoastSamples;
            float w = f - (int)f;
            float inland = (Lerp(coast[i0], coast[i1], w) - r) * Lerp(coastCos[i0], coastCos[i1], w);
            // 잔굽이는 물가에만 준다. 안쪽까지 주면 가운데에서 뻗는 빗살이 땅에 보인다.
            inland += Lerp(coastWobble[i0], coastWobble[i1], w) * MathF.Exp(-MathF.Abs(inland) * 0.07f);
            // 물가에서 멀수록 넓게 편 해안을 쓴다. 해안의 작은 꺾임이 바다 밑과 땅에 빗살로 뻗지 않는다.
            float soft = inland < 0f ? Smooth(4f, 16f, -inland) : Smooth(12f, 34f, inland);
            inland = Lerp(inland, Lerp(coastSoft[i0], coastSoft[i1], w) - r, soft);
            float cliffness = Lerp(Lerp(cliff[i0], cliff[i1], w), Lerp(cliffSoft[i0], cliffSoft[i1], w), inland < 0f ? soft : 0f);

            // 모래 해변: 물가에서 약 7도로 오르다 평지 높이로 눕는다. 물속은 비슷한 기울기로 내려간다.
            float y = inland >= 0f
                ? plainHeight * (1f - MathF.Exp(-inland * 0.125f / plainHeight))
                : Math.Max(-9f, inland * 0.13f);

            if (lagoonDepth > 0f)
            {
                float lx = x - lagoonX, lz = z - lagoonZ;
                float d = MathF.Sqrt(lx * lx + lz * lz) / lagoonRadius + 0.16f * Noise(x * 0.06f, z * 0.06f, 31);
                y = Lerp(y, -lagoonDepth, 1f - Smooth(0.55f, 1.15f, d));
            }

            // 산은 좌표를 조금 휘어 읽는다. 원뿔이나 직선이 그대로 보이지 않게 한다.
            float wx = x + warp * Noise(x * 0.042f, z * 0.042f, 11);
            float wz = z + warp * Noise(x * 0.042f, z * 0.042f, 12);
            float mountain = Mountain(wx, wz);

            float beachFade = Smooth(0f, beachWidth, inland);
            float cliffFade = Smooth(0f, 2.5f, inland);
            y += mountain * Lerp(beachFade, cliffFade, cliffness);

            // 결. 높은 곳일수록 굵게 패고, 평지는 얕게 굽이친다.
            float rocky = Smooth(4f, 13f, y);
            float shore = Smooth(1f, 12f, inland);
            y += (rocky * (1.9f * Ridged(x * 0.066f, z * 0.066f, 13) + 0.75f * Noise(x * 0.17f, z * 0.17f, 14)
                    + 0.28f * Noise(x * 0.39f, z * 0.39f, 15))
                + (1f - rocky) * (rolling * Noise(x * 0.034f, z * 0.034f, 16) + 0.16f * Noise(x * 0.16f, z * 0.16f, 17)))
                * relief * shore;

            if (cliffness > 0f)
                y = Lerp(y, CliffProfile(x, z, y, inland, cliffness), cliffness);

            // 메시 테두리는 반드시 물속이다. 잔굽이가 바깥으로 밀어도 섬이 원 모양으로 잘려 보이지 않는다.
            if (r > radius - 7f)
                y = Math.Min(y, (radius - 3f - r) * 0.4f);

            return Math.Min(MaxLandHeight, Shape(x, z, y));
        }

        /// <summary>바다 절벽. 가장자리까지 높이를 지키다 몇 m 안에서 물속까지 떨어진다. 밑의 수심은 3m다.</summary>
        private float CliffProfile(float x, float z, float y, float inland, float cliffness)
        {
            // 절벽 선을 들쭉날쭉하게. 굵은 홈과 잔 홈이 벽을 세로로 나눈다.
            float edge = inland + 1.5f * Noise(x * 0.10f, z * 0.10f, 18) + 0.6f * Noise(x * 0.31f, z * 0.31f, 19);
            // 벼랑 높이를 해안을 따라 크게 바꿔 담처럼 한 줄로 보이지 않게 한다.
            float shelf = cliffTop * (1f + 0.75f * Noise(x * 0.028f, z * 0.028f, 23)) * (0.35f + 0.65f * cliffness);
            float top = Math.Max(y, shelf * (1f - 0.8f * Smooth(4f, 20f, inland)));
            top += 0.8f * relief * Noise(x * 0.12f, z * 0.12f, 20);
            float width = 2.2f + top * 0.17f;
            if (edge <= 0f)
                return Math.Max(-9f, -3f + edge * 0.35f);
            if (edge >= width)
                return top;
            // 중간에 턱을 하나 둬 벽이 한 장으로 보이지 않게 한다.
            float t = edge / width;
            t += 0.07f * MathF.Sin(t * Tau * 1.5f);
            return Lerp(-3f, top, Clamp01(t));
        }

        /// <summary>봉우리, 능선, 고원의 높이를 부드러운 최댓값으로 합친다.</summary>
        private float Mountain(float x, float z)
        {
            float best = 0f;
            for (int i = 0; i < peaks.Count; i++)
            {
                Peak p = peaks[i];
                float dx = x - p.x, dz = z - p.z;
                float d = MathF.Sqrt(dx * dx + dz * dz);
                float t = d / p.radius;
                if (t >= 1.35f)
                    continue;
                // 골짜기: 방위에 따라 산자락을 안팎으로 민다. 꼭대기에서는 0이다.
                t *= 1f + p.gullyDepth * MathF.Sin(MathF.Atan2(dz, dx) * p.gullies + p.phase + d * 0.05f)
                    * Smooth(0.08f, 0.5f, t);
                if (t < 1f)
                    best = SmoothMax(best, p.height * MathF.Pow(1f - t, p.power));
            }
            for (int i = 0; i < ridges.Count; i++)
            {
                Ridge g = ridges[i];
                float s = SegmentParameter(x, z, g.x0, g.z0, g.x1, g.z1, out float d);
                float t = d / g.width;
                if (t < 1f)
                    best = SmoothMax(best, Lerp(g.h0, g.h1, s) * (1f - t * t * (1.7f - 0.7f * t)));
            }
            for (int i = 0; i < mesas.Count; i++)
            {
                Mesa m = mesas[i];
                float dx = x - m.x, dz = z - m.z;
                float edge = m.radius * (1f + 0.16f * Noise(x * 0.05f, z * 0.05f, 21) + 0.05f * Noise(x * 0.2f, z * 0.2f, 22))
                    - MathF.Sqrt(dx * dx + dz * dz);
                float h = m.height * Smooth(-m.wall, m.wall, edge)
                    + 0.22f * m.height * Smooth(-m.wall * 4f, -m.wall, edge) * (1f - Smooth(-m.wall, m.wall, edge));
                best = SmoothMax(best, h);
            }
            return best;
        }

        /// <summary>길, 여객기 해변, 동굴 앞마당, 평지를 차례로 덮는다. 뒤의 것이 이긴다.</summary>
        private float Shape(float x, float z, float y)
        {
            if (cave.valid)
                y = Forecourt(cave, x, z, y);
            if (caveBack.valid)
                y = Forecourt(caveBack, x, z, y);

            for (int i = 0; i < path.Count; i++)
                y = ApplyPath(path[i], x, z, y);

            for (int i = 0; i < slipways.Count; i++)
            {
                Slipway g = slipways[i];
                float along = x * g.dirX + z * g.dirZ;
                float across = MathF.Abs(-x * g.dirZ + z * g.dirX);
                float w = (1f - Smooth(g.halfWidth, g.halfWidth + g.shoulder, across)) * Smooth(g.from, g.from + 7f, along);
                if (w > 0f)
                    y = Lerp(y, SlipwayHeight(g.shore - along), w);
            }

            for (int i = 0; i < pads.Count; i++)
            {
                Pad p = pads[i];
                float dx = Math.Max(0f, MathF.Abs(x - p.x) - p.halfX);
                float dz = Math.Max(0f, MathF.Abs(z - p.z) - p.halfZ);
                float w = 1f - Smooth(0f, p.shoulder, MathF.Sqrt(dx * dx + dz * dz));
                if (w > 0f)
                    y = Lerp(y, p.height, w);
            }
            return y;
        }

        /// <summary>입구의 앞마당을 파서 뒤로 바위벽이 서게 한다.</summary>
        private float Forecourt(CaveSite site, float x, float z, float y)
        {
            float dx = x - site.mouthX, dz = z - site.mouthZ;
            float along = dx * site.outX + dz * site.outZ;
            float across = MathF.Abs(-dx * site.outZ + dz * site.outX);
            float half = Math.Max(2.8f, cavePlan.width * 0.5f + 0.9f);
            float w = Smooth(-0.6f, 0.9f, along) * (1f - Smooth(12f, 24f, along))
                * (1f - Smooth(half + Math.Max(0f, along) * 0.35f, half + 2.8f + Math.Max(0f, along) * 0.5f, across));
            y = Lerp(y, Math.Min(y, site.floorY), w);
            // 해식 동굴 앞은 깊은 바다라, 굴 바닥에서 이어지는 모래턱을 쌓아 걸어서 드나들게 한다.
            if (cavePlan.kind == CaveKind.Sea && along > -0.6f)
                y = Math.Max(y, site.floorY - 0.45f * Math.Max(0f, along - 3.5f) - 0.7f * Math.Max(0f, across - half));
            return y;
        }

        /// <summary>
        /// 물가까지 inland(m) 남은 비탈길의 높이. 해변 탐색(WorldMapManager.SpawnAirlinerWreck)이
        /// 0.2~1.2m가 처음 나오는 곳을 고르므로 물가 10m 안쪽부터 그 높이가 되게 한다.
        /// </summary>
        private static float SlipwayHeight(float inland)
        {
            if (inland < 0f) return Math.Max(-9f, inland * 0.12f);
            if (inland < 11f) return inland * 0.123f;
            return Math.Min(SpawnHeight, 1.35f + (inland - 11f) * 0.09f);
        }

        /// <summary>길을 비탈에 새긴다. 가운데 폭은 평평하고 양옆은 비탈로 이어진다.</summary>
        private static float ApplyPath(float[] p, float x, float z, float y)
        {
            float best = float.MaxValue, height = 0f;
            for (int i = 0; i + 5 < p.Length; i += 3)
            {
                float s = SegmentParameter(x, z, p[i], p[i + 1], p[i + 3], p[i + 4], out float d);
                if (d >= best)
                    continue;
                best = d;
                height = Lerp(p[i + 2], p[i + 5], s);
            }
            return best >= 4.8f ? y : Lerp(y, height, 1f - Smooth(1.25f, 4.8f, best));
        }

        // ── 비워 둘 땅 (숲 배치) ────────────────────────────────────────────────

        /// <summary>
        /// 나무와 풀숲이 들어서면 안 되는 곳의 가장자리까지 거리(m). 그 안이면 음수다.
        /// 등산로, 해변으로 내려가는 비탈길, 시작 자리와 집터, 동굴 앞마당이 해당한다.
        /// </summary>
        public float OpenDistance(float x, float z)
        {
            float best = float.MaxValue;
            foreach (float[] p in path)
            {
                for (int i = 0; i + 5 < p.Length; i += 3)
                {
                    SegmentParameter(x, z, p[i], p[i + 1], p[i + 3], p[i + 4], out float d);
                    best = Math.Min(best, d - 1.3f);
                }
            }
            foreach (Slipway way in slipways)
            {
                float along = x * way.dirX + z * way.dirZ, across = MathF.Abs(x * way.dirZ - z * way.dirX);
                float beyond = Math.Max(way.from - along, along - (way.shore + 8f));
                best = Math.Min(best, Math.Max(across - way.halfWidth, beyond));
            }
            foreach (Pad pad in pads)
            {
                // 꼭대기의 작은 받침은 나무가 서도 된다.
                if (pad.halfX >= 3f)
                    best = Math.Min(best, Math.Max(MathF.Abs(x - pad.x) - pad.halfX, MathF.Abs(z - pad.z) - pad.halfZ));
            }
            if (cave.valid)
                best = Math.Min(best, ForecourtDistance(cave, x, z));
            if (caveBack.valid)
                best = Math.Min(best, ForecourtDistance(caveBack, x, z));
            return best;
        }

        /// <summary>입구 앞 9m, 폭 8m의 앞마당까지 거리(m). 안이면 음수다.</summary>
        private static float ForecourtDistance(CaveSite site, float x, float z)
        {
            float dx = x - site.mouthX, dz = z - site.mouthZ;
            float ahead = dx * site.outX + dz * site.outZ, across = MathF.Abs(dx * site.outZ - dz * site.outX);
            return Math.Max(across - 4f, Math.Max(-1f - ahead, ahead - 9f));
        }

        // ── 걸어서 닿는 땅 ──────────────────────────────────────────────────────

        /// <summary>닿는 땅 표의 칸 크기(m).</summary>
        public const float ReachCell = 2f;

        /// <summary>이웃 칸으로 걸어 오를 수 있는 높이차(m). 2m에 1.8m = 약 42도로, 캐릭터 한계 45도보다 조금 엄하다.</summary>
        public const float ReachStep = 1.8f;

        private bool[] reach;
        private float[] reachHeights;
        private int reachSize;

        /// <summary>걸어서 닿는지 볼 때 만든 2m 칸 높이표. 한 줄의 칸 수를 size로 돌려준다.</summary>
        public float[] ReachHeights(out int size)
        {
            if (reach == null)
                BuildReach();
            size = reachSize;
            return reachHeights;
        }

        /// <summary>
        /// 동굴 자리를 정하거나 바꾼다. 앞마당과 물가 길이 지면 높이를 바꾸므로 높이표도 새로 만들게 한다.
        /// shelf는 물가를 따라 입구까지 가는 길의 (x, z, 높이) 목록이고, 없으면 null이다.
        /// </summary>
        public void SetCave(IslandCaveSites.Plan plan, CaveSite front, CaveSite back, float[] shelf)
        {
            cavePlan = plan;
            cave = front;
            caveBack = back;
            if (shelf != null)
                AddPath(shelf);
            reach = null;
        }

        /// <summary>2m 높이표를 이어 읽은 높이. Height보다 훨씬 싸고, 완만한 땅에서는 몇 cm 안에서 맞는다.</summary>
        public float TableHeight(float x, float z)
        {
            if (reach == null)
                BuildReach();
            float fx = Math.Max(0f, Math.Min(reachSize - 1.001f, (x + radius) / ReachCell));
            float fz = Math.Max(0f, Math.Min(reachSize - 1.001f, (z + radius) / ReachCell));
            int ix = (int)fx, iz = (int)fz, at = iz * reachSize + ix;
            return Lerp(Lerp(reachHeights[at], reachHeights[at + 1], fx - ix),
                Lerp(reachHeights[at + reachSize], reachHeights[at + reachSize + 1], fx - ix), fz - iz);
        }

        /// <summary>
        /// 시작 자리(섬 가운데)에서 걸어서 닿는 땅인가. 절벽 위 선반이나 외딴 바위 꼭대기에 자원이나 동물을
        /// 놓지 않으려고 쓴다. 표는 처음 물을 때 한 번 만든다.
        /// </summary>
        public bool IsReachable(float x, float z)
        {
            if (reach == null)
                BuildReach();
            int cx = (int)MathF.Round((x + radius) / ReachCell), cz = (int)MathF.Round((z + radius) / ReachCell);
            return cx >= 0 && cz >= 0 && cx < reachSize && cz < reachSize && reach[cz * reachSize + cx];
        }

        /// <summary>동굴 입구, 앞마당, 천장 구멍과 겹치지 않는 자리인가. 앞마당은 입구 앞 8m, 폭 8m다.</summary>
        public bool IsClearOfCave(float x, float z)
        {
            if (openings.Count == 0)
                return true;
            for (int i = 0; i < openings.Count; i++)
            {
                float dx = x - openings[i].x, dz = z - openings[i].z;
                if (dx * dx + dz * dz < openings[i].radius * openings[i].radius)
                    return false;
            }
            return ForecourtDistance(cave, x, z) > 0f && (!caveBack.valid || ForecourtDistance(caveBack, x, z) > 0f);
        }

        /// <summary>평평하게 다진 자리(집터, 섬 가운데, 정상)의 수.</summary>
        public int PadCount { get { return pads.Count; } }

        /// <summary>평평하게 다진 자리의 가운데.</summary>
        public void GetPad(int index, out float x, out float z)
        {
            x = pads[index].x;
            z = pads[index].z;
        }

        /// <summary>좁은 길(산길, 해식 동굴로 가는 물가 길)에서 margin(m) 안쪽인가.</summary>
        public bool IsOnPath(float x, float z, float margin)
        {
            for (int k = 0; k < path.Count; k++)
            {
                float[] p = path[k];
                for (int i = 0; i + 5 < p.Length; i += 3)
                {
                    SegmentParameter(x, z, p[i], p[i + 1], p[i + 3], p[i + 4], out float d);
                    if (d < 1.25f + margin)
                        return true;
                }
            }
            return false;
        }

        /// <summary>산길, 비탈길, 집터, 동굴 앞마당에서 margin(m) 안쪽인가. 바위가 사람 다닐 곳을 막지 않게 하는 데 쓴다.</summary>
        public bool IsOnRoute(float x, float z, float margin)
        {
            if (IsOnPath(x, z, margin))
                return true;
            for (int i = 0; i < slipways.Count; i++)
            {
                float along = x * slipways[i].dirX + z * slipways[i].dirZ;
                float across = MathF.Abs(-x * slipways[i].dirZ + z * slipways[i].dirX);
                if (along > slipways[i].from - margin && across < slipways[i].halfWidth + margin)
                    return true;
            }
            for (int i = 0; i < pads.Count; i++)
            {
                if (MathF.Abs(x - pads[i].x) < pads[i].halfX + margin && MathF.Abs(z - pads[i].z) < pads[i].halfZ + margin)
                    return true;
            }
            return (cave.valid && IsAtMouth(cave, x, z, margin)) || (caveBack.valid && IsAtMouth(caveBack, x, z, margin));
        }

        /// <summary>입구의 안쪽 5m부터 바깥 9m까지인가.</summary>
        private static bool IsAtMouth(CaveSite site, float x, float z, float margin)
        {
            float ox = x - site.mouthX, oz = z - site.mouthZ;
            float outward = ox * site.outX + oz * site.outZ, side = MathF.Abs(-ox * site.outZ + oz * site.outX);
            return outward > -5f && outward < 9f && side < 4f + margin;
        }

        // 바위가 차지한 자리. 풀이 수십만 번 물으므로 8m 칸마다 걸치는 바위만 모아 둔다.
        private const float BoulderCell = 8f;
        private readonly Dictionary<long, List<Opening>> boulderCells = new Dictionary<long, List<Opening>>();

        /// <summary>적어 둔 바위 수.</summary>
        public int BoulderCount { get; private set; }

        /// <summary>바위 자리를 모두 지운다.</summary>
        public void ClearBoulders()
        {
            boulderCells.Clear();
            BoulderCount = 0;
        }

        /// <summary>바위 자리 하나를 적는다. 자원, 동물, 초목이 이 안을 피한다.</summary>
        public void AddBoulder(float x, float z, float size)
        {
            if (size <= 0f)
                return;
            BoulderCount++;
            var spot = new Opening { x = x, z = z, radius = size };
            for (int cz = BoulderIndex(z - size); cz <= BoulderIndex(z + size); cz++)
                for (int cx = BoulderIndex(x - size); cx <= BoulderIndex(x + size); cx++)
                {
                    long key = BoulderKey(cx, cz);
                    if (!boulderCells.TryGetValue(key, out List<Opening> cell))
                        boulderCells[key] = cell = new List<Opening>();
                    cell.Add(spot);
                }
        }

        /// <summary>큰 바위가 놓인 자리인가.</summary>
        public bool IsUnderBoulder(float x, float z)
        {
            if (!boulderCells.TryGetValue(BoulderKey(BoulderIndex(x), BoulderIndex(z)), out List<Opening> cell))
                return false;
            for (int i = 0; i < cell.Count; i++)
            {
                float dx = x - cell[i].x, dz = z - cell[i].z;
                if (dx * dx + dz * dz < cell[i].radius * cell[i].radius)
                    return true;
            }
            return false;
        }

        /// <summary>좌표가 드는 칸 번호.</summary>
        private static int BoulderIndex(float v)
        {
            return (int)MathF.Floor(v / BoulderCell);
        }

        /// <summary>칸 번호 둘을 열쇠 하나로 묶는다.</summary>
        private static long BoulderKey(int cx, int cz)
        {
            return ((long)cx << 32) ^ (uint)cz;
        }

        /// <summary>그 자리의 경사(도).</summary>
        public float SlopeDegrees(float x, float z)
        {
            const float D = 0.8f;
            float dx = Height(x + D, z) - Height(x - D, z), dz = Height(x, z + D) - Height(x, z - D);
            return MathF.Atan(MathF.Sqrt(dx * dx + dz * dz) / (2f * D)) * 180f / MathF.PI;
        }

        /// <summary>가운데 칸에서 번져 나가며 걸어서 갈 수 있는 칸을 표시한다.</summary>
        private void BuildReach()
        {
            reachSize = (int)MathF.Round(radius * 2f / ReachCell) + 1;
            var heights = new float[reachSize * reachSize];
            System.Threading.Tasks.Parallel.For(0, reachSize, iz =>
            {
                for (int ix = 0; ix < reachSize; ix++)
                    heights[iz * reachSize + ix] = Height(ix * ReachCell - radius, iz * ReachCell - radius);
            });

            var found = new bool[heights.Length];
            var queue = new Queue<int>();
            int middle = reachSize / 2 * reachSize + reachSize / 2;
            found[middle] = true;
            queue.Enqueue(middle);
            while (queue.Count > 0)
            {
                int at = queue.Dequeue();
                int ax = at % reachSize, az = at / reachSize;
                for (int k = 0; k < 4; k++)
                {
                    int nx = ax + (k == 0 ? 1 : k == 1 ? -1 : 0), nz = az + (k == 2 ? 1 : k == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= reachSize || nz >= reachSize)
                        continue;
                    int next = nz * reachSize + nx;
                    if (found[next] || heights[next] < -0.6f || Math.Abs(heights[next] - heights[at]) > ReachStep)
                        continue;
                    found[next] = true;
                    queue.Enqueue(next);
                }
            }
            reach = found;
            reachHeights = heights;
        }

        /// <summary>
        /// 지도와 미리보기에 쓰는 해안 윤곽. 0번이 +X축, 반시계 방향 등간격이고 값은 반지름에 대한 비율이다.
        /// 바깥에서 안으로 훑어 처음 만나는 뭍까지의 거리라 실제 지형과 어긋나지 않는다.
        /// </summary>
        public float[] CoastMask(int samples)
        {
            var mask = new float[samples];
            for (int i = 0; i < samples; i++)
            {
                float a = Tau * i / samples;
                float cos = MathF.Cos(a), sin = MathF.Sin(a);
                float r = radius;
                while (r > 2f && Height(cos * r, sin * r) < 0f)
                    r -= 0.5f;
                mask[i] = r / radius;
            }
            return mask;
        }

        // ── 조립 도구 ───────────────────────────────────────────────────────────

        /// <summary>방위(북 0도, 시계 방향)와 거리를 섬 로컬 좌표로 바꾼다.</summary>
        public static void Polar(float bearing, float distance, out float x, out float z)
        {
            float a = bearing * Tau / 360f;
            x = MathF.Sin(a) * distance;
            z = MathF.Cos(a) * distance;
        }

        /// <summary>해안 표본 i의 방위(도).</summary>
        private static float BearingOf(int i)
        {
            return 90f - i * 360f / CoastSamples;
        }

        /// <summary>방위별 해안 거리 표를 부드럽게 이어 채운다. 잔굽이는 wobble(m)만큼 더한다.</summary>
        private void SetCoastByBearing(float[] table, float wobble)
        {
            int n = table.Length / 2;
            for (int i = 0; i < CoastSamples; i++)
            {
                float b = Wrap360(BearingOf(i));
                int k = n - 1;
                for (int j = 0; j < n; j++)
                {
                    if (table[j * 2] <= b)
                        k = j;
                }
                float b0 = table[k * 2], b1 = k + 1 < n ? table[(k + 1) * 2] : table[0] + 360f;
                float t = (b - b0) / (b1 - b0);
                // 캣멀롬: 표의 점을 정확히 지나면서 꺾이지 않는다.
                float v0 = table[((k + n - 1) % n) * 2 + 1], v1 = table[k * 2 + 1];
                float v2 = table[((k + 1) % n) * 2 + 1], v3 = table[((k + 2) % n) * 2 + 1];
                float d = 0.5f * ((2f * v1) + (v2 - v0) * t + (2f * v0 - 5f * v1 + 4f * v2 - v3) * t * t
                    + (3f * v1 - v0 - 3f * v2 + v3) * t * t * t);
                coast[i] = Math.Min(radius - 3f, d);
                coastWobble[i] = wobble * CoastNoise(i);
            }
        }

        /// <summary>둥근 해안에 큰 굽이와 작은 곶을 얹는다. 값은 반지름에 대한 비율이다.</summary>
        private void SetCoastHarmonic(float baseCoast, float h2, float h3, float capes)
        {
            float p2 = Hash(5) * Tau, p3 = Hash(6) * Tau;
            for (int i = 0; i < CoastSamples; i++)
            {
                float a = Tau * i / CoastSamples;
                float c = baseCoast + h2 * MathF.Cos(2f * a + p2) + h3 * MathF.Cos(3f * a + p3)
                    + capes * 0.5f * CoastNoise(i);
                coast[i] = Math.Min(radius - 4f, c * radius);
                coastWobble[i] = capes * 0.6f * radius * CoastNoise(i);
            }
        }

        /// <summary>한 방위의 해안을 밀거나(+, 곶) 당긴다(-, 만). amount는 반지름에 대한 비율이다.</summary>
        private void AddLobe(float bearing, float halfWidth, float amount)
        {
            for (int i = 0; i < CoastSamples; i++)
            {
                float t = MathF.Abs(DeltaAngle(BearingOf(i), bearing)) / halfWidth;
                float w = MathF.Exp(-t * t * 1.4f);
                coast[i] = Math.Max(radius * 0.18f, Math.Min(radius - 4f, coast[i] + amount * radius * w));
            }
        }

        /// <summary>해안 굽이의 잡음(-1~1). 원 둘레를 따라 이어져 이음매가 없다.</summary>
        private float CoastNoise(int i)
        {
            float a = Tau * i / CoastSamples;
            float cx = MathF.Cos(a), cz = MathF.Sin(a);
            return 0.62f * Noise(cx * 1.9f + 7f, cz * 1.9f, 3) + 0.38f * Noise(cx * 5.3f, cz * 5.3f + 3f, 4);
        }

        /// <summary>절벽 해안 구간을 새로 정한다. 나머지는 모두 모래 해변이다.</summary>
        private void SetCliff(float bearing, float halfWidth, float feather)
        {
            Array.Clear(cliff, 0, cliff.Length);
            AddCliff(bearing, halfWidth, feather);
        }

        /// <summary>절벽 해안 구간을 더한다.</summary>
        private void AddCliff(float bearing, float halfWidth, float feather)
        {
            for (int i = 0; i < CoastSamples; i++)
            {
                float d = MathF.Abs(DeltaAngle(BearingOf(i), bearing));
                cliff[i] = Math.Max(cliff[i], 1f - Smooth(halfWidth, halfWidth + feather, d));
            }
        }

        /// <summary>봉우리를 더한다. power가 클수록 꼭대기가 뾰족하고 자락이 완만하다.</summary>
        private void AddPeak(float x, float z, float height, float radius, float power, int gullies, float depth)
        {
            peaks.Add(new Peak
            {
                x = x, z = z, height = height - SpawnHeight, radius = radius, power = power,
                gullies = gullies, gullyDepth = depth, phase = Hash(200 + peaks.Count) * Tau,
            });
        }

        /// <summary>두 점을 잇는 능선을 더한다. h0, h1은 해수면 기준 마루 높이다.</summary>
        private void AddRidge(float x0, float z0, float h0, float x1, float z1, float h1, float width)
        {
            ridges.Add(new Ridge
            {
                x0 = x0, z0 = z0, h0 = h0 - SpawnHeight, x1 = x1, z1 = z1, h1 = h1 - SpawnHeight, width = width,
            });
        }

        /// <summary>해변으로 내려가는 비탈길을 더한다. shore는 물가까지의 거리다.</summary>
        private void AddSlipway(float bearing, float from, float shore, float halfWidth, float shoulder)
        {
            Polar(bearing, 1f, out float dx, out float dz);
            slipways.Add(new Slipway
            {
                dirX = dx, dirZ = dz, from = from, shore = shore, halfWidth = halfWidth, shoulder = shoulder,
            });
        }

        /// <summary>길을 더한다. (x, z, 높이)를 차례로 넣는다.</summary>
        private void AddPath(params float[] points)
        {
            path.Add(points);
        }

        // ── 수학 ────────────────────────────────────────────────────────────────

        /// <summary>a에서 b까지의 부호 있는 각도 차(-180~180).</summary>
        private static float DeltaAngle(float a, float b)
        {
            return Wrap360(a - b + 180f) - 180f;
        }

        /// <summary>각도를 0~360으로 접는다.</summary>
        private static float Wrap360(float a)
        {
            return a - MathF.Floor(a / 360f) * 360f;
        }

        /// <summary>점에서 선분까지의 거리와 선분 위 위치(0~1).</summary>
        private static float SegmentParameter(float x, float z, float x0, float z0, float x1, float z1, out float distance)
        {
            float dx = x1 - x0, dz = z1 - z0;
            float s = Clamp01(((x - x0) * dx + (z - z0) * dz) / Math.Max(1e-6f, dx * dx + dz * dz));
            float ex = x - x0 - s * dx, ez = z - z0 - s * dz;
            distance = MathF.Sqrt(ex * ex + ez * ez);
            return s;
        }

        /// <summary>모서리가 둥근 최댓값. 산과 능선이 만나는 자리에 날이 서지 않는다.</summary>
        private static float SmoothMax(float a, float b)
        {
            const float K = 2.4f;
            float h = Math.Max(0f, K - MathF.Abs(a - b)) / K;
            float blend = Math.Min(a, b);
            return Math.Max(a, b) + (blend > 0f ? h * h * K * 0.25f * Math.Min(1f, blend) : 0f);
        }

        private static float Clamp01(float v) { return v < 0f ? 0f : v > 1f ? 1f : v; }

        private static float Lerp(float a, float b, float t) { return a + (b - a) * t; }

        /// <summary>a에서 0, b에서 1인 스무스스텝.</summary>
        private static float Smooth(float a, float b, float v)
        {
            float t = Clamp01((v - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        /// <summary>날카로운 마루를 만드는 잡음(대략 -1~1). 마루가 위로 간다.</summary>
        private float Ridged(float x, float z, uint salt)
        {
            float a = 1f - 2f * MathF.Abs(Noise(x, z, salt));
            float b = 1f - 2f * MathF.Abs(Noise(x * 2.1f + 5.3f, z * 2.1f, salt + 50));
            return 0.68f * a + 0.32f * b;
        }

        /// <summary>경사 잡음(대략 -1~1). 섬 시드가 섞여 섬마다 다르다.</summary>
        private float Noise(float x, float z, uint salt)
        {
            int xi = (int)MathF.Floor(x), zi = (int)MathF.Floor(z);
            float fx = x - xi, fz = z - zi;
            float u = fx * fx * fx * (fx * (fx * 6f - 15f) + 10f);
            float v = fz * fz * fz * (fz * (fz * 6f - 15f) + 10f);
            uint k = seed ^ (salt * 0x9E3779B1u);
            float a = Lerp(Gradient(xi, zi, k, fx, fz), Gradient(xi + 1, zi, k, fx - 1f, fz), u);
            float b = Lerp(Gradient(xi, zi + 1, k, fx, fz - 1f), Gradient(xi + 1, zi + 1, k, fx - 1f, fz - 1f), u);
            return Lerp(a, b, v) * 1.5f;
        }

        /// <summary>격자점의 기울기와 거리의 내적. 기울기는 여덟 방향이다.</summary>
        private static float Gradient(int xi, int zi, uint key, float dx, float dz)
        {
            uint h;
            unchecked { h = Mix((uint)xi * 73856093u ^ (uint)zi * 19349663u ^ key); }
            switch (h & 7u)
            {
                case 0: return dx;
                case 1: return -dx;
                case 2: return dz;
                case 3: return -dz;
                case 4: return 0.7071f * (dx + dz);
                case 5: return 0.7071f * (dx - dz);
                case 6: return 0.7071f * (dz - dx);
                default: return -0.7071f * (dx + dz);
            }
        }

        /// <summary>이 섬의 salt번 해시값(0~1).</summary>
        private float Hash(int salt)
        {
            unchecked { return (Mix(seed ^ (uint)salt * 0xC2B2AE35u) & 0xFFFFFFu) / (float)0x1000000u; }
        }

        /// <summary>정수 하나를 섞는다.</summary>
        private static uint Mix(uint h)
        {
            unchecked
            {
                h ^= h >> 16;
                h *= 0x7FEB352Du;
                h ^= h >> 15;
                h *= 0x846CA68Bu;
                h ^= h >> 16;
                return h;
            }
        }
    }
}
