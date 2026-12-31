using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 섬 하나의 바위벽과 떨어진 돌을 실제로 놓고, 섬에 이미 놓인 바위에도 새 재질과 먼 판을 입힌다.
    /// 자리는 섬을 만들 때 CragLayout이 정해 두고, 오브젝트는 카메라가 가까이 왔을 때 여러 프레임에 나눠 만든다.
    /// 섬 50개의 바위를 시작할 때 한꺼번에 만들면 새 게임이 그만큼 늦게 열리기 때문이다. 시작 섬만 바로 만든다.
    /// </summary>
    public class CragField : MonoBehaviour
    {
        /// <summary>섬 가장자리에서 이 거리(m) 안에 들어오면 만들기 시작한다. 바위가 보이는 거리(600m)보다 넉넉하다.</summary>
        private const float BuildDistance = 680f;

        /// <summary>한 프레임에 만드는 바위 수.</summary>
        private const int PerFrame = 6;

        private List<CragLayout.Crag> crags;
        private readonly List<MeshRenderer> waiting = new List<MeshRenderer>();
        private Transform root;
        private float radius, top;
        private Color ground;
        private int next, dressed;
        private bool near, listed;

        /// <summary>섬에 붙이고 배치를 넘긴다. immediate면 그 자리에서 모두 만든다.</summary>
        public static CragField Attach(GameObject island, List<CragLayout.Crag> crags, float radius, IslandArchetypeProfile archetype)
        {
            var field = island.AddComponent<CragField>();
            field.crags = crags;
            field.radius = radius;
            field.ground = IslandMeshGenerator.NaturalGround(archetype.groundColor);
            field.top = TopCover(archetype.archetype);
            field.root = new GameObject("Crags").transform;
            field.root.SetParent(island.transform, false);
            return field;
        }

        private static readonly List<CragField> pending = new List<CragField>();

        /// <summary>아직 바위를 다 만들지 않은 섬으로 적어 둔다.</summary>
        private void OnEnable()
        {
            pending.Add(this);
        }

        /// <summary>다 만들었거나 섬이 사라지면 명단에서 뺀다.</summary>
        private void OnDisable()
        {
            pending.Remove(this);
        }

        /// <summary>
        /// 그 자리가 있는 섬의 바위를 바로 만든다. 저장을 불러와 플레이어를 옮길 때 부른다. 나중에 만들면 바위 위에
        /// 서 있던 플레이어가 먼저 떨어지고, 그 자리에 생긴 바위에 끼인다.
        /// </summary>
        public static void BuildAround(Vector3 position)
        {
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                Vector3 away = position - pending[i].transform.position;
                float reach = pending[i].radius + 20f;
                if (away.x * away.x + away.z * away.z <= reach * reach)
                    pending[i].BuildNow();
            }
        }

        /// <summary>벽과 돌을 모두 바로 만든다(시작 섬). 충돌체도 이때 생긴다.</summary>
        public void BuildNow()
        {
            near = true;
            while (next < crags.Count)
                CreateNext();
        }

        /// <summary>바위 윗면에 풀과 흙이 앉는 정도. 마른 섬과 현무암 섬은 거의 맨바위다.</summary>
        private static float TopCover(IslandArchetype archetype)
        {
            switch (archetype)
            {
                case IslandArchetype.Jungle: return 0.95f;
                case IslandArchetype.Marsh: return 0.85f;
                case IslandArchetype.Tropical: return 0.75f;
                case IslandArchetype.Cliff: return 0.6f;
                case IslandArchetype.Volcanic: return 0.15f;
                case IslandArchetype.Rocky: return 0.25f;
                default: return 0.35f;
            }
        }

        /// <summary>가까워졌는지 보고, 몇 개씩 만든다. 다 끝나면 스스로 꺼진다.</summary>
        private void Update()
        {
            if (!near)
            {
                if ((Time.frameCount + GetHashCode()) % 20 != 0)
                    return;
                Camera view = Camera.main;
                if (view == null)
                    return;
                Vector3 away = view.transform.position - transform.position;
                float reach = radius + BuildDistance;
                if (away.x * away.x + away.z * away.z > reach * reach)
                    return;
                near = true;
            }

            for (int i = 0; i < PerFrame; i++)
            {
                if (next < crags.Count)
                    CreateNext();
                else if (!DressNext())
                {
                    enabled = false;
                    return;
                }
            }
        }

        /// <summary>섬 전체의 지층 기울기. 셰이더(MGRock, MGTerrain, MGCave)의 bedY와 같은 면이다.</summary>
        private static readonly Quaternion BedTilt = Quaternion.FromToRotation(Vector3.up, new Vector3(CragLayout.BedX, 1f, CragLayout.BedZ));

        /// <summary>배치의 다음 바위 하나를 만든다.</summary>
        private void CreateNext()
        {
            CragLayout.Crag c = crags[next++];
            string model = c.kind.ToString();
            Mesh mesh = RockLook.GetMesh(model, 0);
            if (mesh == null)
                return;

            var rock = new GameObject("Deco_Crag");
            rock.transform.SetParent(root, false);
            rock.transform.localPosition = new Vector3(c.x, c.y, c.z);
            rock.transform.localRotation = BedTilt * Quaternion.Euler(-c.lean, c.yaw, c.roll);
            rock.transform.localScale = Vector3.one * c.scale;
            rock.AddComponent<MeshFilter>().sharedMesh = mesh;
            rock.AddComponent<MeshRenderer>().sharedMaterial = RockLook.Get(ground, next * 7 / 3, top);
            RockLook.AddFarMeshes(rock, model);
            // 부딪히지 않는 잔돌과 낮은 돌은 그 자리에 집을 지으면 치운다. 벽(늘린 껍질)은 남긴다.
            if (!c.solid || (c.deep <= 0f && c.lean == 0f && mesh.bounds.size.y * c.scale * 0.78f <= LooseRocks.MaxExposedHeight))
                LooseRocks.Add(rock);
            if (!c.solid)
                return;

            // 판자처럼 넓은 암반은 볼록 껍질이 없어 보이는 메시를 그대로 쓴다. 나머지는 가벼운 껍질을 쓴다.
            Mesh hull = RockLook.GetMesh(model + "_col", 0);
            GameObject body = rock;
            if (c.deep > 0f)
            {
                // 비탈에 박힌 벽은 충돌 껍질을 산속으로 늘려, 바위 뒤 빈틈에 빠져 갇히지 않게 한다.
                CragLayout.DeepOffset(c, out float up, out float forward);
                body = new GameObject("Deco_CragBody");
                body.transform.SetParent(rock.transform, false);
                body.transform.localPosition = new Vector3(0f, up, forward);
                body.transform.localScale = new Vector3(CragLayout.DeepWidth, CragLayout.DeepHeight, c.deep);
            }
            var collider = body.AddComponent<MeshCollider>();
            collider.convex = hull != null;
            collider.sharedMesh = hull != null ? hull : mesh;
        }

        /// <summary>
        /// 섬에 먼저 놓인 바위(바위 무리, 큰 돌, 암층)의 재질을 새 바위 재질로 바꾸고 먼 판을 붙인다.
        /// 80면짜리 곁돌은 작은 바위 모델로 바꾼다. 남은 것이 없으면 false다.
        /// </summary>
        private bool DressNext()
        {
            if (!listed)
            {
                listed = true;
                GetComponentsInChildren(true, waiting);
            }
            while (dressed < waiting.Count)
            {
                MeshRenderer renderer = waiting[dressed++];
                if (renderer == null || !renderer.name.StartsWith("Deco_") || renderer.transform.parent == root)
                    continue;
                var filter = renderer.GetComponent<MeshFilter>();
                if (filter == null)
                    continue;

                string model = RockLook.ModelOf(filter.sharedMesh);
                if (model == null && renderer.name.StartsWith("Deco_RockChip"))
                    model = ReplaceChip(filter);
                if (model == null)
                    continue;
                renderer.sharedMaterial = RockLook.Get(ground, dressed, top);
                RockLook.AddFarMeshes(renderer.gameObject, model);
                return true;
            }
            waiting.Clear();
            return false;
        }

        /// <summary>곁돌을 같은 크기의 바위 모델로 바꾼다. 곁돌 메시는 가운데가 원점이고 모델은 밑면이 원점이라 반만큼 내린다.</summary>
        private static string ReplaceChip(MeshFilter filter)
        {
            string model = (filter.transform.GetSiblingIndex() & 1) == 0 ? "rock_a" : "rock_b";
            Mesh mesh = RockLook.GetMesh(model, 0);
            if (mesh == null)
                return null;
            Transform chip = filter.transform;
            Vector3 size = chip.localScale, actual = mesh.bounds.size;
            chip.localPosition -= chip.localRotation * Vector3.up * (size.y * 0.5f);
            float fit = (size.x / actual.x + size.y / actual.y + size.z / actual.z) / 3f;
            chip.localScale = Vector3.one * fit;
            filter.sharedMesh = mesh;
            return model;
        }
    }
}
