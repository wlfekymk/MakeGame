using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 불시착 오프닝의 장면표. "몇 초에 비행기와 카메라가 어디 있는가"만 계산하는 순수 함수 모음이다.
    /// 씬도 시간도 읽지 않으므로 같은 입력이면 항상 같은 화면이 나오고, Unity 밖에서도 구도를 미리 그려 볼 수 있다.
    ///
    /// 좌표계는 **잔해 기준**이다. 원점 = 잔해의 수평 위치(높이는 해수면), +Z = 기수 방향(바다에서 섬 안쪽),
    /// +X = 오른쪽. 실제 월드로 옮기는 일은 OpeningSequence가 한다.
    /// 비행기 위치는 동체 중심축 기준이며(airliner_intact_a.obj의 원점), 마지막 자리는 잔해의 동체와 겹친다.
    /// </summary>
    public static class OpeningShots
    {
        /// <summary>한 순간의 카메라.</summary>
        public struct View
        {
            public Vector3 position;
            public Quaternion rotation;
            public float fov;
        }

        /// <summary>한 순간의 비행기.</summary>
        public struct Pose
        {
            public Vector3 position;
            public Quaternion rotation;
        }

        // ── 시간표(초). 앞 네 장면이 추락, 그다음 암전, 마지막이 해변에서 깨어나는 장면이다 ──────────
        public const float ChaseEnd = 7.2f;
        public const float FlyByEnd = ChaseEnd + 3f;
        public const float TouchdownEnd = FlyByEnd + 2.8f;
        /// <summary>해변에 처박히는 순간. 화면이 바로 검어진다.</summary>
        public const float CrashTime = TouchdownEnd + 2.35f;
        /// <summary>눈을 뜨기 시작하는 순간.</summary>
        public const float WakeStart = CrashTime + 1.85f;
        public const float WakeSeconds = 8.6f;
        public const float TotalSeconds = WakeStart + WakeSeconds;

        /// <summary>벼락이 왼쪽 엔진을 때려 터지는 순간. 그 앞은 태풍 속에서 버티는 장면이다.</summary>
        public const float ExplosionTime = 3.6f;
        /// <summary>배가 물에 닿는 순간(세 번째 장면 안).</summary>
        public const float TouchdownTime = FlyByEnd + 1.6f;

        // ── 비행 경로 상수 ─────────────────────────────────────────────────────────────
        private const float TouchdownZ = -150f;
        private const float AirSpeed = 68f;
        private const float WaterSpeed = 60f;
        private const float FinalSpeed = 20f;
        /// <summary>물에 닿은 뒤 해변에 멈출 때까지 걸리는 시간. 두 속도의 평균으로 거리를 나눈 값이다.</summary>
        public static float SlideSeconds(Vector3 rest) => (rest.z - TouchdownZ) * 2f / (WaterSpeed + FinalSpeed);

        /// <summary>
        /// 장면 시각을 비행 시각으로 바꾼다(비행 시각 0 = 배가 물에 닿는 순간). 장면이 바뀔 때마다 몇 초씩
        /// 건너뛰어 길이를 줄인다. 뒤의 두 장면은 이어진 시간이다.
        /// </summary>
        public static float FlightTime(float t, Vector3 rest)
        {
            if (t < ChaseEnd)
                return -15.1f + t;
            if (t < FlyByEnd)
                return -5.2f + (t - ChaseEnd);
            if (t < TouchdownEnd)
                return t - TouchdownTime;
            // 마지막 장면은 충돌 순간이 정확히 CrashTime에 오도록 뒤에서부터 맞춘다.
            return SlideSeconds(rest) - (CrashTime - t);
        }

        /// <summary>추락하는 비행기의 자세. rest = 잔해 동체 중심(마지막 자리).</summary>
        public static Pose PlaneAt(float flight, Vector3 rest)
        {
            float x = rest.x;
            float z, y, pitch;
            if (flight < 0f)
            {
                float a = -flight;
                z = TouchdownZ - AirSpeed * a;
                y = 2.3f + 3.0f * a + 0.55f * a * a;
                float slope = Mathf.Atan2(3.0f + 1.1f * a, AirSpeed) * Mathf.Rad2Deg;
                // 양수 = 기수가 아래로. 물에 닿기 직전에는 기수를 든다.
                pitch = slope * 0.75f - 7f * Smooth(1f - a / 5f);
                x += Mathf.Sin(a * 0.55f) * 0.9f * a * 0.5f;
                Vector3 toss = Buffet(flight);
                x += toss.x;
                y += toss.y;
                pitch -= toss.y * 1.3f; // 들려 올라갈 때 기수도 들린다
            }
            else
            {
                float slide = SlideSeconds(rest);
                float s = Mathf.Clamp(flight, 0f, slide);
                z = TouchdownZ + WaterSpeed * s - (WaterSpeed - FinalSpeed) * s * s / (2f * slide);
                // 물을 두 번 튀긴 뒤 모래 위로 올라탄다.
                float bounce = Mathf.Abs(Mathf.Sin(s * 2.6f)) * 1.3f * Mathf.Exp(-s * 1.1f);
                y = Mathf.Lerp(1.55f + bounce, rest.y, Smooth((z - (rest.z - 34f)) / 34f));
                pitch = -4f * Mathf.Exp(-s * 1.6f) + 3.2f * Mathf.Sin(s * 3.1f) * Mathf.Exp(-s * 0.7f);
            }

            float roll = Curve(flight, RollKeys);
            float yaw = Curve(flight, YawKeys);
            return new Pose
            {
                position = new Vector3(x, y, z),
                rotation = Quaternion.Euler(pitch, yaw, roll),
            };
        }

        /// <summary>돌풍에 떠밀리는 거리(m). 수면이 가까워지면 잦아들어 착수 자리는 바뀌지 않는다.</summary>
        private static Vector3 Buffet(float flight)
        {
            float a = -flight;
            if (a <= 2f)
                return new Vector3(0f, 0f, 0f);
            float amount = Smooth((a - 2f) / 5f);
            return new Vector3(
                (Mathf.Sin(a * 1.9f + 0.6f) + 0.5f * Mathf.Sin(a * 4.3f)) * 1.5f * amount,
                (Mathf.Sin(a * 2.6f) + 0.6f * Mathf.Sin(a * 5.1f + 1.1f)) * 1.7f * amount, 0f);
        }

        // (비행 시각, 값) 쌍. 양수 롤 = 왼쪽 날개가 내려간다(Unity의 z 회전).
        private static readonly Vector2[] RollKeys =
        {
            // 태풍에 이리저리 채이다가(-11.5까지) 벼락을 맞고 왼쪽으로 크게 기운다.
            new Vector2(-15.1f, -5f), new Vector2(-14.3f, 11f), new Vector2(-13.5f, -13f), new Vector2(-12.7f, 15f),
            new Vector2(-12.0f, -8f), new Vector2(-11.5f, 2f), new Vector2(-10.6f, 27f), new Vector2(-9.2f, 11f),
            new Vector2(-7.8f, 19f), new Vector2(-5.2f, 13f), new Vector2(-3.6f, -7f), new Vector2(-1.8f, 8f),
            new Vector2(0f, 4f), new Vector2(0.7f, -4f), new Vector2(1.6f, 7f), new Vector2(3.0f, 5f), new Vector2(3.7f, 1f),
        };

        private static readonly Vector2[] YawKeys =
        {
            new Vector2(-15.1f, 2f), new Vector2(-13.9f, -4f), new Vector2(-12.6f, 5f), new Vector2(-11.5f, 0f), new Vector2(-10.5f, -6f), new Vector2(-7.8f, -2f),
            new Vector2(-3.6f, 3f), new Vector2(0f, -1f), new Vector2(1.4f, -5f), new Vector2(3.7f, 0f),
        };

        /// <summary>해변 카메라가 서는 자리(비행기의 마지막 자리 기준). 기수 끝보다 3m 앞, 옆으로 비켜 선다.</summary>
        public const float ShoreCameraX = 7.6f;
        public const float ShoreCameraZ = 24f;

        /// <summary>추락 장면의 카메라. shoreGroundY = 해변 카메라가 설 자리의 지면 높이.</summary>
        public static View CrashView(float t, Vector3 rest, float shoreGroundY)
        {
            Pose plane = PlaneAt(FlightTime(t, rest), rest);
            View v;
            Vector3 target;
            if (t < ChaseEnd)
            {
                // 1) 뒤 왼쪽 아래에서 따라간다(위에서 보면 날개가 엔진을 가린다). 터지는 엔진이 화면 가운데에 온다.
                float k = Smooth(t / ChaseEnd);
                Vector3 offset = Vector3.Lerp(new Vector3(-31f, -2f, -25f), new Vector3(-21f, -3f, -33f), k);
                // 카메라는 돌풍을 따라가지 않는다. 그래야 비행기가 화면 안에서 채이는 것이 보인다.
                Vector3 steady = plane.position - Buffet(FlightTime(t, rest)) * 0.75f;
                v.position = steady + offset;
                target = steady + new Vector3(-1f, -0.5f, 5f);
                v.fov = Mathf.Lerp(48f, 42f, k);
            }
            else if (t < FlyByEnd)
            {
                // 2) 수면 가까이에 서서 머리 위로 지나가는 비행기를 올려다본다.
                float k = (t - ChaseEnd) / (FlyByEnd - ChaseEnd);
                v.position = new Vector3(rest.x + 19f, 2.6f, TouchdownZ - AirSpeed * 3.55f);
                target = plane.position;
                v.fov = Mathf.Lerp(58f, 36f, Smooth((k - 0.55f) / 0.45f));
            }
            else if (t < TouchdownEnd)
            {
                // 3) 뒤에서 쫓아가며 섬과 첫 물기둥을 함께 본다.
                float k = (t - FlyByEnd) / (TouchdownEnd - FlyByEnd);
                Vector3 offset = Vector3.Lerp(new Vector3(17f, 10f, -46f), new Vector3(12f, 6.5f, -37f), Smooth(k));
                v.position = new Vector3(rest.x, plane.position.y * 0.6f, plane.position.z) + offset;
                target = plane.position + new Vector3(0f, 0.5f, 16f);
                v.fov = Mathf.Lerp(52f, 58f, k);
            }
            else
            {
                // 4) 해변 둔덕 위에서 미끄러져 오는 비행기를 정면으로 맞는다. 부딪치기 직전에 화면이 끊긴다.
                float k = Mathf.Clamp01((t - TouchdownEnd) / (CrashTime - TouchdownEnd));
                v.position = new Vector3(rest.x + ShoreCameraX, shoreGroundY + Mathf.Lerp(4.2f, 2.9f, k), rest.z + ShoreCameraZ);
                target = plane.position + new Vector3(1.5f, -0.4f, 14f * k);
                v.fov = Mathf.Lerp(32f, 62f, Smooth(k));
            }

            v.rotation = Quaternion.LookRotation(target - v.position, Vector3.up) * Shake(t, ShakeAmount(t));
            return v;
        }

        /// <summary>화면 흔들림 세기(도). 폭발과 물에 닿을 때 크게 치고 천천히 가라앉는다.</summary>
        public static float ShakeAmount(float t)
        {
            float shake = t < ChaseEnd ? 0.45f : 0.25f; // 태풍 속이라 처음부터 흔들린다
            if (t >= ExplosionTime)
                shake += 0.25f + 1.9f * Mathf.Exp(-(t - ExplosionTime) * 2.2f);
            if (t >= TouchdownTime)
                shake += 0.35f + 2.4f * Mathf.Exp(-(t - TouchdownTime) * 1.8f);
            if (t >= TouchdownEnd)
                shake += 1.3f * Mathf.Clamp01((t - TouchdownEnd) / (CrashTime - TouchdownEnd));
            return shake;
        }

        /// <summary>주기가 서로 어긋난 사인파 흔들림. 난수를 쓰지 않아 게임의 난수 흐름을 건드리지 않는다.</summary>
        private static Quaternion Shake(float t, float degrees)
        {
            float a = Mathf.Sin(t * 31.7f) * 0.6f + Mathf.Sin(t * 53.3f + 1.3f) * 0.4f;
            float b = Mathf.Sin(t * 27.1f + 2.1f) * 0.6f + Mathf.Sin(t * 61.9f + 0.4f) * 0.4f;
            float c = Mathf.Sin(t * 19.3f + 4.2f);
            return Quaternion.Euler(a * degrees, b * degrees, c * degrees * 0.7f);
        }

        // ── 태풍 ──────────────────────────────────────────────────────────────────
        public const int FunnelCount = 350;
        /// <summary>앞쪽 이만큼은 줄기가 아니라 밑동에서 이는 흰 물보라다.</summary>
        public const int FunnelSpray = 90;
        private const float FunnelHeight = 330f;

        /// <summary>
        /// 추격 장면에서 비행기 앞 오른쪽에 서 있는 용오름의 밑동(비행기의 수평 위치 기준). 벼락을 맞을 때까지
        /// 점점 가까워져 비행기가 빨려드는 것처럼 보인다.
        /// </summary>
        public static Vector3 FunnelOffset(float t)
        {
            return Vector3.Lerp(new Vector3(215f, 0f, 270f), new Vector3(120f, 0f, 175f), Smooth(t / (ExplosionTime + 1f)));
        }

        /// <summary>
        /// 용오름을 이루는 구름 덩어리 하나의 자리(밑동 기준)와 크기. 위로 갈수록 넓어지고, 아래일수록 빨리 돈다.
        /// 결과의 w는 진하기(0~1)로, 바닥과 꼭대기에서 옅어져 끝이 잘려 보이지 않는다.
        /// </summary>
        public static void FunnelPuff(int index, float t, out Vector3 position, out float size, out float alpha)
        {
            if (index < FunnelSpray)
            {
                // 물에 닿은 자리에서 바깥으로 퍼지며 솟았다가 사라지는 물보라.
                float life = Fraction(index * 0.61803f + t * 0.55f);
                float turn = index * 2.60258f + t * 1.9f;
                float reach = 12f + (22f + 26f * Fraction(index * 0.7548777f)) * life;
                position = new Vector3(Mathf.Cos(turn) * reach, 3f + 24f * life * (1.5f - life) * Fraction(index * 0.5698403f + 0.2f),
                    Mathf.Sin(turn) * reach);
                size = 12f + 20f * life;
                alpha = Smooth(life / 0.15f) * Smooth((1f - life) / 0.7f);
                return;
            }
            // 덩어리마다 크기와 자리를 흩뜨린다. 고르면 아래쪽이 고리를 쌓은 것처럼 보인다.
            float rough = Fraction(index * 0.7548777f);
            float seed = index * 0.61803f;
            float up = seed - Mathf.Floor(seed) + t * 0.045f;
            up -= Mathf.Floor(up);
            float radius = 9f + 26f * up + 105f * up * up * up + 9f * Mathf.Sin(index * 2.4f) * up;
            radius *= 0.55f + 0.75f * Fraction(index * 0.5698403f);
            // 높이(황금비)와 무관한 배수여야 한다. 같은 비율을 쓰면 원통이 아니라 뱀처럼 한 줄로 감긴다.
            float angle = index * 2.60258f + t * (2.6f - 1.5f * up);
            // 줄기가 곧은 기둥이 아니라 휘청이는 곡선이 되게 한다.
            float bendX = Mathf.Sin(up * 2.0f + t * 0.4f) * 14f * up;
            float bendZ = Mathf.Sin(up * 1.6f + 1.4f + t * 0.3f) * 10f * up;
            position = new Vector3(Mathf.Cos(angle) * radius + bendX, up * FunnelHeight, Mathf.Sin(angle) * radius + bendZ);
            size = 16f + 22f * up + 46f * up * up + 14f * Smooth(1f - up / 0.08f);
            size *= 0.6f + 0.95f * rough;
            alpha = Smooth(up / 0.05f) * Smooth((1f - up) / 0.55f);
        }

        private static float Fraction(float value) => value - Mathf.Floor(value);

        // ── 타이틀 배경: 섬을 멀리 두고 크게 도는 비행 ─────────────────────────────────────
        private const float OrbitRadius = 430f;
        private const float OrbitSpeed = 58f;

        /// <summary>타이틀에서 비행기 자세. center = 섬 중심(잔해 기준 좌표).</summary>
        public static Pose TitlePlane(float t, Vector3 center)
        {
            float a = t * OrbitSpeed / OrbitRadius;
            return new Pose
            {
                position = new Vector3(center.x + Mathf.Sin(a) * OrbitRadius,
                    96f + Mathf.Sin(t * 0.23f) * 3f, center.z - Mathf.Cos(a) * OrbitRadius),
                // 왼쪽으로 돈다(위에서 보아 반시계). 롤은 안쪽으로 살짝 기운다.
                rotation = Quaternion.Euler(-1.5f + Mathf.Sin(t * 0.31f) * 0.6f, 90f - a * Mathf.Rad2Deg,
                    9f + Mathf.Sin(t * 0.41f) * 1.4f),
            };
        }

        /// <summary>
        /// 타이틀 카메라. 메뉴 버튼이 화면 오른쪽 30%에 놓이므로 비행기가 왼쪽 가운데에 오게 잡는다.
        /// 바깥쪽에서 안쪽을 보므로 비행기 너머로 섬이 함께 보인다.
        /// </summary>
        public static View TitleView(float t, Vector3 center)
        {
            Pose plane = TitlePlane(t, center);
            float heading = plane.rotation.eulerAngles.y;
            float around = heading + 114f + Mathf.Sin(t * 0.11f) * 20f;
            Vector3 away = Quaternion.Euler(0f, around, 0f) * Vector3.forward;
            View v;
            v.position = plane.position + away * 50f + Vector3.up * (7f + Mathf.Sin(t * 0.17f) * 4f);
            Quaternion look = Quaternion.LookRotation(plane.position - v.position, Vector3.up);
            v.rotation = look * Quaternion.Euler(-2f, 9f, 0f) * Shake(t * 0.25f, 0.10f);
            v.fov = 50f;
            return v;
        }

        // ── 해변에서 깨어나기 ─────────────────────────────────────────────────────────
        /// <summary>
        /// 쓰러진 자리에서 눈을 떠 잔해를 보고, 일어나 게임 시작 시선으로 돌아선다.
        /// t = 깨어나기 시작한 뒤의 초. 끝 값은 게임의 첫 카메라(눈높이, 시작 방향, 수평)와 정확히 같다.
        /// </summary>
        public static View WakeView(float t, Vector3 feet, float eyeHeight, float wreckYaw, float startYaw, float gameFov)
        {
            float height = Curve(t, new[]
            {
                new Vector2(0f, 0.32f), new Vector2(2.7f, 0.36f), new Vector2(3.9f, 0.85f), new Vector2(4.4f, 0.80f),
                new Vector2(5.9f, eyeHeight), new Vector2(WakeSeconds, eyeHeight),
            });
            float pitch = Curve(t, WakePitchKeys);
            float roll = Curve(t, WakeRollKeys);
            float turn = Mathf.DeltaAngle(wreckYaw, startYaw);
            float yaw = wreckYaw + Curve(t, WakeYawKeys)
                + turn * Smooth((t - 5.7f) / (WakeSeconds - 5.7f - 0.15f));
            float settle = Mathf.Clamp01((WakeSeconds - 0.3f - t) / 2f);
            pitch += Mathf.Sin(t * 1.9f) * 0.8f * settle;
            roll += Mathf.Sin(t * 1.3f + 0.7f) * 1.2f * settle;
            return new View
            {
                position = feet + new Vector3(0f, height, 0f),
                rotation = Quaternion.Euler(pitch, yaw, roll),
                fov = Mathf.Lerp(gameFov - 10f, gameFov, Smooth(t / 5f)),
            };
        }

        private static readonly Vector2[] WakePitchKeys =
        {
            new Vector2(0f, -30f), new Vector2(1.4f, -24f), new Vector2(2.7f, -5f), new Vector2(3.9f, 9f),
            new Vector2(5.4f, -4f), new Vector2(7.0f, 2f), new Vector2(WakeSeconds - 0.2f, 0f),
        };

        private static readonly Vector2[] WakeRollKeys =
        {
            new Vector2(0f, 58f), new Vector2(1.6f, 50f), new Vector2(3.0f, 26f), new Vector2(4.2f, 9f),
            new Vector2(5.0f, -4f), new Vector2(6.2f, 0f),
        };

        private static readonly Vector2[] WakeYawKeys =
        {
            new Vector2(0f, -24f), new Vector2(1.6f, -16f), new Vector2(3.0f, 0f), new Vector2(5.6f, 3f), new Vector2(7.4f, 0f),
        };

        /// <summary>눈꺼풀이 열린 정도(0 = 감음, 1 = 뜸). 두 번 깜빡인 뒤 완전히 뜬다.</summary>
        public static float EyeOpen(float t)
        {
            return Curve(t, EyeKeys);
        }

        private static readonly Vector2[] EyeKeys =
        {
            new Vector2(0f, 0f), new Vector2(0.7f, 0.30f), new Vector2(1.15f, 0.04f), new Vector2(1.9f, 0.62f),
            new Vector2(2.2f, 0.12f), new Vector2(3.1f, 1f),
        };

        /// <summary>0~1로 자른 뒤 양 끝이 부드러운 값으로 바꾼다.</summary>
        public static float Smooth(float k)
        {
            k = Mathf.Clamp01(k);
            return k * k * (3f - 2f * k);
        }

        /// <summary>(시각, 값) 표를 부드럽게 잇는다. 표 밖에서는 끝 값을 그대로 쓴다.</summary>
        private static float Curve(float t, Vector2[] keys)
        {
            if (t <= keys[0].x)
                return keys[0].y;
            for (int i = 1; i < keys.Length; i++)
            {
                if (t <= keys[i].x)
                    return Mathf.Lerp(keys[i - 1].y, keys[i].y,
                        Smooth((t - keys[i - 1].x) / (keys[i].x - keys[i - 1].x)));
            }
            return keys[keys.Length - 1].y;
        }
    }
}
