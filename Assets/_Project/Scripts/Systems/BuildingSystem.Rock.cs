using UnityEngine;

namespace MakeGame.Systems
{
    // 큰 바위가 솟은 칸에는 짓지 못하게 한다. 낮은 바위는 LooseRocks가 치우므로 막지 않는다.
    public partial class BuildingSystem
    {
        private const float RockClearBottom = 0.1f; // 바닥 윗면에서 이만큼은 묻힌 것으로 본다
        private const float RockClearFloor = 2.3f;  // 바닥 위로 비어 있어야 하는 높이. 한 층(2.5m)보다 조금 낮다
        private const float RockClearRoof = 0.8f;   // 지붕이 차지하는 높이

        private static readonly Collider[] rockOverlap = new Collider[64];
        private static readonly RaycastHit[] rockHits = new RaycastHit[32];

        /// <summary>
        /// 그 칸의 topY 위에 치울 수 없는 큰 바위가 솟아 있는가. 동굴 안은 보지 않는다. 입구를 두른 바위 때문에
        /// 문을 달지 못하면 동굴 집을 완성할 수 없다.
        /// </summary>
        private static bool IsRockInCell(BuildSpace space, int cellX, int cellZ, float topY, float height)
        {
            if (space != BuildSpace.Ground)
                return false;
            var foot = new Vector3(CellCenterCoord(cellX), topY, CellCenterCoord(cellZ));
            if (CaveVolume.TryGetFloor(foot, out float _))
                return false;

            const float Half = CellSize * 0.5f * 0.98f;
            float middle = (RockClearBottom + height) * 0.5f;
            int count = Physics.OverlapBoxNonAlloc(foot + Vector3.up * middle, new Vector3(Half, middle - RockClearBottom, Half),
                rockOverlap, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                found |= IsTallRock(rockOverlap[i]);
                rockOverlap[i] = null;
            }
            return found || IsInsideRock(foot + Vector3.up * middle);
        }

        /// <summary>
        /// 큰 바위 속에 통째로 들어간 자리인가. 볼록하지 않은 바위는 겉면만 검사되어 위의 상자로는 알 수 없다.
        /// 위에서는 닿는데 그 자리에서 올려다보면 닿지 않으면 속이다(아치 아래는 올려다봐도 닿는다).
        /// </summary>
        private static bool IsInsideRock(Vector3 point)
        {
            const float Reach = 12f;
            int count = Physics.RaycastNonAlloc(point + Vector3.up * Reach, Vector3.down, rockHits, Reach, ~0,
                QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider rock = rockHits[i].collider;
                if (IsTallRock(rock) && !rock.Raycast(new Ray(point, Vector3.up), out _, Reach))
                    return true;
            }
            return false;
        }

        private static bool IsTallRock(Collider collider)
        {
            if (collider == null)
                return false;
            string name = collider.name;
            return (name.StartsWith("Deco_Rock") || name.StartsWith("Deco_Stone") || name.StartsWith("Deco_Crag")
                || name.StartsWith("CliffB_")) && !LooseRocks.Contains(collider.gameObject);
        }
    }
}
