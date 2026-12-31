using System;
using System.Collections.Generic;
using MakeGame.Data;
using MakeGame.Player;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 엔딩 글자 뒤에 보이는 노을 속 섬과 바다. 게임은 멈춘 채(timeScale 0) 플레이어 카메라를 잠시 빌려
    /// 섬 앞바다로 옮기고, VisualClock으로 바다와 바람만 움직인다. 저장되는 시각, 날씨, 위치는 바꾸지 않는다.
    /// 닫히거나 도중에 문제가 생기면 빌린 것을 모두 돌려놓는다. 구도는 EndingShots에 있다.
    /// </summary>
    [DefaultExecutionOrder(-1000)] // 바다와 풀이 이번 프레임의 화면 시계와 카메라를 읽기 전에 정한다
    public class EndingScene : MonoBehaviour
    {
        private const int EndingCanvasOrder = 21;     // 이보다 아래의 화면(HUD, 창)은 가린다
        private const float CanvasScanSeconds = 0.5f;
        private const float LongestStep = 0.1f;       // 끊긴 프레임 뒤에 파도와 카메라가 건너뛰지 않게 한다
        private const float GroundClearance = 4f;
        private const int WarmupFrames = 4;           // 하늘 반사, 풀, 숲이 새 자리에 맞춰지는 시간

        private readonly List<Behaviour> suspended = new List<Behaviour>();
        private readonly List<Canvas> hiddenCanvases = new List<Canvas>();
        private readonly List<Renderer> hiddenRenderers = new List<Renderer>();
        private readonly List<ParticleSystem> smoke = new List<ParticleSystem>();

        private Camera view;
        private Vector3 homePosition;
        private Quaternion homeRotation;
        private float homeFov;
        private WeatherSystem weather;
        private float homeRain;
        private float homeSea;
        private EndingKind kind;
        private Vector3 center;
        private float radius;
        private float clock;
        private float nextCanvasScan;
        private int readyFrame;
        private bool borrowed;

        /// <summary>장면이 다 갖춰져 검은 화면을 걷어도 되는가.</summary>
        public bool IsReady => borrowed && Time.frameCount >= readyFrame;

        /// <summary>장면을 연다. 섬이나 카메라가 없으면 null이고, 부르는 쪽은 원래의 색 배경을 쓴다.</summary>
        public static EndingScene Open(EndingKind kind)
        {
            var scene = new GameObject("EndingScene").AddComponent<EndingScene>();
            try
            {
                if (scene.Borrow(kind))
                    return scene;
            }
            catch (Exception error)
            {
                Debug.LogException(error);
            }
            scene.Close();
            return null;
        }

        /// <summary>빌린 것을 돌려놓고 사라진다. 여러 번 불러도 된다.</summary>
        public void Close()
        {
            Restore();
            Destroy(gameObject);
        }

        private void OnDestroy() => Restore();

        private void Update()
        {
            if (!borrowed)
                return;
            try
            {
                Tick(Mathf.Min(Time.unscaledDeltaTime, LongestStep));
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Close();
            }
        }

        private bool Borrow(EndingKind endingKind)
        {
            view = Camera.main;
            var player = FindAnyObjectByType<PlayerController>();
            if (view == null || player == null || !FindIsland(player.transform.position))
                return false;

            kind = endingKind;
            borrowed = true;

            // 흔들림은 꺼지면서 카메라를 제자리로 돌려놓으므로 자리를 적기 전에 끈다.
            Suspend(FindAnyObjectByType<CameraShake>());
            Suspend(player); // 진짜 엔딩에서는 이미 꺼져 있고, 미리보기에서만 여기서 끈다
            homePosition = view.transform.localPosition;
            homeRotation = view.transform.localRotation;
            homeFov = view.fieldOfView;

            weather = WeatherSystem.Active;
            if (weather != null)
            {
                homeRain = weather.RainIntensity01;
                homeSea = weather.SeaRoughness01;
                Suspend(weather);
                weather.HoldStormLook(0f);
            }
            VisualClock.HoldTimeOfDay(EndingShots.SunsetTimeOfDay);

            // 손에 든 도구는 카메라에 붙어 있어 같이 가린다.
            foreach (Renderer item in player.GetComponentsInChildren<Renderer>(true))
            {
                if (item.forceRenderingOff)
                    continue;
                item.forceRenderingOff = true;
                hiddenRenderers.Add(item);
            }

            RunSmoke<AirlinerWreck>();
            RunSmoke<CampfireVisual>();
            RunSmoke<CampfireEffect>();

            readyFrame = Time.frameCount + WarmupFrames;
            Tick(0f);
            return true;
        }

        /// <summary>플레이어와 가장 가까운 섬. 떠나거나 남기로 한 그 섬이다.</summary>
        private bool FindIsland(Vector3 from)
        {
            var map = FindAnyObjectByType<WorldMapManager>();
            if (map == null)
                return false;

            float nearest = float.MaxValue;
            foreach (IslandInstance island in map.islands)
            {
                if (island == null || island.placeholderObject == null)
                    continue;
                Vector3 position = island.placeholderObject.transform.position;
                float terrainRadius = IslandSizeMetrics.GetTerrainRadius(island.size);
                Vector2 offset = new Vector2(position.x - from.x, position.z - from.z);
                float distance = offset.magnitude - terrainRadius;
                if (distance >= nearest)
                    continue;
                nearest = distance;
                center = position;
                radius = terrainRadius;
            }
            return nearest < float.MaxValue;
        }

        private void Tick(float dt)
        {
            if (view == null)
                throw new InvalidOperationException("엔딩 장면에서 카메라가 사라졌습니다.");

            // 게임이 멈춰 있을 때만 대신 흘려보낸다. 게임이 흐르면 화면 시계도 저절로 간다.
            if (Time.timeScale == 0f)
                VisualClock.Advance(dt);
            clock += dt;

            if (Time.unscaledTime >= nextCanvasScan)
            {
                nextCanvasScan = Time.unscaledTime + CanvasScanSeconds;
                HideCanvases();
            }

            EndingShots.View shot = EndingShots.At(kind, clock, center, radius);
            Vector3 position = shot.position;
            position.y += OceanWaves.SeaLevel;
            float ground = TerrainSampler.SnapToGround(new Vector3(position.x, 0f, position.z)).y;
            position.y = Mathf.Max(position.y, ground + GroundClearance);
            view.transform.SetPositionAndRotation(position, Quaternion.Euler(shot.pitch, shot.yaw, 0f));
            view.fieldOfView = shot.fov;
        }

        private void HideCanvases()
        {
            foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Exclude))
            {
                if (!canvas.enabled || !canvas.isRootCanvas || canvas.sortingOrder >= EndingCanvasOrder
                    || canvas.renderMode == RenderMode.WorldSpace)
                    continue;
                canvas.enabled = false;
                hiddenCanvases.Add(canvas);
            }
        }

        /// <summary>잔해와 모닥불의 연기가 멈춘 그림처럼 굳지 않게 실제 시간으로 흘린다.</summary>
        private void RunSmoke<T>() where T : Component
        {
            foreach (T source in FindObjectsByType<T>(FindObjectsInactive.Exclude))
            {
                foreach (ParticleSystem particles in source.GetComponentsInChildren<ParticleSystem>())
                {
                    ParticleSystem.MainModule main = particles.main;
                    if (main.useUnscaledTime)
                        continue;
                    main.useUnscaledTime = true;
                    smoke.Add(particles);
                }
            }
        }

        private void Suspend(Behaviour item)
        {
            if (item == null || !item.enabled)
                return;
            item.enabled = false;
            suspended.Add(item);
        }

        private void Restore()
        {
            if (!borrowed)
                return;
            borrowed = false;

            VisualClock.ReleaseTimeOfDay();
            if (weather != null)
                weather.RestoreStormLook(homeRain, homeSea);
            if (view != null)
            {
                view.transform.localPosition = homePosition;
                view.transform.localRotation = homeRotation;
                view.fieldOfView = homeFov;
            }
            foreach (Behaviour item in suspended)
            {
                if (item != null)
                    item.enabled = true;
            }
            foreach (Canvas canvas in hiddenCanvases)
            {
                if (canvas != null)
                    canvas.enabled = true;
            }
            foreach (Renderer item in hiddenRenderers)
            {
                if (item != null)
                    item.forceRenderingOff = false;
            }
            foreach (ParticleSystem particles in smoke)
            {
                if (particles == null)
                    continue;
                ParticleSystem.MainModule main = particles.main;
                main.useUnscaledTime = false;
            }
        }
    }
}
