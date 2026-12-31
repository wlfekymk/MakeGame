using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MakeGame.Systems
{
    /// <summary>
    /// 집 바닥을 뚫고 나오던 작은 바위 장식(곁돌, 잔해, 낮은 노두, 떨어진 돌)과 표류물을 건물 자리에서 치운다.
    ///
    /// 건축은 지형 높이만 보고 바닥을 놓으므로 장식 바위 위에도 바닥이 깔린다. 바닥 식물과 자갈은 ForestDecor가 뽑고,
    /// 게임 오브젝트로 선 작은 바위는 여기서 끈다. 충돌체도 오브젝트와 함께 꺼진다.
    ///  · 지금 건물과 겹치는지만 보므로 저장할 것이 없고, 불러온 집에도 맞으며, 철거하면 돌이 돌아온다.
    ///  · 자원 바위(Resource_)와 사람 키만 한 큰 바위는 적어 두지 않는다. 큰 바위가 있는 칸에는 짓지 못한다.
    /// </summary>
    public static class LooseRocks
    {
        /// <summary>땅 위로 이보다 낮게 나온 바위만 치운다(m).</summary>
        public const float MaxExposedHeight = 1.2f;

        private const float ScanInterval = 0.25f;
        private const float ScanRadius = 70f;     // 작은 바위가 보이는 거리(45~90m)와 비슷하다
        private const float RestoreDistance = 3f; // 돌아오는 바위가 플레이어와 겹치지 않게 비워 둘 거리

        private sealed class Rock
        {
            public MeshFilter filter;
            public Vector3 position;
            public bool hidden;
        }

        private static readonly List<Rock> rocks = new List<Rock>();
        private static readonly HashSet<GameObject> known = new HashSet<GameObject>();
        private static readonly Collider[] overlap = new Collider[64];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetState()
        {
            rocks.Clear();
            known.Clear();
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                if (Object.FindAnyObjectByType<LooseRocksDriver>() == null)
                    new GameObject("LooseRocksDriver").AddComponent<LooseRocksDriver>();
            };
        }

        /// <summary>건물이 서면 치울 바위로 적어 둔다. 자리를 다 정한 뒤에 부른다.</summary>
        public static void Add(GameObject rock)
        {
            var filter = rock != null ? rock.GetComponent<MeshFilter>() : null;
            if (filter == null)
                return;
            rocks.Add(new Rock { filter = filter, position = rock.transform.position });
            known.Add(rock);
        }

        /// <summary>건물이 서면 치워질 바위인가. 아니면 건축이 그 자리를 막는다(BuildingSystem.Rock).</summary>
        public static bool Contains(GameObject rock)
        {
            return known.Contains(rock);
        }

        /// <summary>카메라 둘레의 바위를 건물과 겹치면 끄고, 건물이 없어졌으면 다시 켠다.</summary>
        private static void Scan(Vector3 eye)
        {
            for (int i = rocks.Count - 1; i >= 0; i--)
            {
                Rock rock = rocks[i];
                if ((rock.position - eye).sqrMagnitude > ScanRadius * ScanRadius)
                    continue;
                if (rock.filter == null || rock.filter.sharedMesh == null)
                {
                    rocks.RemoveAt(i);
                    continue;
                }

                bool covered = TouchesStructure(rock.filter, out float reach);
                if (covered == rock.hidden)
                    continue;
                float clear = reach + RestoreDistance;
                if (!covered && (rock.position - eye).sqrMagnitude < clear * clear)
                    continue;
                rock.hidden = covered;
                rock.filter.gameObject.SetActive(!covered);
            }
        }

        /// <summary>바위를 감싸는 상자가 건물과 겹치는가. 상자 모서리는 비어 있으므로 옆으로는 조금 줄여서 본다.</summary>
        private static bool TouchesStructure(MeshFilter filter, out float reach)
        {
            Transform t = filter.transform;
            Bounds bounds = filter.sharedMesh.bounds;
            Vector3 half = Vector3.Scale(bounds.extents, t.lossyScale);
            reach = half.magnitude;
            half.x *= 0.85f;
            half.z *= 0.85f;
            int count = Physics.OverlapBoxNonAlloc(t.TransformPoint(bounds.center), half, overlap, t.rotation, ~0,
                QueryTriggerInteraction.Ignore);
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                found |= overlap[i] != null && ForestDecor.IsStructure(overlap[i].name);
                overlap[i] = null;
            }
            return found;
        }

        private sealed class LooseRocksDriver : MonoBehaviour
        {
            private float nextScan;
            private Camera view;

            private void LateUpdate()
            {
                if (Time.unscaledTime < nextScan || rocks.Count == 0)
                    return;
                if (view == null)
                    view = Camera.main;
                if (view == null)
                    return;
                nextScan = Time.unscaledTime + ScanInterval;
                Scan(view.transform.position);
            }
        }
    }
}
