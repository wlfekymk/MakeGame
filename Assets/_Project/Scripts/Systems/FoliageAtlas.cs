using System.Collections.Generic;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 잎 아틀라스(Textures/foliage_atlas, Tools/textures/foliage_atlas.py가 그린다)를 쓰는 머티리얼 창고.
    /// 야자, 대나무, 활엽수, 덤불, 숲 바닥 식물이 텍스처 한 벌을 나눠 쓰고, 흔들림 반지름처럼 셰이더 값이
    /// 다른 종류끼리만 머티리얼이 갈린다. 셰이더나 텍스처를 못 찾으면 null을 돌려주고 그 실패를 기억하지
    /// 않는다(다음 호출에서 다시 찾는다).
    /// 재질을 실행 중에 만들므로 빌드가 인스턴싱 변형을 빼지 않게 Materials/MGFoliageKeeper가 대신 붙들어 둔다.
    /// </summary>
    public static class FoliageAtlas
    {
        private static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();

        /// <summary>도메인 리로드를 끈 플레이 모드에서 이전 실행의 머티리얼이 남지 않게 비운다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            materials.Clear();
        }

        /// <param name="key">종류 이름. 같은 이름은 같은 머티리얼을 받는다.</param>
        /// <param name="tint">아틀라스 색에 곱하는 색. 흰색이 원래 색이다.</param>
        /// <param name="flutterRadius">밑동에서 잎끝까지의 거리(m).</param>
        /// <param name="flutterAmplitude">바람 세기 1에서 잎끝이 떨리는 폭(m).</param>
        /// <param name="translucency">역광에서 비치는 세기.</param>
        /// <param name="fadeEnd">줄어들며 사라지는 거리(m). 0이면 끈다.</param>
        /// <param name="rootShade">밑동이 어두워지는 높이(m).</param>
        /// <param name="atlasName">Textures 안의 잎 그림 이름. 노멀은 뒤에 _n을 붙여 찾는다.</param>
        public static Material Get(string key, Color tint, float flutterRadius, float flutterAmplitude,
            float translucency, float fadeEnd = 0f, float rootShade = 0.6f, string atlasName = "foliage_atlas")
        {
            if (materials.TryGetValue(key, out Material cached) && cached != null)
                return cached;

            var shader = Resources.Load<Shader>("Shaders/MGFoliage");
            var atlas = Resources.Load<Texture2D>("Textures/" + atlasName);
            if (shader == null || atlas == null)
                return null;

            var material = new Material(shader) { name = "MGFoliageAtlas_" + key, enableInstancing = true };
            material.SetTexture("_BaseMap", atlas);
            var normal = Resources.Load<Texture2D>("Textures/" + atlasName + "_n");
            if (normal != null)
                material.SetTexture("_BumpMap", normal);
            material.SetFloat("_BumpScale", 0.7f);
            material.SetColor("_BaseColor", tint);
            material.SetFloat("_Smoothness", StructureVisualBuilder.DefaultSmoothness);
            material.SetFloat("_FlutterRadius", flutterRadius);
            material.SetFloat("_FlutterAmplitude", flutterAmplitude);
            material.SetFloat("_Translucency", translucency);
            material.SetFloat("_Cutoff", 0.45f);
            material.SetFloat("_LeafFlatten", 0f); // 칸마다 다른 잎이라 높은 밉과 섞으면 옆 칸 색이 번진다
            material.SetFloat("_FadeEnd", fadeEnd);
            material.SetFloat("_RootShade", rootShade);
            material.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);

            materials[key] = material;
            SurfaceWetness.Register(material, SurfaceWetness.LeafDarken); // 값을 다 정한 뒤에 올려야 이 값이 "마른 값"이 된다
            return material;
        }
    }
}
