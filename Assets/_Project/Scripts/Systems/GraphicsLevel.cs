using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>그래픽 단계. 정수로 PlayerPrefs에 저장되므로 값을 바꾸지 말고 끝에만 추가한다.</summary>
    public enum GraphicsQuality
    {
        High = 0,
        Low = 1,
    }

    /// <summary>
    /// 그래픽 단계(높음/낮음)를 실제 그리기에 적용한다. 고른 값은 GameSettings.Graphics가 저장한다.
    ///
    /// 해상도 배율과 그림자처럼 URP가 정하는 것은 QualitySettings의 "Low" 단계가 가리키는 Assets/Settings/Low_RPAsset에 있다.
    /// 구석 그늘(SSAO)은 높음과 같은 PC_Renderer를 쓴다. 불투명한 것을 다 그린 뒤 깊이만으로 계산하면 더 가볍지만,
    /// 모래에 점무늬와 줄이 생기고 가는 풀잎이 검게 물든다. 실행 중에 PC_RPAsset을 고치지 않는 까닭은 둘이다. 편집기에서는
    /// 바꾼 값이 에셋에 남고, 빌드에서는 어느 에셋도 쓰지 않는 셰이더 변형이 빠져 있다.
    /// 코드가 직접 그리는 것(풀, 나무, 바닥 식물)은 아래 값을 읽어 줄인다. 높음에서는 모두 예전 값 그대로다.
    /// </summary>
    public static class GraphicsLevel
    {
        /// <summary>높음 단계의 lodBias. 거리별 모델의 전환 거리를 이 값으로 정해 두어야 낮음에서 실제로 짧아진다.</summary>
        public const float HighLodBias = 2f;

        private const string HighName = "PC";
        private const string LowName = "Low";

        private static int startLevel = -1;

        /// <summary>지금 낮음 단계로 그리고 있는가.</summary>
        public static bool Low { get; private set; }

        /// <summary>단계가 바뀔 때마다 늘어난다. 고른 목록을 붙들고 있는 쪽이 다시 고를 때를 안다.</summary>
        public static int Version { get; private set; }

        /// <summary>바닥 식물이 보이는 거리에 곱하는 값.</summary>
        public static float PlantReach => Low ? 0.7f : 1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Bootstrap()
        {
            Low = false;
            Version = 0;
            startLevel = QualitySettings.GetQualityLevel();
            GameSettings.Changed += ApplySaved;
            Application.quitting -= Restore;
            Application.quitting += Restore;
            ApplySaved();
        }

        private static void ApplySaved()
        {
            Use(GameSettings.Graphics);
        }

        /// <summary>단계를 적용한다. 저장하지 않으므로 측정 도구가 사용자의 설정을 바꾸지 않고 두 단계를 잴 수 있다.</summary>
        public static void Use(GraphicsQuality quality)
        {
            bool low = quality == GraphicsQuality.Low;
            if (low == Low)
                return;

            Low = low;
            Version++;
            int level = System.Array.IndexOf(QualitySettings.names, low ? LowName : HighName);
            if (level < 0)
                level = startLevel; // 그 단계가 없는 빌드(모바일)에서는 처음 단계에 머문다
            if (level != QualitySettings.GetQualityLevel())
                QualitySettings.SetQualityLevel(level, true);
        }

        /// <summary>편집기는 플레이 중에 바꾼 단계를 프로젝트 설정에 남기므로 끝날 때 되돌린다.</summary>
        private static void Restore()
        {
            Application.quitting -= Restore;
            if (Application.isEditor && startLevel >= 0 && startLevel != QualitySettings.GetQualityLevel())
                QualitySettings.SetQualityLevel(startLevel, false);
        }
    }
}
