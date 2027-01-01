using System.Collections.Generic;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 시설 모델(Resources/Models/station_*.obj)을 한 번만 읽어 나눠 준다: 제작대, 용광로, 베틀, 훈연기, 물증류기,
    /// 밭과 작물, 쉼터와 그 가구.
    ///
    /// 모델은 Tools/blender/units/stations.py, 그림은 Tools/textures/make_station_atlas.py가 만든다.
    /// 나무와 돌 재질은 건축 부품(BuildPieceModels)과 같은 것을 쓰므로 새 재질은 시설 그림, 숯불, 물 셋뿐이다.
    /// 여기서는 겉모습만 만든다. 콜라이더는 각 시설의 코드나 프리팹이 가지고 있다.
    /// </summary>
    public static class StationModels
    {
        /// <summary>시설 모델 하나. materials는 서브메시 순서와 같다.</summary>
        public sealed class Entry
        {
            public Mesh mesh;
            public Material[] materials;
            internal int lastProbeFrame = -1;
        }

        // 모델마다 서브메시 재질. a = 쌓은 돌, c = 옥수수와 토마토 그림, e = 숯불, o = 물, s = 시설 그림, w = 나무와 쇠.
        // stations.py를 고치면 끝에 출력되는 표와 맞출 것. 여기 없는 이름은 "s"다(작물).
        private static readonly Dictionary<string, string> slots = new Dictionary<string, string>
        {
            { "workbench", "w" }, { "furnace", "aesw" }, { "loom", "sw" }, { "smoker", "asw" },
            { "waterstill", "aosw" }, { "farmplot", "sw" }, { "farmplot_far", "sw" }, { "shelter_1", "w" }, { "shelter_2", "w" },
            { "shelter_3", "sw" }, { "shelter_door", "w" }, { "shelter_bed", "sw" },
            { "crop_corn", "cs" }, { "crop_corn_fruit", "cs" }, { "crop_tomato", "cs" }, { "crop_tomato_fruit", "cs" },
            { "fishtrap", "aw" }, { "trapfloat", "w" }, { "birdsnare", "sw" }, { "cratesled", "w" }, { "bundle", "sw" },
        };

        private static readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        private static Material stationMaterial;
        private static Material emberMaterial;
        private static Material waterMaterial;
        private static Material cropMaterial;

        /// <summary>도메인 리로드를 끈 플레이에서 이전 실행의 파괴된 참조를 비운다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            entries.Clear();
            stationMaterial = null;
            emberMaterial = null;
            waterMaterial = null;
            cropMaterial = null;
        }

        /// <summary>제작 시설 종류의 모델 이름.</summary>
        public static string NameOf(CraftStationKind kind)
        {
            switch (kind)
            {
                case CraftStationKind.Furnace: return "furnace";
                case CraftStationKind.Loom: return "loom";
                default: return "workbench";
            }
        }

        /// <summary>모델을 돌려준다. 읽지 못하면 null이며, 실패를 기억하지 않고 다음 프레임에 다시 시도할 수 있다.</summary>
        public static Entry Get(string name)
        {
            if (!entries.TryGetValue(name, out Entry entry))
            {
                entry = new Entry();
                entries.Add(name, entry);
            }

            if (entry.mesh == null)
            {
                if (entry.lastProbeFrame == Time.frameCount)
                    return null;
                entry.lastProbeFrame = Time.frameCount;
                entry.mesh = BuildPieceModels.LoadMesh("Models/station_" + name);
                if (entry.mesh == null)
                    return null;
            }

            if (entry.materials == null || entry.materials[0] == null)
            {
                if (!slots.TryGetValue(name, out string letters))
                    letters = "s";
                entry.materials = new Material[letters.Length];
                for (int i = 0; i < letters.Length; i++)
                    entry.materials[i] = GetMaterial(letters[i]);
            }
            return entry;
        }

        /// <summary>모델을 부모의 원점에 붙인다. 모델이 없으면 null.</summary>
        public static GameObject Attach(Transform parent, string name)
        {
            return Attach(parent, name, Vector3.zero, Quaternion.identity, Vector3.one);
        }

        /// <summary>모델을 부모의 로컬 좌표에 붙인다. 모델이 없으면 null.</summary>
        public static GameObject Attach(Transform parent, string name, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            Entry entry = Get(name);
            return entry != null ? AttachMesh(parent, "Station_" + name, entry.mesh, entry.materials, position, rotation, scale) : null;
        }

        /// <summary>
        /// 여러 개 늘어놓는 시설을 먼 모델("이름_far")과 함께 붙인다. 전환 거리는 건축 부품과 같다.
        /// 먼 모델이 없으면 가까운 모델만 붙는다.
        /// </summary>
        public static GameObject AttachWithFar(Transform parent, string name)
        {
            GameObject near = Attach(parent, name);
            if (near == null)
                return null;

            GameObject far = Attach(parent, name + "_far");
            if (far != null)
                BuildPieceVisualBuilder.SetLods(near, near.GetComponent<MeshRenderer>(), far.GetComponent<MeshRenderer>());
            return near;
        }

        /// <summary>메시 하나를 콜라이더 없는 렌더러로 붙인다.</summary>
        public static GameObject AttachMesh(Transform parent, string partName, Mesh mesh, Material[] materials,
            Vector3 position, Quaternion rotation, Vector3 scale)
        {
            var go = new GameObject(partName);
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localRotation = rotation;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = materials;
            return go;
        }

        /// <summary>프리팹에 들어 있던 임시 도형을 숨긴다. 모델을 붙이기 전에 부를 것.</summary>
        public static void HideRenderers(Transform root)
        {
            var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
                renderers[i].enabled = false;
        }

        /// <summary>글자에 해당하는 공유 재질.</summary>
        private static Material GetMaterial(char letter)
        {
            switch (letter)
            {
                case 'w': return BuildPieceModels.GetMaterial('w', 1);
                case 'a': return BuildPieceModels.GetMaterial('a', 2);
                case 'c':
                    if (cropMaterial == null)
                        cropMaterial = BuildPieceVisualBuilder.CreateSurfaceMaterial(Color.white, "crops", Vector2.one, 0f, 0.30f);
                    return cropMaterial;
                case 'e':
                    if (emberMaterial == null)
                        emberMaterial = CreateEmberMaterial();
                    return emberMaterial;
                case 'o':
                    if (waterMaterial == null)
                        waterMaterial = CreateWaterMaterial();
                    return waterMaterial;
                default:
                    if (stationMaterial == null)
                        stationMaterial = BuildPieceVisualBuilder.CreateSurfaceMaterial(Color.white, "build_station", Vector2.one, 0f, 0.20f);
                    return stationMaterial;
            }
        }

        /// <summary>숯불. 갈라진 틈만 빛나도록 빛의 자리를 그림(build_station_e)으로 정한다.</summary>
        private static Material CreateEmberMaterial()
        {
            Material material = BuildPieceVisualBuilder.CreateSurfaceMaterial(Color.white, "build_station", Vector2.one, 0f, 0.10f);
            material.name = StructureVisualBuilder.RuntimeMaterialPrefix + "StationEmber";

            var glow = Resources.Load<Texture2D>("Textures/build_station_e");
            if (glow != null && material.HasProperty("_EmissionMap"))
            {
                material.EnableKeyword("_EMISSION");
                material.SetTexture("_EmissionMap", glow);
                material.SetColor("_EmissionColor", Color.white * 3.2f);
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            return material;
        }

        /// <summary>통에 고인 물. 어두운 바닥색에 하늘이 비치는 매끈한 면이면 충분하다.</summary>
        private static Material CreateWaterMaterial()
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var material = new Material(shader != null ? shader : Shader.Find("Standard"));
            material.name = StructureVisualBuilder.RuntimeMaterialPrefix + "StationWater";
            material.color = new Color(0.10f, 0.16f, 0.17f);
            if (material.HasProperty("_Smoothness"))
                material.SetFloat("_Smoothness", 0.92f);
            if (material.HasProperty("_Glossiness"))
                material.SetFloat("_Glossiness", 0.92f);
            return material;
        }
    }
}
