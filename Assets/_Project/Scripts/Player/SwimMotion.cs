using UnityEngine;

namespace MakeGame.Player
{
    /// <summary>
    /// 헤엄칠지 걸을지, 떠 있을지 잠수할지와 그때의 속도를 정하는 계산. 상태를 갖지 않는다(상태는 PlayerController가 든다).
    ///
    /// 예전에는 발이 수면 아래로 내려가는 순간 헤엄으로 바뀌고 부력이 발을 다시 수면까지 올렸다. 그래서
    /// 눈높이가 수면 위 1.6m에 머물러 물 위를 걷는 것처럼 보였다. 지금은 가슴이 잠겨야 헤엄치고,
    /// 떠 있을 때는 눈(발 위 1.6m)만 수면 위 0.4m쯤에 남는다.
    ///
    /// "잠긴 깊이"는 수면 높이에서 발 높이를 뺀 값(m)이다. 물 밖이면 음수다.
    /// </summary>
    public static class SwimMotion
    {
        /// <summary>가만히 떠 있을 때 발이 수면 아래로 내려가는 깊이(m).</summary>
        public const float FloatDepth = 1.2f;

        /// <summary>걷다가 이만큼 잠기면 헤엄친다(m).</summary>
        private const float EnterDepth = 1.1f;

        /// <summary>발이 바닥에 닿고 이보다 얕아지면 다시 걷는다(m). EnterDepth와의 차이가 경계에서 떠는 것을 막는다.</summary>
        private const float LeaveDepth = 0.9f;

        /// <summary>발이 닿지 않아도 이보다 얕으면 물 밖으로 본다(m). 뗏목이나 바위에 올라선 경우다.</summary>
        private const float OutDepth = 0.2f;

        /// <summary>수면에 떠 있을 때 파도를 따라 오르내리는 최고 속도(m/s).</summary>
        private const float FollowSpeed = 2.5f;

        /// <summary>이보다 깊이 잠수해 있으면 턱에 올라서지 않는다(m).</summary>
        private const float ClimbDepth = 1.8f;

        private const float FollowGain = 16f;

        /// <summary>수면에서 앞으로 가며 이만큼 내려다보면 잠수한다(도).</summary>
        private const float DiveLookAngle = 40f;

        /// <summary>잠수 중에는 이만큼만 내려다봐도 계속 내려가려는 것으로 본다(도).</summary>
        private const float KeepDivingLookAngle = 10f;

        /// <summary>잠수를 마치고 수면에 뜬 것으로 보는 깊이(m). 눈이 막 물 밖으로 나온 높이다.</summary>
        private const float SurfaceDepth = 1.5f;

        /// <summary>이보다 깊으면 입력이 없어도 잠수 중으로 본다(m).</summary>
        private const float DeepDepth = 2.4f;

        /// <summary>이보다 얕은 곳에서 가만히 있으면 저절로 떠오른다(m). 더 깊으면 그 깊이에 머문다.</summary>
        private const float DriftUpDepth = 3f;

        /// <summary>물속 속도가 바라는 속도를 따라가는 빠르기(초당). 작을수록 오래 미끄러진다.</summary>
        private const float WaterGrip = 4f;

        /// <summary>이보다 빠르게 떨어져 물에 들어가면 그대로 잠긴다(m/s).</summary>
        public const float PlungeSpeed = 7f;

        /// <summary>물에 떨어질 때 남는 속도의 비율.</summary>
        public const float PlungeKeep = 0.4f;

        /// <summary>이번 프레임에 헤엄치는가. 직전 상태, 잠긴 깊이, 발이 바닥에 닿았는지로 정한다.</summary>
        public static bool NextSwimming(bool wasSwimming, float submersion, bool grounded)
        {
            if (!wasSwimming)
                return submersion >= EnterDepth;
            return submersion >= (grounded ? LeaveDepth : OutDepth);
        }

        /// <summary>
        /// 헤엄치는 동안 이번 프레임에 잠수 중인가. 수면에서는 잠수 키를 누르거나 크게 내려다보며 앞으로 가면
        /// 잠수하고, 눈이 물 밖으로 나오면 다시 수면에 뜬다.
        /// </summary>
        /// <param name="wasDiving">직전 프레임에 잠수 중이었는가.</param>
        /// <param name="submersion">잠긴 깊이(m).</param>
        /// <param name="vertical">위로 1, 아래로 -1, 없으면 0.</param>
        /// <param name="forward">앞으로 가는 입력(0~1).</param>
        /// <param name="lookDown">내려다보는 각도(도). 올려다보면 음수다.</param>
        /// <param name="verticalSpeed">지금의 수직 속도(m/s).</param>
        public static bool NextDiving(bool wasDiving, float submersion, float vertical, float forward,
            float lookDown, float verticalSpeed)
        {
            float angle = wasDiving ? KeepDivingLookAngle : DiveLookAngle;
            if (vertical < 0f || (vertical == 0f && forward > 0.1f && lookDown > angle))
                return true;
            if (wasDiving)
                return submersion > SurfaceDepth || verticalSpeed < -0.5f;
            return submersion > DeepDepth;
        }

        /// <summary>잠수 중에 바라는 속도(m/s). 나아가는 방향(길이 0~1)에 위아래 키의 속도를 더하되 빠르기를 넘지 않는다.</summary>
        public static Vector3 Stroke(Vector3 direction, float swimSpeed, float verticalSpeed)
        {
            return Vector3.ClampMagnitude(direction * swimSpeed + Vector3.up * verticalSpeed, swimSpeed);
        }

        /// <summary>
        /// 바닥에 닿은 채 아래로 가려 할 때, 아래쪽을 버리고 같은 빠르기로 바닥을 따라가게 한다.
        /// 땅을 보며 물가로 나올 때 바닥에 눌려 느려지는 것을 막는다. 위로 가는 것은 그대로 둔다.
        /// </summary>
        public static Vector3 AlongFloor(Vector3 stroke)
        {
            return stroke.y < 0f ? new Vector3(stroke.x, 0f, stroke.z).normalized * stroke.magnitude : stroke;
        }

        /// <summary>
        /// 부딪힌 뒤의 속도(m/s). 수평은 실제로 움직인 방향을 살려 벽을 따라 미끄러지되 원래 빠르기를 넘지 않는다.
        /// 낮은 턱을 넘으면 실제 속도에 넘은 높이가 섞여 크게 튀므로, 위아래는 원래보다 커지거나 뒤집히지 않게 한다.
        /// </summary>
        /// <param name="wanted">움직이려던 속도.</param>
        /// <param name="actual">실제로 움직인 속도.</param>
        public static Vector3 AfterHit(Vector3 wanted, Vector3 actual)
        {
            Vector3 flat = Vector3.ClampMagnitude(new Vector3(actual.x, 0f, actual.z), new Vector2(wanted.x, wanted.z).magnitude);
            return new Vector3(flat.x, Shorter(wanted.y, actual.y), flat.z);
        }

        /// <summary>부호가 같으면 크기가 작은 쪽, 다르면 0.</summary>
        private static float Shorter(float a, float b)
        {
            if (a * b <= 0f)
                return 0f;
            return Mathf.Abs(a) < Mathf.Abs(b) ? a : b;
        }

        /// <summary>
        /// 잠수 중의 다음 속도(m/s). 바라는 속도로 부드럽게 바뀌어, 손을 놓아도 조금 미끄러지다 멈춘다.
        /// 가만히 있으면 수면 가까이에서는 떠오르고, 깊은 곳에서는 그 깊이에 머문다.
        /// </summary>
        public static Vector3 DiveVelocity(Vector3 velocity, Vector3 stroke, float submersion, float buoyancy, float deltaTime)
        {
            if (stroke == Vector3.zero && submersion < DriftUpDepth)
                stroke = Vector3.up * buoyancy;
            return Vector3.Lerp(velocity, stroke, 1f - Mathf.Exp(-WaterGrip * deltaTime));
        }

        /// <summary>
        /// 수면에 떠 있을 때의 수직 속도(m/s). 떠 있는 깊이보다 위로는 올라가지 않는다.
        /// </summary>
        /// <param name="submersion">잠긴 깊이(m).</param>
        /// <param name="input">위로 1, 아래로 -1, 없으면 0.</param>
        /// <param name="buoyancy">깊은 곳에서 저절로 떠오르는 속도(m/s).</param>
        /// <param name="swimSpeed">위아래로 헤엄치는 속도(m/s).</param>
        /// <param name="bob">떠 있는 깊이에 더하는 출렁임(m). 양수면 더 잠긴다.</param>
        public static float VerticalSpeed(float submersion, float input, float buoyancy, float swimSpeed, float bob)
        {
            if (input < 0f)
                return input * swimSpeed;

            float tooDeep = submersion - (FloatDepth + bob);
            float follow = Mathf.Clamp(tooDeep * FollowGain, -FollowSpeed, FollowSpeed);

            // 수면 가까이에서는 파도를 바로 따라가고, 깊은 곳에서는 부력이나 헤엄치는 속도로 올라온다.
            float rise = input > 0f ? input * swimSpeed : buoyancy;
            float limit = Mathf.Lerp(FollowSpeed, rise, tooDeep - 0.3f);
            return Mathf.Min(follow, limit);
        }

        /// <summary>
        /// 갑판이나 바위에 올라설 수 있을 만큼 수면 가까이 있는가. 잠수 중에 동굴 벽이나 바위에 닿았을 때
        /// 그 꼭대기로 끌려 올라가지 않게 한다.
        /// </summary>
        public static bool CanClimbOut(float submersion)
        {
            return submersion <= ClimbDepth;
        }

        /// <summary>얕은 물을 걸을 때 걸음 속도에 곱하는 값. 발목까지는 그대로고 가슴까지 잠기면 0.55다.</summary>
        public static float WadeSpeedFactor(float submersion)
        {
            return Mathf.Lerp(1f, 0.55f, Mathf.InverseLerp(0.2f, EnterDepth, submersion));
        }
    }
}
