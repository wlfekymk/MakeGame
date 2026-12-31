using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 건축 부품 모델(Resources/Models/build_*.obj)의 메시와 재질을 한 번만 읽어 나눠 준다.
    /// 재질 등급이 오르면 색만이 아니라 구조가 바뀐다: 널벽과 이엉, 쌓은 돌과 돌기와, 리벳 강판과 골함석, 대리석 판과 몰딩.
    ///
    /// 모델은 Tools/blender/units/buildparts.py가, 그림은 Tools/textures/make_building_atlas.py가 만든다.
    /// 색과 때가 모두 그림에 들어 있어 머티리얼 색은 흰색이다. 부품 하나가 렌더러 하나이고, 재질은 프로세스 전체에서 8개다.
    /// </summary>
    public static class BuildPieceModels
    {
        /// <summary>부품 모델 하나. materials는 서브메시 순서와 같다.</summary>
        public sealed class Entry
        {
            public Mesh mesh;
            /// <summary>먼 거리용 메시. 가까운 모델이 이미 가벼운 부품은 null이다. 서브메시 순서는 mesh와 같다.</summary>
            public Mesh farMesh;
            public Material[] materials;
            internal int lastProbeFrame = -1;
        }

        private static readonly string[] TierNames = { "wood", "stone", "steel", "marble" };

        // 부품마다 모델 넷(등급 1~4)의 서브메시 재질. a, b = 그 등급의 텍스처, w = 나무.
        // buildparts.py를 고치면 끝에 출력되는 표와 맞출 것.
        private static readonly string[] FloorSlots = { "w", "b", "b", "b" };
        private static readonly string[] WallSlots = { "w", "a", "a", "a" };
        private static readonly string[] StairSlots = { "w", "ab", "ab", "ab" };
        private static readonly string[] RoofSlots = { "w", "abw", "a", "a" };
        private static readonly string[] ChestSlots = { "w", "w", "w", "w" };

        /// <summary>
        /// 재료를 고른 1단계 부품의 파일 이름 끝과 재질. r = build_reed(대나무, 엮은 야자잎, 돛천).
        /// Tools/blender/units/buildstyles.py의 출력과 맞출 것. 돌·강철·대리석은 등급 모델을 쓰므로 여기 없다.
        /// </summary>
        private static string StyleSlots(BuildPieceStyle style, out string styleName)
        {
            switch (style)
            {
                case BuildPieceStyle.Bamboo: styleName = "bamboo"; return "r";
                case BuildPieceStyle.Log: styleName = "log"; return "w";
                case BuildPieceStyle.Leaf: styleName = "leaf"; return "r";
                case BuildPieceStyle.Cloth: styleName = "cloth"; return "rw";
                case BuildPieceStyle.Board: styleName = "board"; return "w";
                default: styleName = null; return null;
            }
        }

        private static readonly System.Collections.Generic.Dictionary<int, Entry> entries =
            new System.Collections.Generic.Dictionary<int, Entry>();
        private static readonly System.Collections.Generic.Dictionary<string, Material> materials =
            new System.Collections.Generic.Dictionary<string, Material>();

        /// <summary>도메인 리로드를 끈 플레이에서 이전 실행의 파괴된 참조를 비운다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            entries.Clear();
            materials.Clear();
        }

        /// <summary>
        /// 부품 모델을 돌려준다. level은 1~4이고, 상자는 크기 등급, 나머지는 재질 등급이다.
        /// 모델을 읽지 못하면 null이며, 실패를 기억하지 않고 다음 프레임에 다시 시도할 수 있다.
        /// </summary>
        public static Entry Get(BuildPieceType type, int level)
        {
            return Get(type, level, BuildPieceStyle.Basic);
        }

        /// <summary>재료까지 정해 부품 모델을 돌려준다. 재료의 모양은 1단계에만 있고, 등급이 오르면 등급 모델이 된다.</summary>
        public static Entry Get(BuildPieceType type, int level, BuildPieceStyle style)
        {
            string[] slots = SlotsOf(type, out string pieceName);
            if (slots == null)
                return null;

            level = Mathf.Clamp(level, 1, slots.Length);
            string styleLetters = level == 1 ? StyleSlots(BuildPieceCatalog.ClampStyle(type, (int)style), out string styleName) : StyleSlots(BuildPieceStyle.Basic, out styleName);
            int key = ((int)type * 8 + level) * 16 + (styleLetters != null ? (int)style : 0);
            if (!entries.TryGetValue(key, out Entry entry))
            {
                entry = new Entry();
                entries.Add(key, entry);
            }

            if (entry.mesh == null)
            {
                if (entry.lastProbeFrame == Time.frameCount)
                    return null;
                entry.lastProbeFrame = Time.frameCount;

                string path = "Models/build_" + pieceName + "_" + (styleName ?? level.ToString());
                entry.mesh = LoadMesh(path);
                if (entry.mesh == null)
                    return null;
                entry.farMesh = LoadMesh(path + "_far");
            }

            if (entry.materials == null || entry.materials[0] == null)
            {
                string letters = styleLetters ?? slots[level - 1];
                entry.materials = new Material[letters.Length];
                for (int i = 0; i < letters.Length; i++)
                    entry.materials[i] = GetMaterial(letters[i], level);
            }
            return entry;
        }

        /// <summary>Resources의 OBJ에서 메시 하나를 꺼낸다. 없으면 null.</summary>
        internal static Mesh LoadMesh(string path)
        {
            var model = Resources.Load<GameObject>(path);
            MeshFilter filter = model != null ? model.GetComponentInChildren<MeshFilter>(true) : null;
            return filter != null ? filter.sharedMesh : null;
        }

        /// <summary>부품 종류의 파일 이름과 재질 표. 모델이 없는 종류면 null.</summary>
        private static string[] SlotsOf(BuildPieceType type, out string pieceName)
        {
            switch (type)
            {
                case BuildPieceType.Floor: pieceName = "floor"; return FloorSlots;
                case BuildPieceType.Wall: pieceName = "wall"; return WallSlots;
                case BuildPieceType.Doorway: pieceName = "doorway"; return WallSlots;
                case BuildPieceType.Window: pieceName = "window"; return WallSlots;
                case BuildPieceType.Stair: pieceName = "stair"; return StairSlots;
                case BuildPieceType.Roof: pieceName = "roof"; return RoofSlots;
                case BuildPieceType.Chest: pieceName = "chest"; return ChestSlots;
                default: pieceName = null; return null;
            }
        }

        /// <summary>텍스처 한 벌에 머티리얼 하나. 모든 부품이 공유하고, 시설(StationModels)도 나무와 돌을 여기서 받는다.</summary>
        internal static Material GetMaterial(char letter, int level)
        {
            string tier = letter == 'w' || letter == 'r' ? TierNames[0] : TierNames[level - 1];
            string textureName = letter == 'w' ? "build_wood" : letter == 'r' ? "build_reed" : "build_" + tier + "_" + letter;
            if (materials.TryGetValue(textureName, out Material material) && material != null)
                return material;

            float metallic = 0f;
            float smoothness = 0.18f;
            switch (tier)
            {
                case "stone": smoothness = 0.14f; break;
                case "steel": metallic = 0.50f; smoothness = 0.40f; break;  // 더 올리면 녹까지 거울처럼 비친다
                case "marble": smoothness = 0.46f; break;
            }

            material = BuildPieceVisualBuilder.CreateSurfaceMaterial(Color.white, textureName, Vector2.one, metallic, smoothness);
            materials[textureName] = material;
            return material;
        }
    }
}
