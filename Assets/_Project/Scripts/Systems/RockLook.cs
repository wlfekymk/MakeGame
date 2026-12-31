using System.Collections.Generic;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 섬 바위 모델(rock_*, rockform_*)의 재질과 거리별 메시. 바위색은 뒤의 절벽과 같은 식으로 섬 지면색을 따라간다.
    /// </summary>
    public static class RockLook
    {
        /// <summary>바위 톤의 가짓수. 같은 섬 안에서 바위마다 조금씩 다른 색을 준다.</summary>
        public const int ToneCount = 3;

        private static readonly float[] ToneShade = { 1f, 0.86f, 1.10f };
        private static readonly Dictionary<long, Material> materials = new Dictionary<long, Material>();
        private static readonly Dictionary<string, Mesh> meshes = new Dictionary<string, Mesh>();
        // 메시가 어느 모델에서 왔는지. OBJ 임포터가 메시 이름을 모델 이름과 다르게 붙일 수 있어 불러온 쪽에서 적어 둔다.
        private static readonly Dictionary<Mesh, string> modelNames = new Dictionary<Mesh, string>();
        private static Shader shader;

        /// <summary>플레이를 다시 시작할 때 지난 재질을 잊는다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            materials.Clear();
            meshes.Clear();
            modelNames.Clear();
            shader = null;
        }

        /// <summary>
        /// 섬 지면색에 맞는 바위색. 밝기는 지면을 따라가고 색은 조금 따뜻하다. 절벽 지형, 바위 모델, 동굴이 함께 쓴다.
        /// 한낮에 하얗게 뜨지 않게 지면보다 어둡게 둔다.
        /// </summary>
        public static Color StoneColor(Color ground)
        {
            float gray = ground.grayscale * 0.80f;
            Color stone = Color.Lerp(new Color(gray * 1.03f, gray, gray * 0.95f, 1f), ground, 0.15f);
            stone.a = 1f;
            return stone;
        }

        /// <summary>옆면에 입히는 지층 무늬를 재질에 넣는다. 그림이 없으면 바위 무늬로 대신한다.</summary>
        public static void SetStrata(Material material)
        {
            var strata = Resources.Load<Texture2D>("Textures/strata");
            var strataNormal = Resources.Load<Texture2D>("Textures/strata_n");
            bool found = strata != null && strataNormal != null;
            material.SetTexture("_StrataMap", found ? strata : Resources.Load<Texture2D>("Textures/rock"));
            material.SetTexture("_StrataBumpMap", found ? strataNormal : Resources.Load<Texture2D>("Textures/rock_n"));
        }

        /// <summary>
        /// 섬 지면색에 맞는 바위 재질. top은 윗면에 흙과 풀이 앉는 정도(0~1)다. 셰이더를 못 읽으면
        /// 같은 색의 단색 재질을 돌려준다(모델의 UV는 무늬 좌표가 아니라서 무늬를 입히면 안 된다).
        /// </summary>
        public static Material Get(Color ground, int tone, float top)
        {
            tone = (tone % ToneCount + ToneCount) % ToneCount;
            Color32 c = ground;
            long key = ((long)c.r << 24) | ((long)c.g << 16) | ((long)c.b << 8) | (long)(Mathf.RoundToInt(top * 20f) * 4 + tone);
            if (materials.TryGetValue(key, out Material cached) && cached != null)
                return cached;

            Color rock = StoneColor(ground) * ToneShade[tone];
            rock.a = 1f;

            if (shader == null)
                shader = Resources.Load<Shader>("Shaders/MGRock");
            var rockMap = Resources.Load<Texture2D>("Textures/rocktop");
            var rockNormal = Resources.Load<Texture2D>("Textures/rocktop_n");
            var groundMap = Resources.Load<Texture2D>("Textures/ground");
            if (shader == null || !shader.isSupported || rockMap == null || rockNormal == null || groundMap == null)
                return StructureVisualBuilder.CreateColorMaterial(rock, null);

            var material = new Material(shader) { name = "MG~Rock", enableInstancing = true };
            material.SetTexture("_BaseMap", rockMap);
            material.SetTexture("_BumpMap", rockNormal);
            SetStrata(material);
            material.SetTexture("_GroundMap", groundMap);
            material.SetColor("_RockColor", rock);
            material.SetColor("_TopColor", ground);
            material.SetFloat("_TopAmount", top);
            materials[key] = material;
            return material;
        }

        /// <summary>모델 메시. level 0이 가까운 판, 1과 2가 먼 판이다. 없으면 null이고, 다음에 다시 찾는다.</summary>
        public static Mesh GetMesh(string model, int level)
        {
            string name = level == 0 ? model : model + "_lod" + level;
            if (meshes.TryGetValue(name, out Mesh cached) && cached != null)
                return cached;
            var prefab = Resources.Load<GameObject>("Models/" + name);
            var filter = prefab != null ? prefab.GetComponentInChildren<MeshFilter>(true) : null;
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh != null)
                meshes[name] = mesh;
            return mesh;
        }

        /// <summary>바위 모델에서 꺼낸 메시라고 적어 둔다. path는 Resources 경로이고, 바위 모델이 아니면 아무것도 하지 않는다.</summary>
        public static void Remember(Mesh mesh, string path)
        {
            string name = path.Substring(path.LastIndexOf('/') + 1);
            if (mesh != null && (name.StartsWith("rock_") || name.StartsWith("rockform_")))
                modelNames[mesh] = name;
        }

        /// <summary>메시가 나온 바위 모델의 이름. 적어 둔 것이 없으면 메시 이름으로 짐작하고, 바위 모델이 아니면 null이다.</summary>
        public static string ModelOf(Mesh mesh)
        {
            if (mesh == null)
                return null;
            if (modelNames.TryGetValue(mesh, out string known))
                return known;
            string name = mesh.name;
            if (!name.StartsWith("rock_") && !name.StartsWith("rockform_"))
                return null;
            return name.EndsWith("_rock") ? name.Substring(0, name.Length - 5) : name;
        }

        /// <summary>
        /// 가까운 판만 있는 바위에 먼 판을 붙인다. 큰 바위는 30m와 100m, 작은 바위는 25m에서 바뀌고
        /// 작을수록 일찍 사라진다(gfx/PERF.md 7절). 재질을 바꾼 옛 바위에도 붙인다.
        /// </summary>
        public static void AddFarMeshes(GameObject rock, string model)
        {
            var filter = rock.GetComponent<MeshFilter>();
            var near = rock.GetComponent<MeshRenderer>();
            if (filter == null || near == null || filter.sharedMesh == null || rock.GetComponent<LODGroup>() != null)
                return;
            Mesh middle = GetMesh(model, 1);
            if (middle == null)
                return;

            Bounds bounds = filter.sharedMesh.bounds;
            float size = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
            Vector3 scale = rock.transform.lossyScale;
            float meters = size * Mathf.Max(scale.x, Mathf.Max(scale.y, scale.z));
            Mesh far = GetMesh(model, 2);

            // LODGroup은 화면 비율로 판을 고른다. 시야각 60도와 높음 단계의 lodBias에서 원하는 거리가 되게 되짚는다.
            float perMeter = meters * GraphicsLevel.HighLodBias / (2f * Mathf.Tan(30f * Mathf.Deg2Rad));
            // 먼 판이 하나뿐인 작은 바위는 수가 많아, 25m 밖에서는 그림자를 끄고 일찍 지운다(그리기 횟수 한도).
            bool small = far == null && meters < 5f;
            float cull = small ? Mathf.Clamp(meters * 45f, 45f, 90f) : Mathf.Clamp(meters * 75f, 60f, 600f);
            var levels = new List<LOD>
            {
                new LOD(Mathf.Min(0.95f, perMeter / (far != null ? 30f : 25f)), new Renderer[] { near }),
                new LOD(Mathf.Min(0.90f, perMeter / (far != null ? 100f : cull)), new Renderer[] { AddRenderer(rock, middle, near) }),
            };
            if (small)
                levels[1].renderers[0].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (far != null)
                levels.Add(new LOD(Mathf.Min(0.85f, perMeter / Mathf.Max(cull, 130f)), new Renderer[] { AddRenderer(rock, far, near) }));

            var group = rock.AddComponent<LODGroup>();
            group.SetLODs(levels.ToArray());
            group.localReferencePoint = bounds.center;
            group.size = size;
        }

        /// <summary>먼 판 하나를 자식으로 붙인다. 재질과 그림자 설정은 가까운 판과 같다.</summary>
        private static Renderer AddRenderer(GameObject rock, Mesh mesh, MeshRenderer like)
        {
            var go = new GameObject("RockFar");
            go.transform.SetParent(rock.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = like.sharedMaterials;
            renderer.shadowCastingMode = like.shadowCastingMode;
            renderer.receiveShadows = like.receiveShadows;
            return renderer;
        }
    }
}
