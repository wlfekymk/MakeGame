using System.Collections.Generic;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 동굴 안에 집 짓기. 새 부품 없이 지금 있는 바닥, 벽, 문, 가구를 동굴 바닥 위에 놓게 하고,
    /// 동굴의 바위벽과 천장이 벽과 지붕을 대신하게 한다. 동굴의 자리는 CaveVolume이, 막힌 공간인지는
    /// CaveEnclosure가 판정하며, 이 파일은 격자 표에서 벽과 지붕을 찾아 답한다.
    /// </summary>
    public partial class BuildingSystem : ICaveBuildQuery
    {
        private readonly Dictionary<long, bool> caveHomeCache = new Dictionary<long, bool>();
        private int caveHomeStructureVersion = -1;
        private int caveHomeCaveVersion = -1;

        /// <summary>같은 바닥에 선 벽으로 보는 높이 차(m). 층 높이의 절반보다 조금 크다.</summary>
        private const float SameFloorTolerance = 1.3f;

        /// <summary>
        /// 이 자리가 문과 벽으로 막은 동굴 집 안인지. 결과는 칸마다 저장해 두고 조각이나 동굴이
        /// 바뀔 때만 다시 계산한다(매 프레임 불려도 된다).
        /// </summary>
        private bool IsInsideCaveHome(Vector3 worldPos)
        {
            if (wallByKey.Count == 0)
                return false; // 문이 하나도 없으면 동굴 집일 수 없다

            CaveVolume cave = CaveVolume.At(worldPos);
            if (cave == null)
                return false;

            if (caveHomeStructureVersion != structureVersion || caveHomeCaveVersion != CaveVolume.Version)
            {
                caveHomeCache.Clear();
                caveHomeStructureVersion = structureVersion;
                caveHomeCaveVersion = CaveVolume.Version;
            }

            // 동굴의 바닥 넓이는 겹치지 않으므로 칸 번호만으로 구분된다.
            long key = PieceKey(BuildSpace.Ground, 0, CellIndexOf(worldPos.x), CellIndexOf(worldPos.z), 0, NonWallAxis);
            if (caveHomeCache.TryGetValue(key, out bool cached))
                return cached;

            // 서 있는 사람의 기준점은 바닥보다 높다. 벽의 층을 찾으려면 바닥 높이가 필요하다.
            Vector3 onFloor = worldPos;
            if (CaveVolume.TryGetFloor(worldPos, out float floorY))
                onFloor.y = floorY;

            bool closed = CaveEnclosure.IsClosed(cave, onFloor, this);
            caveHomeCache[key] = closed;
            return closed;
        }

        /// <summary>칸의 한쪽 면에, 이 바닥 높이에서 시작하는 벽류가 있는지 찾는다.</summary>
        CaveWallKind ICaveBuildQuery.WallOnSide(int cellX, int cellZ, int side, float floorY)
        {
            GetEdgeOfCell(cellX, cellZ, side, out int ex, out int ez, out int axis);
            int middle = LevelOf(floorY);

            // 동굴 바닥은 층 높이의 배수가 아니라서 층 번호가 하나 어긋날 수 있다.
            for (int level = middle - 1; level <= middle + 1; level++)
            {
                if (!wallByKey.TryGetValue(PieceKey(BuildSpace.Ground, ex, ez, level, axis), out PlacedPiece wall))
                    continue;
                if (Mathf.Abs(wall.position.y - floorY) > SameFloorTolerance)
                    continue;

                return wall.type == BuildPieceType.Doorway ? CaveWallKind.Door : CaveWallKind.Wall;
            }
            return CaveWallKind.None;
        }

        /// <summary>칸의 머리 위를 지붕이나 위층 바닥이 덮고 있는지(천장이 뚫린 동굴에서만 묻는다).</summary>
        bool ICaveBuildQuery.HasCeilingOver(int cellX, int cellZ, float floorY)
        {
            int middle = LevelOf(floorY);
            for (int level = middle; level <= middle + 2; level++)
            {
                long key = PieceKey(BuildSpace.Ground, cellX, cellZ, level, NonWallAxis);
                if (roofByKey.TryGetValue(key, out PlacedPiece roof) && roof.position.y > floorY + SameFloorTolerance)
                    return true;
                if (floorByKey.TryGetValue(key, out PlacedPiece upper) && upper.position.y > floorY + SameFloorTolerance)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 동굴 안 칸의 바닥 높이를 잰다. 칸이 바위벽에 걸쳐도 동굴 안에 든 모서리만 재므로 벽 끝까지
        /// 바닥을 깔 수 있다(널의 끝은 바위 속에 묻힌다). 칸의 가운데가 동굴 밖이면 false다.
        /// </summary>
        private static bool TryGetCaveCellGround(int cellX, int cellZ, float aroundY, out float maxGround, out float minGround)
        {
            var center = new Vector3(CellCenterCoord(cellX), aroundY, CellCenterCoord(cellZ));
            if (!CaveVolume.TryGetFloor(center, out maxGround))
            {
                minGround = maxGround;
                return false;
            }

            minGround = maxGround;
            const float Half = CellSize * 0.5f * 0.9f;
            for (int i = 0; i < 4; i++)
            {
                var corner = new Vector3(
                    center.x + ((i & 1) == 0 ? -Half : Half), aroundY, center.z + ((i & 2) == 0 ? -Half : Half));
                if (!CaveVolume.TryGetFloor(corner, out float groundY))
                    continue;

                maxGround = Mathf.Max(maxGround, groundY);
                minGround = Mathf.Min(minGround, groundY);
            }
            return true;
        }
    }
}
