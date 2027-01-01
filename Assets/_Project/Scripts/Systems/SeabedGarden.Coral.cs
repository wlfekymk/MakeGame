using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MakeGame.Systems
{
    /// <summary>
    /// 정해진 자리에 놓는 산호. 군락과 같은 모델과 재질을 쓴다. 섬 둘레의 산호밭은 군락에 맡겨 한꺼번에 그리고(RootCoral),
    /// 바닷속 동굴과 깊은 난파선의 빛나는 산호는 오브젝트로 놓는다(PlaceCoral). 오브젝트는 거리마다 고운 판, 가까운 판, 먼 판을 바꿔 그리고, 물속 안개에 묻히는 거리부터는 그리지 않는다.
    /// </summary>
    public static partial class SeabedGarden
    {
        /// <summary>따로 놓을 수 있는 산호. 이름이 곧 모델이다.</summary>
        public enum Coral { Staghorn, Fingers, Table, Brain, Lobes, Fan, Tubes }

        private static readonly string[] CoralModels =
        {
            "reef_staghorn", "reef_fingers", "reef_table", "reef_brain", "reef_lobes", "reef_fan", "reef_tubes",
        };

        // 스스로 빛나는 산호의 재질. 종류와 색마다 한 장이고, 군락 재질과 함께 매 프레임 값을 받는다.
        private static readonly Dictionary<long, Material> glowMaterials = new Dictionary<long, Material>();

        // 옛 산호보다 모델이 작아 키를 맞춘다. Coral과 같은 순서.
        private static readonly float[] CoralScales = { 1.4f, 1.5f, 1.3f, 1.1f, 1.2f, 1.1f, 1.6f };

        private struct RootedCoral
        {
            public Transform anchor;    // 섬이 사라지면 함께 버린다
            public Plant plant;
        }

        // 섬 둘레의 산호밭. 오브젝트를 그리지 않고, 카메라가 다가온 구역에 군락과 함께 넣어 한꺼번에 그린다.
        private static readonly Dictionary<long, List<RootedCoral>> rootedCorals = new Dictionary<long, List<RootedCoral>>();

        /// <summary>섬 둘레의 산호 하나를 군락에 맡긴다. anchor의 월드 위치와 회전, 크기에 그린다.</summary>
        public static void RootCoral(Transform anchor, Coral coral)
        {
            Vector3 at = anchor.position;
            long key = CellKey(Mathf.FloorToInt(at.x / CellSize), Mathf.FloorToInt(at.z / CellSize));
            if (!rootedCorals.TryGetValue(key, out List<RootedCoral> list))
                rootedCorals[key] = list = new List<RootedCoral>();
            list.Add(new RootedCoral
            {
                anchor = anchor,
                plant = new Plant
                {
                    species = (byte)System.Array.IndexOf(AllSpecies, FindSpecies(CoralModels[(int)coral])),
                    matrix = Matrix4x4.TRS(at, anchor.rotation, anchor.lossyScale * CoralScales[(int)coral]),
                },
            });
        }

        /// <summary>이 구역에 맡겨진 산호를 심을 목록에 더한다. 섬이 사라진 것은 버린다.</summary>
        private static void PlantRooted(Cell cell, int cx, int cz, float top)
        {
            if (!rootedCorals.TryGetValue(CellKey(cx, cz), out List<RootedCoral> list))
                return;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].anchor == null)
                {
                    list.RemoveAt(i);
                    continue;
                }
                if (!list[i].anchor.gameObject.activeInHierarchy)
                    continue;
                if (cell.ground == null)
                {
                    Vector3 at = list[i].anchor.position;
                    if (!Physics.Raycast(new Vector3(at.x, top, at.z), Vector3.down, out RaycastHit hit, MaxDepth, ~0, QueryTriggerInteraction.Ignore)
                        || !IsGround(hit.collider))
                        continue; // 구역을 언제 버릴지 알려 줄 바닥이 있어야 한다
                    cell.ground = hit.collider;
                }
                planting.Add(list[i].plant);
            }
        }

        private static long CellKey(int cx, int cz)
        {
            return ((long)cx << 32) ^ (uint)cz;
        }

        /// <summary>산호 하나를 놓는다. 모델이나 셰이더를 아직 못 찾으면 null이고, 실패를 기억하지 않는다.</summary>
        /// <param name="glow">빛나는 색. 검정이면 빛나지 않고 군락과 같은 색을 쓴다.</param>
        public static GameObject PlaceCoral(Transform parent, string name, Coral coral, Vector3 localPosition, float yaw, float scale, Color glow)
        {
            Species species = FindSpecies(CoralModels[(int)coral]);
            if (species == null || !PrepareSpecies(species) || species.close == null)
                return null;

            Material material = glow.maxColorComponent > 0f ? GlowMaterial(species, glow) : species.material;
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = localPosition;
            root.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            scale *= CoralScales[(int)coral];
            root.transform.localScale = Vector3.one * scale;

            float size = Mathf.Max(species.close.bounds.size.x, species.close.bounds.size.y, species.close.bounds.size.z) * scale;
            var lods = new[]
            {
                new LOD(ScreenHeight(size, 3f), new Renderer[] { AddMesh(root.transform, "close", species.close, material) }),
                new LOD(ScreenHeight(size, NearDistance), new Renderer[] { AddMesh(root.transform, "near", species.near, material) }),
                new LOD(ScreenHeight(size, ViewDistance + 2f), new Renderer[] { AddMesh(root.transform, "far", species.far, material) }),
            };
            var group = root.AddComponent<LODGroup>();
            group.SetLODs(lods);
            group.RecalculateBounds();
            return root;
        }

        /// <summary>크기 size인 것이 distance에 있을 때 화면 높이에서 차지하는 비율(시야각 60도).</summary>
        private static float ScreenHeight(float size, float distance)
        {
            // 유니티는 이 비율을 lodBias로 나눠 쓴다. 미리 곱해 두어야 품질 설정과 상관없이 같은 거리에서 바뀐다.
            return Mathf.Min(0.95f, size / (distance * 1.1547f) * Mathf.Max(QualitySettings.lodBias, 0.1f));
        }

        private static Renderer AddMesh(Transform parent, string name, Mesh mesh, Material material)
        {
            var part = new GameObject(name);
            part.transform.SetParent(parent, false);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return renderer;
        }

        private static Species FindSpecies(string model)
        {
            foreach (Species species in AllSpecies)
            {
                if (species.model == model)
                    return species;
            }
            return null;
        }

        private static Material GlowMaterial(Species species, Color glow)
        {
            Color32 key32 = glow;
            long key = ((long)System.Array.IndexOf(AllSpecies, species) << 24) | ((long)key32.r << 16) | ((long)key32.g << 8) | key32.b;
            if (glowMaterials.TryGetValue(key, out Material cached) && cached != null)
                return cached;

            // 몸은 빛나는 색을 눌러 쓰고, 끝과 폴립만 밝게 한다. 온몸이 고르게 빛나면 굴곡이 사라져 판처럼 보인다.
            var material = new Material(species.material) { name = species.model + "_glow", hideFlags = HideFlags.HideAndDontSave };
            material.SetColor("_ColorA", Color.Lerp(glow, Color.gray, 0.15f) * 0.75f);
            material.SetColor("_ColorB", Color.Lerp(glow, Color.gray, 0.25f) * 0.70f);
            material.SetColor("_ColorC", Color.Lerp(glow, Color.gray, 0.20f) * 0.80f);
            Color tip = Color.Lerp(glow, Color.white, 0.45f);
            tip.a = 0.8f;
            material.SetColor("_TipColor", tip);
            material.SetColor("_Glow", glow);
            glowMaterials[key] = material;
            return material;
        }

        private static void DestroyGlowMaterials()
        {
            foreach (Material material in glowMaterials.Values)
            {
                if (material != null)
                    Object.Destroy(material);
            }
            glowMaterials.Clear();
        }
    }
}
