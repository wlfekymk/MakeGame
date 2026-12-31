using System.Collections.Generic;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>격자 칸의 한쪽 면에 서 있는 벽류의 종류.</summary>
    public enum CaveWallKind
    {
        None,
        Wall,
        Door,
    }

    /// <summary>동굴 실내 판정이 건축 시스템에 묻는 것 두 가지.</summary>
    public interface ICaveBuildQuery
    {
        /// <summary>격자 칸의 한쪽 면에 선 벽류(창문은 벽으로 친다). side 0 = -Z, 1 = +Z, 2 = -X, 3 = +X.</summary>
        CaveWallKind WallOnSide(int cellX, int cellZ, int side, float floorY);

        /// <summary>격자 칸 위를 지붕이나 위층 바닥이 덮고 있는지.</summary>
        bool HasCeilingOver(int cellX, int cellZ, float floorY);
    }

    /// <summary>
    /// 동굴이 집으로 닫혀 있는지 판정한다. 바위벽과 천장이 벽과 지붕을 대신한다.
    ///
    /// 서 있는 칸에서 동굴 바닥을 따라 퍼져 나가다가 입구 밖에 닿으면 집이 아니다. 즉 입구나 그 안쪽 통로를
    /// 벽류로 가로막아야 하고, 둘러싼 벽류 중에 **직접 지은 문이 하나 이상** 있어야 한다
    /// (들어가기만 해도 집 목표가 끝나지 않게 하는 조건이다).
    /// 천장이 뚫린 자리에 닿으면 그 칸에 지붕이 있어야 한다.
    /// </summary>
    public static class CaveEnclosure
    {
        private const float CellSize = BuildPieceCatalog.CellSize;

        /// <summary>한 번에 훑는 칸 수의 한도(24x24칸 = 48m). 넘으면 집이 아닌 것으로 본다.</summary>
        private const int MaxCells = 576;

        /// <summary>입구선에서 바깥으로 이만큼 나간 자리를 바깥으로 본다(m). 입구선에 세운 벽이 인정되게 한다.</summary>
        private const float OpeningOutset = 0.3f;

        private static readonly List<Vector2Int> queue = new List<Vector2Int>();
        private static readonly HashSet<Vector2Int> visited = new HashSet<Vector2Int>();
        private static readonly HashSet<Vector2Int> leaks = new HashSet<Vector2Int>();

        /// <summary>worldPos가 cave 안의 닫힌 공간인지. 결과를 저장하지 않으므로 캐시는 부르는 쪽이 한다.</summary>
        public static bool IsClosed(CaveVolume cave, Vector3 worldPos, ICaveBuildQuery build)
        {
            // 입구가 하나도 적히지 않은 동굴은 값이 빠진 것이다. 짓지도 않고 집이 되지 않게 한다.
            if (cave == null || cave.openings.Count == 0 || !cave.ContainsHorizontally(worldPos))
                return false;

            CollectOpeningCells(cave);

            queue.Clear();
            visited.Clear();
            Visit(new Vector2Int(CellOf(worldPos.x), CellOf(worldPos.z)));

            bool hasDoor = false;
            for (int head = 0; head < queue.Count; head++)
            {
                if (queue.Count > MaxCells)
                    return false;

                Vector2Int cell = queue[head];
                if (leaks.Contains(cell))
                    return false;

                Vector3 center = PointIn(cell, 0f, 0f, worldPos.y);
                if (cave.IsOpenSkyAt(center) && !build.HasCeilingOver(cell.x, cell.y, worldPos.y))
                    return false;

                for (int side = 0; side < 4; side++)
                {
                    CaveWallKind wall = build.WallOnSide(cell.x, cell.y, side, worldPos.y);
                    if (wall != CaveWallKind.None)
                    {
                        hasDoor |= wall == CaveWallKind.Door;
                        continue;
                    }

                    var next = new Vector2Int(
                        cell.x + (side == 2 ? -1 : side == 3 ? 1 : 0),
                        cell.y + (side == 0 ? -1 : side == 1 ? 1 : 0));

                    // 동굴에 걸치지 않는 칸은 바위다. 바위가 벽 노릇을 한다.
                    if (!visited.Contains(next) && (leaks.Contains(next) || TouchesCave(cave, next, worldPos.y)))
                        Visit(next);
                }
            }
            return hasDoor;
        }

        /// <summary>입구 바로 바깥의 칸을 모은다. 여기까지 퍼져 나오면 뚫린 것이다.</summary>
        private static void CollectOpeningCells(CaveVolume cave)
        {
            leaks.Clear();
            for (int i = 0; i < cave.openings.Count; i++)
            {
                Vector3 middle = cave.OpeningPosition(i);
                float angle = cave.OpeningYaw(i) * Mathf.Deg2Rad;
                float outX = Mathf.Sin(angle);
                float outZ = Mathf.Cos(angle);
                float half = Mathf.Max(0f, cave.openings[i].width * 0.5f - 0.1f);
                int steps = Mathf.Max(1, Mathf.CeilToInt(half * 2f / (CellSize * 0.25f)));

                for (int s = 0; s <= steps; s++)
                {
                    float along = -half + half * 2f * s / steps;
                    leaks.Add(new Vector2Int(
                        CellOf(middle.x + outX * OpeningOutset + outZ * along),
                        CellOf(middle.z + outZ * OpeningOutset - outX * along)));
                }
            }
        }

        /// <summary>칸을 훑을 목록에 넣는다.</summary>
        private static void Visit(Vector2Int cell)
        {
            visited.Add(cell);
            queue.Add(cell);
        }

        /// <summary>칸의 아홉 점 중 하나라도 동굴 안인지. 돌아간 좁은 통로도 끊기지 않게 넉넉히 본다.</summary>
        private static bool TouchesCave(CaveVolume cave, Vector2Int cell, float y)
        {
            const float Edge = 0.95f;
            for (int ix = -1; ix <= 1; ix++)
            {
                for (int iz = -1; iz <= 1; iz++)
                {
                    if (cave.ContainsHorizontally(PointIn(cell, ix * Edge, iz * Edge, y)))
                        return true;
                }
            }
            return false;
        }

        /// <summary>칸 안의 한 점(dx, dz는 가운데에서 -1~1).</summary>
        private static Vector3 PointIn(Vector2Int cell, float dx, float dz, float y)
        {
            const float Half = CellSize * 0.5f;
            return new Vector3((cell.x + 0.5f) * CellSize + dx * Half, y, (cell.y + 0.5f) * CellSize + dz * Half);
        }

        /// <summary>좌표가 든 칸 번호(BuildingSystem.CellIndexOf와 같은 식).</summary>
        private static int CellOf(float coordinate)
        {
            return Mathf.FloorToInt(coordinate / CellSize);
        }
    }
}
