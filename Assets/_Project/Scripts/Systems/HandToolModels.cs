using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 손에 드는 도구 7종(Resources/Models/tool_*.obj)의 메시와 재질을 한 번만 읽어 나눠 준다.
    /// 1인칭 도구(HeldToolView)와 던진 창(ThrownWeapon)이 같은 모델을 쓴다.
    ///
    /// 모델 규약(Tools/blender/units/handtools.py): 자루가 +Y로 서고 밑면이 y=0, 날은 +Z.
    /// 서브메시 순서는 자루(wood), 날(metal), 감개(wrap)다.
    /// 쥔 손과 팔은 Tools/blender/units/hands.py가 굽는다. 아래 표의 위치와 각도를 바꾸면 그쪽 POSES도 맞춰야 한다.
    /// </summary>
    public static class HandToolModels
    {
        /// <summary>휘두르는 방식. 도구 종류가 곧 동작을 정한다.</summary>
        public enum Motion
        {
            Slash,
            Chop,
            Thrust,
            Fish,
            Bare,
        }

        /// <summary>도구 하나의 모델과 1인칭에서 쥐는 자세.</summary>
        public sealed class Definition
        {
            public string itemName;
            public string modelName;
            public Motion motion;

            /// <summary>쥔 손과 팔 모델 이름(Resources/Models/hand_*.obj, 텍스처 이름도 같다).</summary>
            public string handName;

            /// <summary>모델에서 손이 쥐는 높이(m).</summary>
            public float gripHeight;

            /// <summary>1인칭 표시 배율. 카메라 바로 앞에 작게 두어야 벽을 뚫지 않는다.</summary>
            public float viewScale;

            /// <summary>카메라 기준 손 위치와 각도.</summary>
            public Vector3 viewPosition;
            public Vector3 viewEuler;

            /// <summary>자루, 날, 감개 순서의 재질 종류.</summary>
            public Surface[] surfaces;

            // 메시는 처음 쓸 때 읽는다. 실패를 영구히 기억하지 않고 프레임당 한 번만 다시 시도한다.
            internal Mesh mergedMesh;
            internal readonly Mesh[] partMeshes = new Mesh[3];
            internal int lastProbeFrame = -1;
        }

        /// <summary>도구가 쓰는 재질 종류. 종류마다 머티리얼 하나를 모든 도구가 공유한다.</summary>
        public enum Surface
        {
            Wood,
            Bamboo,
            Iron,
            Steel,
            Stone,
            Obsidian,
            Rope,
            Grip,
            Count,
        }

        private static readonly string[] PartNames = { "wood", "metal", "wrap" };

        private static readonly Definition[] definitions =
        {
            Tool(CombatSystem.KnifeItemName, "tool_knife_a", Motion.Slash, "hand_knife", 0.048f, 0.74f,
                new Vector3(0.205f, -0.170f, 0.470f), new Vector3(18f, -24f, 10f), Surface.Wood, Surface.Iron, Surface.Rope),
            Tool(CombatSystem.RefinedKnifeItemName, "tool_knife_b", Motion.Slash, "hand_knife", 0.055f, 0.72f,
                new Vector3(0.205f, -0.170f, 0.470f), new Vector3(18f, -24f, 10f), Surface.Wood, Surface.Steel, Surface.Grip),
            Tool(CombatSystem.HatchetItemName, "tool_axe_a", Motion.Chop, "hand_axe", 0.095f, 0.72f,
                new Vector3(0.215f, -0.180f, 0.480f), new Vector3(14f, -26f, 10f), Surface.Wood, Surface.Stone, Surface.Rope),
            Tool(CombatSystem.RefinedHatchetItemName, "tool_axe_b", Motion.Chop, "hand_axe", 0.095f, 0.72f,
                new Vector3(0.215f, -0.180f, 0.480f), new Vector3(14f, -26f, 10f), Surface.Wood, Surface.Steel, Surface.Grip),
            Tool(CombatSystem.SpearItemName, "tool_spear_a", Motion.Thrust, "hand_spear", 0.80f, 0.62f,
                new Vector3(0.235f, -0.175f, 0.460f), new Vector3(32f, -18f, 8f), Surface.Wood, Surface.Stone, Surface.Rope),
            Tool(CombatSystem.RefinedSpearItemName, "tool_spear_b", Motion.Thrust, "hand_spear", 0.80f, 0.62f,
                new Vector3(0.235f, -0.175f, 0.460f), new Vector3(32f, -18f, 8f), Surface.Wood, Surface.Steel, Surface.Grip),
            Tool(CombatSystem.ObsidianSpearItemName, "tool_spear_a", Motion.Thrust, "hand_spear", 0.80f, 0.62f,
                new Vector3(0.235f, -0.175f, 0.460f), new Vector3(32f, -18f, 8f), Surface.Wood, Surface.Obsidian, Surface.Rope),
            Tool(FishingSystem.RodItemName, "tool_rod_a", Motion.Fish, "hand_rod", 0.105f, 0.60f,
                new Vector3(0.220f, -0.180f, 0.450f), new Vector3(42f, -16f, 8f), Surface.Bamboo, Surface.Iron, Surface.Rope),
        };

        /// <summary>빈손. 도구 없이 줍거나 딸 때와 창을 던진 직후에 잠깐 보인다. 위치와 각도는 hands.py의 open과 같다.</summary>
        public static readonly Definition BareHand = new Definition
        {
            motion = Motion.Bare,
            handName = "hand_open",
            viewScale = 1f,
            viewPosition = new Vector3(0.200f, -0.165f, 0.46f),
            viewEuler = new Vector3(-10f, -32f, 52f),
        };

        /// <summary>손 모델 하나. 자세마다 메시와 텍스처가 따로 있다.</summary>
        private sealed class HandAsset
        {
            public Mesh mesh;
            public Material material;
        }

        private static readonly System.Collections.Generic.Dictionary<string, HandAsset> hands =
            new System.Collections.Generic.Dictionary<string, HandAsset>();

        /// <summary>낚싯대 끝 고리의 모델 좌표. 낚싯줄이 여기서 나간다.</summary>
        public static readonly Vector3 RodTip = new Vector3(0f, 1.885f, 0.062f);

        private static readonly Material[] materials = new Material[(int)Surface.Count];

        /// <summary>도메인 리로드를 끈 플레이에서 이전 실행의 파괴된 참조를 비운다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            for (int i = 0; i < materials.Length; i++)
                materials[i] = null;
            hands.Clear();

            for (int i = 0; i < definitions.Length; i++)
            {
                definitions[i].mergedMesh = null;
                definitions[i].lastProbeFrame = -1;
                for (int p = 0; p < definitions[i].partMeshes.Length; p++)
                    definitions[i].partMeshes[p] = null;
            }
        }

        /// <summary>표의 한 줄을 만든다.</summary>
        private static Definition Tool(string itemName, string modelName, Motion motion, string handName,
            float gripHeight, float viewScale, Vector3 viewPosition, Vector3 viewEuler, params Surface[] surfaces)
        {
            return new Definition
            {
                itemName = itemName,
                modelName = modelName,
                motion = motion,
                handName = handName,
                gripHeight = gripHeight,
                viewScale = viewScale,
                viewPosition = viewPosition,
                viewEuler = viewEuler,
                surfaces = surfaces,
            };
        }

        /// <summary>아이템에 맞는 도구 모델 정보를 찾는다. 도구가 아니면 null.</summary>
        public static Definition Find(ItemData item)
        {
            return item != null ? Find(item.itemName) : null;
        }

        /// <summary>아이템 이름에 맞는 도구 모델 정보를 찾는다. 없으면 null.</summary>
        public static Definition Find(string itemName)
        {
            for (int i = 0; i < definitions.Length; i++)
            {
                if (definitions[i].itemName == itemName)
                    return definitions[i];
            }
            return null;
        }

        /// <summary>
        /// 도구 모델 오브젝트를 만든다. 콜라이더는 없다. 모델을 아직 못 읽었으면 null이다.
        /// </summary>
        /// <param name="castShadows">던진 창은 그림자를 드리우고, 1인칭 도구는 드리우지 않는다.</param>
        public static GameObject Create(Definition definition, Transform parent, bool castShadows)
        {
            if (definition == null || !EnsureMeshes(definition))
                return null;

            var root = new GameObject("Tool_" + definition.modelName);
            root.transform.SetParent(parent, false);

            if (definition.mergedMesh != null)
            {
                var shared = new Material[Mathf.Max(1, definition.mergedMesh.subMeshCount)];
                for (int i = 0; i < shared.Length; i++)
                    shared[i] = GetMaterial(definition.surfaces[Mathf.Min(i, definition.surfaces.Length - 1)]);
                AddRenderer(root, definition.mergedMesh, shared, castShadows);
                return root;
            }

            for (int i = 0; i < definition.partMeshes.Length; i++)
            {
                var part = new GameObject(PartNames[i]);
                part.transform.SetParent(root.transform, false);
                AddRenderer(part, definition.partMeshes[i], new[] { GetMaterial(definition.surfaces[i]) }, castShadows);
            }
            return root;
        }

        /// <summary>
        /// 도구를 쥔 손과 팔을 만든다. 손 모델의 원점이 쥐는 지점이라 위치와 배율을 따로 맞추지 않는다.
        /// 콜라이더와 그림자는 없다. 모델을 아직 못 읽었으면 null이다.
        /// </summary>
        public static GameObject CreateHand(Definition definition, Transform parent)
        {
            if (definition == null || string.IsNullOrEmpty(definition.handName))
                return null;

            if (!hands.TryGetValue(definition.handName, out HandAsset asset))
            {
                asset = new HandAsset();
                hands.Add(definition.handName, asset);
            }

            if (asset.mesh == null)
            {
                // 실패해도 기억하지 않는다. 부르는 쪽(HeldToolView)이 다음에 다시 시도한다.
                var model = Resources.Load<GameObject>("Models/" + definition.handName);
                MeshFilter filter = model != null ? model.GetComponentInChildren<MeshFilter>(true) : null;
                asset.mesh = filter != null ? filter.sharedMesh : null;
                if (asset.mesh == null)
                    return null;
            }
            if (asset.material == null)
                asset.material = BuildPieceVisualBuilder.CreateSurfaceMaterial(Color.white, definition.handName, Vector2.one, 0f, 0.28f);

            var arm = new GameObject("Arm_" + definition.handName);
            arm.transform.SetParent(parent, false);
            AddRenderer(arm, asset.mesh, new[] { asset.material }, false);
            return arm;
        }

        /// <summary>메시 하나를 그리는 렌더러를 붙인다.</summary>
        private static void AddRenderer(GameObject go, Mesh mesh, Material[] sharedMaterials, bool castShadows)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = sharedMaterials;
            renderer.shadowCastingMode = castShadows
                ? UnityEngine.Rendering.ShadowCastingMode.On
                : UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>메시가 준비됐는지 확인하고, 없으면 이번 프레임에 한 번 읽어 본다.</summary>
        private static bool EnsureMeshes(Definition definition)
        {
            if (ResourceVisualLibrary.IsMultiPartModelComplete(definition.mergedMesh, definition.partMeshes))
                return true;
            if (definition.lastProbeFrame == Time.frameCount)
                return false;

            definition.lastProbeFrame = Time.frameCount;
            return ResourceVisualLibrary.TryLoadMultiPartModel("Models/" + definition.modelName, PartNames,
                definition.partMeshes, ref definition.mergedMesh);
        }

        /// <summary>종류별 공유 머티리얼을 돌려준다. 처음 쓸 때 한 번만 만든다.</summary>
        private static Material GetMaterial(Surface surface)
        {
            int index = (int)surface;
            if (materials[index] == null)
                materials[index] = CreateMaterial(surface);
            return materials[index];
        }

        /// <summary>재질 종류별 색, 텍스처, 금속성, 매끈함.</summary>
        private static Material CreateMaterial(Surface surface)
        {
            Vector2 tiling = Vector2.one;
            switch (surface)
            {
                case Surface.Bamboo:
                    return BuildPieceVisualBuilder.CreateSurfaceMaterial(new Color(0.78f, 0.66f, 0.40f), "bamboo", tiling, 0f, 0.30f);
                // 금속성이 높으면 하늘빛을 그대로 비춰 날이 하얗거나 파랗게 보인다. 바탕을 중간 회색으로 두고 반만 비춘다
                case Surface.Iron:
                    return BuildPieceVisualBuilder.CreateSurfaceMaterial(new Color(0.72f, 0.70f, 0.68f), "tool_steel", tiling, 0.50f, 0.42f);
                case Surface.Steel:
                    return BuildPieceVisualBuilder.CreateSurfaceMaterial(new Color(0.84f, 0.83f, 0.81f), "tool_steel", tiling, 0.55f, 0.50f);
                case Surface.Stone:
                    return BuildPieceVisualBuilder.CreateSurfaceMaterial(new Color(0.60f, 0.59f, 0.57f), "rock", tiling, 0f, 0.15f);
                case Surface.Obsidian:
                    return BuildPieceVisualBuilder.CreateSurfaceMaterial(new Color(0.12f, 0.11f, 0.15f), "noise", tiling, 0f, 0.85f);
                case Surface.Rope:
                    return BuildPieceVisualBuilder.CreateSurfaceMaterial(BuildPieceVisualBuilder.LashingRope, "noise", tiling, 0f, 0.12f);
                case Surface.Grip:
                    return BuildPieceVisualBuilder.CreateSurfaceMaterial(new Color(0.24f, 0.28f, 0.32f), "noise", tiling, 0f, 0.25f);
                default:
                    return BuildPieceVisualBuilder.CreateSurfaceMaterial(StructureVisualBuilder.Driftwood, "wood", tiling, 0f, 0.20f);
            }
        }
    }
}
