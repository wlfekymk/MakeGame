using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>상어가 배를 들이받는 습격의 수치와 계산. 오브젝트를 모르므로 따로 시험할 수 있다.</summary>
    public static class SharkRamRules
    {
        public const float OrbitRadius = 12f;
        public const float OrbitSpeed = 5f;
        public const float ApproachSpeed = 8f;
        public const float ChargeSpeed = 9f;
        public const float WindupSeconds = 1.2f;
        public const float ChargeSeconds = 3f;       // 이 안에 못 맞히면 빗나간 것이다
        public const float DiveSeconds = 2f;
        public const float MinDepth = 10f;           // 이보다 얕은 바다에는 오지 않는다

        /// <summary>첫 습격까지 먼바다를 항해하는 시간(초). roll은 0~1.</summary>
        public static float FirstDelay(float roll) => Mathf.Lerp(120f, 200f, roll);

        /// <summary>다음 습격까지의 항해 시간(초).</summary>
        public static float NextDelay(float roll) => Mathf.Lerp(330f, 510f, roll);

        /// <summary>한 번 습격에서 들이받는 횟수.</summary>
        public static int Rams(float roll) => roll < 0.6f ? 2 : 3;

        /// <summary>들이받기 전에 둘레를 도는 시간(초). 처음에는 알아챌 수 있게 더 길다.</summary>
        public static float OrbitSeconds(bool first, float roll) => (first ? 7f : 4f) + roll * 2.5f;

        /// <summary>들이받는 세기(RaftSailing.Jolt). 작은 배가 이것만으로 뒤집히지는 않는다.</summary>
        public static float Strength(float roll) => Mathf.Lerp(0.75f, 1f, roll);

        /// <summary>배에서 상어까지의 벡터로, 둘레를 도는 방향을 구한다. 멀면 다가오고 가까우면 벌어진다.</summary>
        public static Vector3 OrbitHeading(Vector3 fromRaft, float side)
        {
            Vector3 outward = new Vector3(fromRaft.x, 0f, fromRaft.z);
            float distance = outward.magnitude;
            outward = distance > 0.01f ? outward / distance : Vector3.forward;
            Vector3 along = new Vector3(outward.z, 0f, -outward.x) * side;
            return (along - outward * Mathf.Clamp((distance - OrbitRadius) / 4f, -1f, 1f)).normalized;
        }
    }
}
