using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace MakeGame.Systems
{
    /// <summary>
    /// 메인 카메라에 SMAA(고품질)와 디더링을 켠다. 씬의 카메라는 안티앨리어싱이 꺼져 있고 MSAA도 1이라
    /// 야자잎, 난간, 수평선 가장자리가 계단처럼 보였다. 씬을 고치지 않고 런타임에 설정한다.
    ///
    /// 후처리(AtmospherePostFX)와 파일을 나눈 이유는 담당이 다르기 때문이다. SMAA는 카메라의
    /// renderPostProcessing이 켜져 있어야 동작하는데, 그 값은 AtmospherePostFX가 켠다.
    /// TAA가 아니라 SMAA인 이유: 바다와 풀은 정점을 셰이더에서 움직여 움직임 벡터가 없으므로 TAA면 번진다.
    /// </summary>
    public class CameraAntiAliasing : MonoBehaviour
    {
        private Camera configuredCamera;
        private int configuredVersion;

        /// <summary>게임이 시작되면 씬 전환에도 남는 오브젝트 하나를 만든다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            var go = new GameObject("CameraAntiAliasing");
            DontDestroyOnLoad(go);
            go.AddComponent<CameraAntiAliasing>();
        }

        /// <summary>
        /// 설정한 카메라가 살아 있으면 아무것도 하지 않는다. 씬이 바뀌어 카메라가 새로 생기면 다시 설정한다.
        /// </summary>
        private void LateUpdate()
        {
            if (configuredCamera != null && configuredVersion == GraphicsLevel.Version)
                return;

            Camera camera = Camera.main;
            if (camera == null)
                return;

            var cameraData = camera.GetUniversalAdditionalCameraData();
            if (cameraData == null)
                return;

            cameraData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            cameraData.antialiasingQuality = GraphicsLevel.Low ? AntialiasingQuality.Low : AntialiasingQuality.High;
            // 하늘과 안개의 부드러운 그라데이션에 생기는 띠를 없앤다.
            cameraData.dithering = true;
            configuredCamera = camera;
            configuredVersion = GraphicsLevel.Version;
        }
    }
}
