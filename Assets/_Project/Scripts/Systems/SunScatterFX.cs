using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace MakeGame.Systems
{
    /// <summary>
    /// 해 쪽 대기의 빛 번짐과 나무 사이 빛줄기를 후처리 직전에 화면 전체에 더한다(MGSunScatter 셰이더).
    ///
    /// 렌더러 에셋에 기능을 추가하지 않고 beginCameraRendering에서 메인 카메라에만 패스를 넣는다.
    /// 이 프로젝트의 다른 연출처럼 씬과 에셋을 고치지 않는 방식이고, 끌 때는 이 컴포넌트만 끄면 된다.
    ///
    /// 해의 방향과 색은 DayNightCycle, 구름 양은 SkySystem, 비는 WeatherSystem에서 읽기만 한다.
    /// 수중에서는 그리지 않는다. 물속 빛줄기는 UnderwaterVisuals의 몫이다.
    /// </summary>
    public class SunScatterFX : MonoBehaviour
    {
        [Tooltip("한낮의 산란 세기. 낮에는 거의 안 보일 만큼 약해야 화면이 뿌옇게 뜨지 않는다.")]
        public float scatterDay = 0.08f;

        [Tooltip("노을 정점의 산란 세기.")]
        public float scatterGolden = 0.42f;

        [Tooltip("거리 밀도(1/m). 0.0014면 500m에서 절반이 찬다.")]
        public float scatterDensity = 0.0014f;

        [Tooltip("숲 속 빛줄기 세기. 해가 높을 때 나무 그늘 아래에서만 보인다. 0이면 패스를 돌리지 않는다.")]
        public float forestShaft = 0.28f;

        [Tooltip("노을 정점의 빛줄기 세기.")]
        public float shaftGolden = 0.38f;

        private static readonly int SunDirId = Shader.PropertyToID("_MG_ScatterSunDir");
        private static readonly int ColorId = Shader.PropertyToID("_MG_ScatterColor");
        private static readonly int ParamsId = Shader.PropertyToID("_MG_ScatterParams");

        private Material material;
        private ScatterPass pass;
        private Camera targetCamera;
        private DayNightCycle dayNight;
        private bool wantDraw;
        private bool wantShafts;
        private bool wantForest;

        /// <summary>씬이 로드될 때마다 하나를 만든다(DayNightCycle.Bootstrap과 같은 규칙).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Bootstrap()
        {
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                if (FindAnyObjectByType<SunScatterFX>() != null)
                    return;

                var go = new GameObject("SunScatterFX");
                go.AddComponent<SunScatterFX>();
            };
        }

        /// <summary>구독은 OnEnable/OnDisable 짝으로 둔다. 도메인 리로드 뒤에도 다시 구독된다.</summary>
        private void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += EnqueuePass;
        }

        /// <summary>구독을 푼다. 남겨 두면 파괴된 오브젝트로 콜백이 온다.</summary>
        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= EnqueuePass;
        }

        /// <summary>런타임에 만든 머티리얼을 지운다.</summary>
        private void OnDestroy()
        {
            if (material != null)
                Destroy(material);
        }

        /// <summary>
        /// 이번 프레임의 산란 세기를 정한다. LateUpdate인 이유는 DayNightCycle.Update가 기록한
        /// 해 방향과 색을 같은 프레임에 읽기 위해서다.
        /// </summary>
        private void LateUpdate()
        {
            wantDraw = false;

            if (targetCamera == null)
                targetCamera = Camera.main;
            if (dayNight == null && Time.frameCount % 30 == 0)
                dayNight = FindAnyObjectByType<DayNightCycle>();
            if (targetCamera == null || dayNight == null || !EnsureMaterial())
                return;

            // 수중 안개(UnderwaterAmbience)와 같은 기준인 "보이는 수면"으로 판정한다.
            Vector3 cameraPosition = targetCamera.transform.position;
            float surfaceY = OceanWaves.VisualSurfaceY(cameraPosition, OceanWaves.SeaLevel);
            if (cameraPosition.y < surfaceY)
                return;

            // 해가 지평선에 걸치면 약해지고, 완전히 지면 0이 된다.
            Vector3 sunDir = dayNight.SunDirection;
            float sunUp = Mathf.InverseLerp(-0.06f, 0.05f, sunDir.y);
            var weather = WeatherSystem.Active;
            float rain = weather != null ? Mathf.Clamp01(weather.RainIntensity01) : 0f;
            float open = sunUp * (1f - rain) * (1f - 0.6f * Mathf.Clamp01(SkySystem.Coverage01));
            if (open <= 0.002f)
                return;

            float golden = dayNight.GoldenHour01;
            // 파도 골에서는 카메라가 평균 해수면보다 낮을 수 있다. 그때 평균을 넘기면 셰이더의 바다까지
            // 거리가 음수가 되어 수평선 아래 산란이 끊기므로, 둘 중 낮은 쪽을 넘긴다.
            float scatterSeaY = Mathf.Min(OceanWaves.SeaLevel, surfaceY);
            material.SetVector(SunDirId, new Vector4(sunDir.x, sunDir.y, sunDir.z, scatterSeaY));
            material.SetVector(ColorId, dayNight.SunScatterColor.linear);
            // 노을에는 화면 속 해에서 퍼지는 줄기, 해가 높을 때는 숲 지붕 사이로 드는 줄기를 쓴다.
            // 세기가 0이 되는 지점에서 바꾸므로 갈아타는 순간이 보이지 않고, 두 패스가 함께 돌지 않는다.
            float shaft = shaftGolden * Mathf.InverseLerp(0.35f, 0.75f, golden) * open;
            wantShafts = shaft > 0.004f;
            // 숲 빛줄기는 점마다 해 그림자를 여러 번 읽는다. 낮음 단계에서는 뺀다.
            float forest = wantShafts || GraphicsLevel.Low ? 0f : forestShaft * Mathf.InverseLerp(0.33f, 0.15f, golden) * open
                * Mathf.InverseLerp(0.08f, 0.25f, sunDir.y);
            wantForest = forest > 0.004f;
            material.SetVector(ParamsId, new Vector4(
                Mathf.Lerp(scatterDay, scatterGolden, golden) * open,
                Mathf.Max(0f, scatterDensity),
                wantShafts ? shaft : 0f,
                wantForest ? forest : 0f));
            wantDraw = true;
        }

        /// <summary>셰이더를 못 찾으면 아무것도 그리지 않는다. 실패를 캐시하지 않고 가끔 다시 찾는다.</summary>
        private bool EnsureMaterial()
        {
            if (material != null)
                return true;
            if (Time.frameCount % 60 != 0)
                return false;

            Shader shader = Resources.Load<Shader>("Shaders/MGSunScatter");
            if (shader == null || !shader.isSupported)
                return false;

            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            return true;
        }

        /// <summary>게임 카메라가 그려지기 직전에, 이번 프레임에 그릴 것이 있으면 패스를 등록한다.</summary>
        private void EnqueuePass(ScriptableRenderContext context, Camera cam)
        {
            if (!wantDraw || material == null || cam != targetCamera)
                return;

            var data = cam.GetUniversalAdditionalCameraData();
            if (data == null || data.scriptableRenderer == null)
                return;

            if (pass == null)
                pass = new ScatterPass();
            pass.Setup(material, wantShafts, wantForest);
            data.scriptableRenderer.EnqueuePass(pass);
        }

        /// <summary>
        /// 빛줄기를 절반 해상도에 그린 뒤(필요할 때만), 산란과 함께 카메라 색 버퍼에 더한다.
        /// </summary>
        private class ScatterPass : ScriptableRenderPass
        {
            private static readonly int ShaftTexId = Shader.PropertyToID("_MG_ShaftTex");
            private static readonly int ShaftTexelId = Shader.PropertyToID("_MG_ShaftTexel");

            private Material passMaterial;
            private bool drawShafts;
            private bool drawForest;

            private class PassData
            {
                public Material material;
                public TextureHandle shafts;
                public Vector4 texel;
                public int passIndex;
            }

            /// <summary>후처리 직전에 그리도록 순서를 정하고 깊이 텍스처를 요청한다.</summary>
            public ScatterPass()
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
                profilingSampler = new ProfilingSampler("MG Sun Scatter");
                ConfigureInput(ScriptableRenderPassInput.Depth);
            }

            /// <summary>이번 프레임에 쓸 머티리얼과 빛줄기 여부를 받는다.</summary>
            public void Setup(Material source, bool shafts, bool forest)
            {
                passMaterial = source;
                drawShafts = shafts;
                drawForest = forest;
            }

            /// <summary>빛줄기(절반 해상도)와 산란 합성 패스를 렌더 그래프에 기록한다.</summary>
            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                var cameraData = frameData.Get<UniversalCameraData>();
                if (passMaterial == null || !resources.cameraDepthTexture.IsValid())
                    return;

                TextureHandle shafts = TextureHandle.nullHandle;
                // 숲 빛줄기는 해 그림자 맵을 읽는다. 그림자를 그리지 않은 프레임에는 건너뛴다.
                TextureHandle shadowMap = resources.mainShadowsTexture;
                bool forest = drawForest && shadowMap.IsValid();
                Vector4 texel = Vector4.zero;
                if (drawShafts || forest)
                {
                    var desc = cameraData.cameraTargetDescriptor;
                    desc.width = Mathf.Max(1, desc.width / 2);
                    desc.height = Mathf.Max(1, desc.height / 2);
                    desc.msaaSamples = 1;
                    desc.depthStencilFormat = UnityEngine.Experimental.Rendering.GraphicsFormat.None;
                    desc.graphicsFormat = UnityEngine.Experimental.Rendering.GraphicsFormat.R8_UNorm;
                    shafts = UniversalRenderer.CreateRenderGraphTexture(
                        renderGraph, desc, "_MG_ShaftTex", false, FilterMode.Bilinear, TextureWrapMode.Clamp);

                    using (var builder = renderGraph.AddRasterRenderPass<PassData>("MG Sun Shafts", out var data, profilingSampler))
                    {
                        data.material = passMaterial;
                        texel = new Vector4(1f / desc.width, 1f / desc.height, 0f, 0f);
                        data.texel = texel;
                        data.passIndex = forest ? 2 : 0;
                        if (forest)
                            builder.UseTexture(shadowMap);
                        builder.UseTexture(resources.cameraDepthTexture);
                        builder.SetRenderAttachment(shafts, 0, AccessFlags.Write);
                        builder.SetRenderFunc((PassData d, RasterGraphContext ctx) =>
                        {
                            d.material.SetVector(ShaftTexelId, d.texel);
                            ctx.cmd.DrawProcedural(Matrix4x4.identity, d.material, d.passIndex, MeshTopology.Triangles, 3, 1);
                        });
                    }
                }

                using (var builder = renderGraph.AddRasterRenderPass<PassData>("MG Sun Scatter", out var data, profilingSampler))
                {
                    data.material = passMaterial;
                    data.shafts = shafts;
                    builder.UseTexture(resources.cameraDepthTexture);
                    if (shafts.IsValid())
                        builder.UseTexture(shafts);
                    builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                    builder.SetRenderFunc((PassData d, RasterGraphContext ctx) =>
                    {
                        // 빛줄기를 그리지 못한 프레임에는 옛 텍스처 대신 검은 텍스처를 읽게 한다.
                        if (d.shafts.IsValid())
                            d.material.SetTexture(ShaftTexId, d.shafts);
                        else
                            d.material.SetTexture(ShaftTexId, Texture2D.blackTexture);
                        ctx.cmd.DrawProcedural(Matrix4x4.identity, d.material, 1, MeshTopology.Triangles, 3, 1);
                    });
                }
            }
        }
    }
}
