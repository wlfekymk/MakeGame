using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 섬의 밑그림을 다른 스레드에서 미리 계산한다. 지형 모양, 동굴 자리와 벽, 바위 자리는 유니티 오브젝트 없이
    /// (월드 시드, 섬 번호)만으로 나오는 계산이라, 섬을 하나씩 만드는 동안 뒤의 섬들을 함께 계산해 둘 수 있다.
    /// 섬을 만드는 순서와 결과는 그대로이고 기다리는 시간만 줄어든다.
    /// </summary>
    public partial class WorldMapManager
    {
        /// <summary>섬 하나의 밑그림. cave와 walls는 동굴이 없는 섬이면 null이다.</summary>
        private sealed class IslandDraft
        {
            public IslandSize size;
            public IslandTerrainShape shape;
            public CaveShape cave;
            public IslandCaves.Walls walls;
            public List<CragLayout.Crag> crags;
        }

        private readonly Dictionary<int, Task<IslandDraft>> drafts = new Dictionary<int, Task<IslandDraft>>();

        /// <summary>모든 섬의 밑그림을 계산하기 시작한다. 섬 크기를 미리 아는 실측 배치에서만 한다.</summary>
        private void PrepareIslands()
        {
            // 지난 월드의 풀을 아직 심는 중이면 그 지형을 읽고 있다. 장면을 다시 열어도 지형은 남는다.
            GrassFieldSystem.StopPlanting();
            // 같은 시드로 다시 만들면 지형을 이어 쓰므로, 앞의 계산이 남아 있으면 끝난 뒤에 시작한다.
            foreach (Task<IslandDraft> old in drafts.Values)
            {
                try { old.Wait(); }
                catch (System.AggregateException) { } // 그 월드를 만들 때 이미 알렸거나 쓰지 않은 계산이다
            }
            drafts.Clear();
            if (islandPlaceholderPrefab != null || !IsMaldivesLayoutActive())
                return;

            for (int i = 0; i < MaldivesLayout.Islands.Length; i++)
            {
                System.Func<IslandDraft> draw = Drawer(i, i == 0 ? IslandSize.Small : MaldivesLayout.Islands[i].size);
                drafts[i] = Task.Run(draw);
            }
        }

        /// <summary>섬 하나의 밑그림을 받는다. 아직 계산 중이면 기다리고, 맡겨 둔 것이 없으면 바로 계산한다.</summary>
        private IslandDraft TakeDraft(int islandId, IslandSize size)
        {
            IslandDraft draft = null;
            if (drafts.TryGetValue(islandId, out Task<IslandDraft> task))
            {
                drafts.Remove(islandId);
                draft = task.GetAwaiter().GetResult();
            }
            if (draft == null || draft.size != size)
                draft = Drawer(islandId, size)();
            IslandTerrainForms.Adopt(islandId, draft.shape);
            return draft;
        }

        /// <summary>밑그림을 그리는 함수. 다른 스레드에서 부르므로 유니티 오브젝트와 이 매니저의 상태를 읽지 않는다.</summary>
        private System.Func<IslandDraft> Drawer(int islandId, IslandSize size)
        {
            System.Func<IslandTerrainShape> makeShape = IslandTerrainForms.Maker(worldSeed, islandId, size);
            float radius = GetSizeScale(size), spacing = GroundSpacing(size, islandId == 0);
            return () =>
            {
                var draft = new IslandDraft { size = size, shape = makeShape() };
                draft.cave = IslandCaves.Plan(draft.shape, islandId);
                draft.crags = PlanCrags(draft.shape, draft.cave, islandId);
                if (draft.cave != null)
                {
                    var grid = IslandGroundGrid.Create(radius, spacing);
                    draft.walls = IslandCaves.Prepare(draft.cave, grid, grid.BuildVertices(draft.shape));
                }
                return draft;
            };
        }
    }
}
