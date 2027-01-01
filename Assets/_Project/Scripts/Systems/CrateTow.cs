using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>궤짝을 끌 때의 계산. 오브젝트를 모르므로 따로 시험할 수 있다.</summary>
    public static class CrateTow
    {
        /// <summary>끈의 길이(m). 이보다 멀어지면 궤짝이 끌려온다.</summary>
        public const float RopeLength = 2.0f;

        /// <summary>걸린 채 이만큼 멀어지면 끈을 놓친다(m).</summary>
        public const float SlipDistance = 4.5f;

        /// <summary>끈이 팽팽하면 궤짝이 이번에 옮겨질 거리(수평). 느슨하면 0이다.</summary>
        public static Vector3 Pull(Vector3 crate, Vector3 hand)
        {
            Vector3 to = new Vector3(hand.x - crate.x, 0f, hand.z - crate.z);
            float slack = to.magnitude - RopeLength;
            return slack > 0f ? to.normalized * slack : Vector3.zero;
        }

        /// <summary>끌 때의 걸음 배율. 빈 궤짝은 0.8, 짐이 무거울수록 느려져 0.45까지 준다.</summary>
        public static float SpeedFactor(float cargoUnits, bool afloat)
        {
            float heavy = Mathf.Clamp01(cargoUnits / 10f);
            float factor = Mathf.Lerp(0.8f, 0.45f, heavy);
            return afloat ? Mathf.Lerp(factor, 1f, 0.5f) : factor;      // 물에 뜨면 가볍다
        }

        /// <summary>두 끝이 distance만큼 떨어졌을 때 끈 가운데가 처지는 깊이(m). 팽팽해도 조금은 처진다.</summary>
        public static float Sag(float distance)
        {
            float slack = Mathf.Max(0f, RopeLength - distance);
            return Mathf.Max(0.14f, Mathf.Sqrt(0.375f * distance * slack));     // 길이가 정해진 얕은 포물선의 깊이
        }

        /// <summary>물에 잠기는 깊이(m). 짐이 많으면 더 잠긴다.</summary>
        public static float Draft(float cargoUnits) => Mathf.Lerp(0.16f, 0.42f, Mathf.Clamp01(cargoUnits / 10f));
    }
}
