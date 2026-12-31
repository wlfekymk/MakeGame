using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 먼 섬의 풀을 언제 심을지 정한다. 풀은 300m 안에서만 그리는데 이웃 섬은 1km 넘게 떨어져 있다. 섬 50개의 풀을
    /// 시작할 때 한꺼번에 심으면 불러오기의 3분의 1을 차지하므로, 카메라가 다가갈 때 다른 스레드에서 심는다.
    /// </summary>
    public static partial class GrassFieldSystem
    {
        /// <summary>
        /// 카메라에서 섬 테두리까지 이 거리(m) 안이면 심기 시작한다. 그리는 거리까지 500m가 남아, 배로 다가가는 동안
        /// 넉넉히 끝난다(섬 하나에 0.1~0.3초).
        /// </summary>
        private const float PlantDistance = 800f;

        /// <summary>섬 하나를 심는 데 필요한 값. 유니티 오브젝트(root, mesh)는 메인 스레드에서만 읽는다.</summary>
        private sealed class Planting
        {
            public Transform root;
            public Mesh mesh;
            public IslandGroundGrid grid;
            public Vector3[] verts;
            public Vector3 center;
            public float radius, phaseA, phaseB;
            public System.Func<Vector3, float> rockGrassKeep;
            public ForestField forest;
            public IslandArchetypeProfile archetype;
            public uint islandSalt;
            public float targetCount, grassHeightScale, grassLineBase, ecoBelow, ecoBand;
            public bool hasDry, hasFlowers;
            public Task<GrassRecord> task;
        }

        /// <summary>아직 심지 않은 섬.</summary>
        private static readonly List<Planting> waiting = new List<Planting>();

        /// <summary>
        /// 가까워진 섬을 심기 시작하고, 다 심은 섬을 등록한다. 지도 이동이나 불러오기로 바로 곁에 나타났으면
        /// 맨땅이 보이지 않도록 그 프레임에 마친다.
        /// </summary>
        private static void PlantAhead(Vector3 camPos)
        {
            for (int i = waiting.Count - 1; i >= 0; i--)
            {
                Planting planting = waiting[i];
                if (planting.root == null)
                {
                    waiting.RemoveAt(i);
                    continue;
                }
                if (!planting.root.gameObject.activeInHierarchy)
                    continue;

                float edge = Vector3.Distance(camPos, planting.center) - planting.radius;
                if (edge > PlantDistance && planting.task == null)
                    continue;
                if (edge <= MaxRenderDistance || (planting.task != null && planting.task.IsCompleted))
                    FinishPlanting(planting);
                else if (planting.task == null)
                    StartPlanting(planting);
            }
        }

        /// <summary>다른 스레드에서 심기 시작한다. 처음 그릴 때 하던 32m 구역 나누기도 함께 해 둔다.</summary>
        private static void StartPlanting(Planting planting)
        {
            if (planting.mesh == null)
                return;
            planting.verts = planting.mesh.vertices;
            planting.task = Task.Run(() =>
            {
                GrassRecord record = Plant(planting);
                if (record != null)
                {
                    foreach (Matrix4x4[] group in new[] { record.groupA, record.groupB, record.dryA, record.dryB, record.flowerA, record.flowerB })
                    {
                        if (group != null && group.Length > 0)
                            cellsByGroup.GetValue(group, buildCells);
                    }
                }
                return record;
            });
        }

        /// <summary>심기를 마치고 그릴 목록에 올린다. 맡긴 적이 없으면 이 자리에서 심는다.</summary>
        private static void FinishPlanting(Planting planting)
        {
            waiting.Remove(planting);
            GrassRecord record;
            if (planting.task != null)
            {
                record = planting.task.GetAwaiter().GetResult();
            }
            else
            {
                if (planting.mesh == null)
                    return;
                planting.verts = planting.mesh.vertices;
                record = Plant(planting);
            }
            planting.verts = null;
            if (record == null)
                return;

            // [B54] 뿌리색은 이 섬의 지면색에서 온다. 등록할 때 1회 잡아 두고 프레임에서는
            // 참조만 RenderParams에 꽂는다(프레임당 할당 0 계약 유지).
            record.rootProps = RootColorBlockFor(planting.archetype);
            record.turf = new TurfField
            {
                mesh = planting.mesh,
                grid = planting.grid,
                forest = planting.forest,
                rockKeep = planting.rockGrassKeep,
                salt = planting.islandSalt,
                phaseA = planting.phaseA,
                phaseB = planting.phaseB,
                grassLine = planting.grassLineBase,
                ecoAbove = planting.ecoBand - planting.ecoBelow,
                density = Mathf.Clamp(0.55f + 0.45f * planting.archetype.grassDensityScale, 0.55f, 1f),
                height = Mathf.Clamp(planting.grassHeightScale, 0.8f, 1.25f),
                ground = IslandMeshGenerator.NaturalGround(planting.archetype.groundColor),
            };
            registry.Add(record);
        }

        /// <summary>
        /// 심지 않은 섬을 모두 잊는다. 심는 중인 섬이 지형을 읽고 있으므로 끝날 때까지 기다린다.
        /// 월드를 다시 만들기 전에 부른다.
        /// </summary>
        public static void StopPlanting()
        {
            for (int i = 0; i < waiting.Count; i++)
            {
                if (waiting[i].task == null)
                    continue;
                try { waiting[i].task.Wait(); }
                catch (System.AggregateException error) { Debug.LogException(error); }
            }
            waiting.Clear();
        }
    }
}
