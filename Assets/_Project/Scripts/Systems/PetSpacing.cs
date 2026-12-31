using System.Collections.Generic;

namespace MakeGame.Systems
{
    /// <summary>
    /// 애완동물끼리 겹치지 않게 벌리는 계산. 몸이 서로를 밀지 않으므로(조준용 트리거뿐이다) 스스로 비켜서야 한다.
    /// Unity 물체를 만지지 않는 계산만 둔다. 거리는 몸 가운데 사이의 수평 거리(m)다.
    /// </summary>
    public static class PetSpacing
    {
        /// <summary>이보다 가까우면 비켜서기 시작한다. 사슴과 멧돼지의 몸길이에 맞췄다.</summary>
        public const float TooClose = 1.3f;
        /// <summary>이만큼 벌어지면 멈춘다. 시작 거리보다 넉넉해야 경계에서 떨지 않는다.</summary>
        public const float Enough = 1.7f;

        /// <summary>
        /// others에서 멀어지는 쪽(길이 0~1쯤). within 안에 아무도 없으면 false다.
        /// 똑같은 자리에 있으면 order마다 다른 쪽으로 흩어진다.
        /// </summary>
        public static bool Away(float x, float z, int order, IReadOnlyList<(float x, float z)> others, float within,
            out float awayX, out float awayZ)
        {
            awayX = awayZ = 0f;
            bool crowded = false;
            for (int i = 0; i < others.Count; i++)
            {
                float dx = x - others[i].x;
                float dz = z - others[i].z;
                float distance = (float)System.Math.Sqrt(dx * dx + dz * dz);
                if (distance >= within)
                    continue;
                crowded = true;
                if (distance < 0.05f)
                    continue;    // 방향을 알 수 없다. 아래의 흩어지는 방향이 정한다
                float weight = (1f - distance / within) / distance;
                awayX += dx * weight;
                awayZ += dz * weight;
            }
            if (!crowded)
                return false;
            // 겹쳤거나 양쪽에 끼어 힘이 비기면 마리마다 다른 쪽을 고른다(황금각).
            if (awayX * awayX + awayZ * awayZ < 0.0025f)
            {
                double angle = order * 2.39996;
                awayX = (float)System.Math.Sin(angle);
                awayZ = (float)System.Math.Cos(angle);
            }
            return true;
        }
    }
}
