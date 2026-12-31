using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace MakeGame.Systems
{
    /// <summary>
    /// 물과 젖은 표면에 비치는 하늘(환경 반사 큐브맵)을 직접 그려 넣는다.
    ///
    /// 왜 DynamicGI.UpdateEnvironment에 맡기지 않나: 실제 촬영에서 노을과 밤의 바다에도 희푸른 낮 하늘이
    /// 비쳤다. 시각을 바꾸고 75프레임을 기다린 장면들이라 갱신이 늦은 것이 아니라 반영되지 않은 것이다.
    /// 여기서는 MGSky와 같은 계산(MGSkyCore)을 큐브맵 여섯 면에 그리고, URP가 카메라마다 넣는 전역값을
    /// 그 뒤에 덮어쓴다. 128px 여섯 면이라 비용은 화면 한 장의 5% 정도이고 하늘이 변했을 때만 그린다.
    ///
    /// DayNightCycle이 자기 오브젝트에 붙이고 하늘 값을 정한 뒤 Refresh를 부른다.
    /// </summary>
    public class SkyReflection : MonoBehaviour
    {
        private const int FaceSize = 128;

        private static readonly int FaceId = Shader.PropertyToID("_MG_EnvFace");
        private static readonly int CubeId = Shader.PropertyToID("_GlossyEnvironmentCubeMap");
        private static readonly int CubeHdrId = Shader.PropertyToID("_GlossyEnvironmentCubeMap_HDR");

        private Material material;
        private RenderTexture cube;
        private CommandBuffer commands;
        private MaterialPropertyBlock faceBlock;
        private BindPass bindPass;
        private bool drawn;
        private float drawnSunAngle;
        private float drawnRain;

        /// <summary>카메라가 그려지기 직전에 반사 텍스처를 바꿔 끼울 기회를 얻는다.</summary>
        private void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += EnqueuePass;
        }

        /// <summary>구독을 푼다.</summary>
        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= EnqueuePass;
        }

        /// <summary>만든 것을 지운다. 파괴된 텍스처를 씬 설정이 가리키지 않게 먼저 되돌린다.</summary>
        private void OnDestroy()
        {
            if (cube != null && RenderSettings.customReflectionTexture == cube)
            {
                RenderSettings.customReflectionTexture = null;
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            }

            if (material != null) Destroy(material);
            if (cube != null)
            {
                cube.Release();
                Destroy(cube);
            }
            if (commands != null) commands.Release();
        }

        /// <summary>
        /// 해가 1도 넘게 움직였거나 비 세기가 변했을 때 하늘을 다시 그린다. 비는 해와 상관없이 하늘을
        /// 회색으로 바꾸므로 각도만 보면 비 오는 바다에 맑은 하늘이 남는다.
        /// 셰이더가 없으면 false를 돌려주고, 부르는 쪽이 예전 방식으로 갱신한다.
        /// </summary>
        public bool Refresh(Material sky, float sunAngle, float rain)
        {
            if (sky == null || !EnsureResources())
                return false;

            // 창 전환 등으로 렌더 텍스처 내용이 사라졌으면(IsCreated = false) 변화가 없어도 다시 그린다.
            if (drawn && cube.IsCreated() && Mathf.Abs(Mathf.DeltaAngle(drawnSunAngle, sunAngle)) < 1f
                && Mathf.Abs(drawnRain - rain) < 0.05f && (rain > 0f) == (drawnRain > 0f))
                return true;

            if (!cube.IsCreated())
                cube.Create();

            material.CopyPropertiesFromMaterial(sky);
            commands.Clear();
            for (int face = 0; face < 6; face++)
            {
                commands.SetRenderTarget(new RenderTargetIdentifier(cube, 0, (CubemapFace)face));
                faceBlock.SetVector(FaceId, new Vector4(face, 1f / FaceSize, 0f, 0f));
                commands.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3, 1, faceBlock);
            }
            commands.GenerateMips(cube); // 거친 표면은 작은 밉을 읽어 흐린 반사가 된다
            Graphics.ExecuteCommandBuffer(commands);

            // 전역값을 덮어쓰는 것과 별도로 씬 설정에도 넣는다. 오브젝트별 프로브를 읽는 재질이 이쪽을 본다.
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = cube;

            drawn = true;
            drawnSunAngle = sunAngle;
            drawnRain = rain;
            return true;
        }

        /// <summary>셰이더, 머티리얼, 큐브맵을 처음 한 번 만든다. 실패를 캐시하지 않고 가끔 다시 찾는다.</summary>
        private bool EnsureResources()
        {
            if (material != null)
                return true;
            if (drawn == false && Time.frameCount % 30 != 0 && commands != null)
                return false;

            if (commands == null)
                commands = new CommandBuffer { name = "MG Sky Reflection" };

            Shader shader = Resources.Load<Shader>("Shaders/MGSkyEnv");
            if (shader == null || !shader.isSupported)
                return false;

            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            faceBlock = new MaterialPropertyBlock();
            cube = new RenderTexture(FaceSize, FaceSize, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = "MG_SkyReflection",
                dimension = TextureDimension.Cube,
                useMipMap = true,
                autoGenerateMips = false,
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            cube.Create();
            return true;
        }

        /// <summary>이 카메라에 반사 교체 패스를 등록한다.</summary>
        private void EnqueuePass(ScriptableRenderContext context, Camera cam)
        {
            if (!drawn || cube == null || !cube.IsCreated())
                return;

            var data = cam.GetUniversalAdditionalCameraData();
            if (data == null || data.scriptableRenderer == null)
                return;

            if (bindPass == null)
                bindPass = new BindPass();
            bindPass.Setup(cube);
            data.scriptableRenderer.EnqueuePass(bindPass);
        }

        /// <summary>URP가 카메라 준비 단계에서 넣은 환경 큐브맵 전역값을 우리 것으로 바꾼다. 그리는 것은 없다.</summary>
        private class BindPass : ScriptableRenderPass
        {
            private RenderTexture source;

            private class PassData
            {
                public RenderTexture cube;
            }

            /// <summary>모든 그리기보다 앞에 둔다.</summary>
            public BindPass()
            {
                renderPassEvent = RenderPassEvent.BeforeRendering;
                profilingSampler = new ProfilingSampler("MG Sky Reflection Bind");
            }

            /// <summary>이번 프레임에 쓸 큐브맵을 받는다.</summary>
            public void Setup(RenderTexture texture)
            {
                source = texture;
            }

            /// <summary>전역 텍스처와 HDR 해독값을 넣는 패스를 렌더 그래프에 기록한다.</summary>
            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                using (var builder = renderGraph.AddUnsafePass<PassData>("MG Sky Reflection Bind", out var data, profilingSampler))
                {
                    data.cube = source;
                    builder.AllowPassCulling(false);
                    builder.AllowGlobalStateModification(true);
                    builder.SetRenderFunc((PassData d, UnsafeGraphContext ctx) =>
                    {
                        CommandBuffer cmd = CommandBufferHelpers.GetNativeCommandBuffer(ctx.cmd);
                        cmd.SetGlobalTexture(CubeId, d.cube);
                        // 반정밀도 실수로 그린 값이라 해독이 필요 없다(배율 1, 지수 1, 알파 무시).
                        cmd.SetGlobalVector(CubeHdrId, new Vector4(1f, 1f, 0f, 0f));
                    });
                }
            }
        }
    }
}
