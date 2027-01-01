using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using MakeGame.Player;
using MakeGame.UI;

namespace MakeGame.Systems
{
    /// <summary>
    /// 불시착 오프닝. 타이틀 화면 뒤에서는 여객기가 섬 둘레를 날고, "새 게임"을 누르면 그 비행기가 추락해
    /// 해변에 처박힌 뒤 플레이어가 눈을 떠 그대로 게임이 시작된다. 영상 파일이 아니라 게임 안의 바다, 섬, 하늘로
    /// 실시간으로 그린다. 구도와 시간표는 <see cref="OpeningShots"/>, 입자는 <see cref="OpeningEffects"/>에 있다.
    ///
    /// 지키는 약속
    ///  - 새 게임에서만 나온다. 이어하기와 불러오기는 메뉴가 닫히는 것을 보고 곧바로 물러난다.
    ///  - 도는 동안 배고픔, 시각, 날씨, 짐승이 멈춘다. 관련 컴포넌트를 껐다가 끝날 때 켠다.
    ///  - 끝까지 보든 건너뛰든 같은 함수(Finish)로 끝나므로 시작 상태가 같다.
    ///  - 준비물(비행기 모델, 잔해)이 없거나 도중에 오류가 나면 연출 없이 게임을 시작한다.
    ///  - 메인 카메라를 빌려 쓰고 돌려놓는다. 후처리와 바다가 모두 이 카메라를 따라가기 때문이다.
    /// </summary>
    [DefaultExecutionOrder(-1000)] // 바다, 풀, 하늘이 카메라를 읽기 전에 자리를 정한다
    public class OpeningSequence : MonoBehaviour
    {
        private enum Phase { Waiting, Title, Leaving, Crash, Wake, Skipping, Done }

        private const string PlaneModelPath = "Models/airliner_intact_a";
        private static readonly string[] PlaneParts =
            { "intact_hull", "intact_metal", "intact_dark", "intact_window", "intact_red", "intact_green", "intact_white" };

        /// <summary>
        /// 잔해 원점에서 앞쪽 동체의 중심까지(airliner.py의 AlignOffset과 바닥 높이). x의 부호는 모델을
        /// 가져올 때 좌우가 뒤집히는지에 따라 달라서 실행 중에 메시 경계로 정한다.
        /// </summary>
        private static readonly Vector3 WreckFuselage = new Vector3(2.8246f, 2.05f, -2.8362f);

        /// <summary>손에 든 도구 표시. 다른 브랜치에서 들어오는 기능이라 이름으로 찾고, 없으면 건너뛴다. 끄면 도구가 숨는다.</summary>
        private static readonly Type HeldToolType = Type.GetType("MakeGame.Systems.HeldToolView");

        private const float LeaveSeconds = 0.4f;
        private const float SkipFadeSeconds = 0.3f;
        private const float SweepSeconds = 0.25f;

        private Phase phase = Phase.Waiting;
        private float clock;      // 지금 단계에서 흐른 시간(추락 단계에서는 장면표의 시각)
        private float titleClock;
        private float sweepTimer;
        private float waited;
        private Action onDone;
        private Action<Action> hook;

        private MainMenuController menu;
        private Camera view;
        private Vector3 viewHomePosition;
        private Quaternion viewHomeRotation;
        private float viewHomeFov;
        private PlayerController player;

        private Transform wreck;
        private Vector3 origin;          // 잔해의 수평 위치, 높이는 해수면
        private Quaternion heading;      // 잔해 기준 좌표 → 월드
        private float headingYaw;
        private Vector3 rest;            // 비행기의 마지막 자리(잔해 기준 좌표)
        private Vector3 islandCenter;    // 섬 중심(잔해 기준 좌표)
        private float shoreGroundY;
        private float wreckYaw;
        private float startYaw;
        private bool playerGrounded;
        private bool smokeLeft;
        private bool wreckRevealed;

        private Transform stage;
        private Transform plane;
        private readonly List<Material> planeMaterials = new List<Material>();
        private readonly List<Texture2D> planeTextures = new List<Texture2D>();
        private OpeningEffects effects;
        private OpeningStorm storm;
        private OpeningOverlay overlay;
        private float lastDistance; // 카메라와 비행기 거리. 다가오고 멀어지는 소리를 만든다

        private AudioSource jetSource;
        private AudioSource diveSource;
        private AudioSource shotSource;
        private AudioSource galeSource;
        private AudioSource music;

        private readonly List<Behaviour> suspended = new List<Behaviour>();
        private readonly List<Canvas> hiddenCanvases = new List<Canvas>();
        private readonly List<Renderer> hiddenRenderers = new List<Renderer>();
        private readonly List<Renderer> hiddenSoil = new List<Renderer>();
        private readonly List<Renderer> hiddenPlayer = new List<Renderer>();

        // ── 시작과 등록 ───────────────────────────────────────────────────────────────

        /// <summary>
        /// 씬을 열 때마다(사망 뒤 다시 시작 포함) 하나씩 붙인다. sceneLoaded는 Start보다 먼저 불리므로
        /// 메뉴가 배경을 만들기 전에 LiveBackdrop을 켤 수 있다. 메뉴가 이미 닫힌 채 시작하는 자동 촬영에서는 만들지 않는다.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Bootstrap()
        {
            MainMenuController.NewGameIntro = null;
            MainMenuController.LiveBackdrop = false;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            MainMenuController.NewGameIntro = null;
            MainMenuController.LiveBackdrop = false;

            var menu = FindAnyObjectByType<MainMenuController>();
            if (menu == null || !menu.isMenuOpen || FindAnyObjectByType<WorldMapManager>() == null)
                return;
            if (Resources.Load<GameObject>(PlaneModelPath) == null)
                return;

            var sequence = new GameObject("OpeningSequence").AddComponent<OpeningSequence>();
            sequence.menu = menu;
            sequence.hook = sequence.Begin;
            MainMenuController.NewGameIntro = sequence.hook;
            MainMenuController.LiveBackdrop = true;
        }

        private void OnDestroy()
        {
            Unhook();
            foreach (Material material in planeMaterials)
                Destroy(material);
            storm?.Release();
            effects?.Release();
            if (stage != null)
                Destroy(stage.gameObject);
            foreach (Texture2D texture in planeTextures)
                Resources.UnloadAsset(texture);
        }

        /// <summary>다음 씬의 등록을 지우지 않도록 내가 건 것일 때만 푼다.</summary>
        private void Unhook()
        {
            if (hook == null || MainMenuController.NewGameIntro != hook)
                return;
            MainMenuController.NewGameIntro = null;
            MainMenuController.LiveBackdrop = false;
        }

        // ── 매 프레임 ─────────────────────────────────────────────────────────────────

        private void Update()
        {
            if (phase == Phase.Waiting || phase == Phase.Title || phase == Phase.Done)
                return;

            bool canSkip = phase == Phase.Wake || (phase == Phase.Crash && clock > 0.5f);
            bool skip = canSkip && (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return)
                || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Escape));
            // 연출 중에 누른 키가 가방이나 지도 같은 창을 열지 못하게 입력을 여기서 삼킨다(이 컴포넌트가 가장 먼저 돈다).
            Input.ResetInputAxes();
            if (skip)
            {
                phase = Phase.Skipping;
                clock = 0f;
            }
        }

        private void LateUpdate()
        {
            if (phase == Phase.Done)
                return;

            // 이어하기, 자동 촬영, 시험 도구가 메뉴를 직접 닫았다. 카메라를 돌려주고 물러난다.
            if (menu == null || !menu.isMenuOpen)
            {
                Restore(false);
                return;
            }

            try
            {
                Tick(Mathf.Min(Time.unscaledDeltaTime, 1f / 15f));
            }
            catch (Exception error)
            {
                // 연출이 고장 나도 게임은 시작할 수 있어야 한다.
                Debug.LogException(error);
                Abort();
            }
        }

        private void Tick(float dt)
        {
            if (phase == Phase.Waiting)
            {
                waited += dt;
                if (!Prepare())
                {
                    if (waited > 3f)
                        Abort();
                    return;
                }
                phase = Phase.Title;
            }

            sweepTimer -= dt;
            if (sweepTimer <= 0f)
            {
                sweepTimer = SweepSeconds;
                Sweep();
            }

            float before = clock;
            clock += dt;
            effects.UpdateFireLight(phase == Phase.Crash ? clock - OpeningShots.ExplosionTime : -1f);

            switch (phase)
            {
                case Phase.Title:
                    titleClock += dt;
                    ShowTitle();
                    break;

                case Phase.Leaving:
                    titleClock += dt;
                    ShowTitle();
                    overlay.SetBlack(clock / LeaveSeconds);
                    if (clock >= LeaveSeconds)
                    {
                        phase = Phase.Crash;
                        clock = 0f;
                        MovePlane(OpeningShots.PlaneAt(OpeningShots.FlightTime(0f, rest), rest));
                        effects.CutTo(plane.position, plane.forward, false);
                        storm = new OpeningStorm(heading, effects.Blend, effects.Glow);
                        galeSource.volume = EffectVolume * 0.75f;
                        galeSource.Play();
                        ApplyView(OpeningShots.CrashView(0f, rest, shoreGroundY));
                    }
                    break;

                case Phase.Crash:
                    TickCrash(before, clock, dt);
                    break;

                case Phase.Wake:
                    TickWake(clock);
                    break;

                case Phase.Skipping:
                    overlay.SetBlack(Mathf.Max(overlay.BlackAlpha, clock / SkipFadeSeconds));
                    overlay.SetHint(0f);
                    jetSource.volume = Mathf.MoveTowards(jetSource.volume, 0f, dt * 3f);
                    diveSource.volume = Mathf.MoveTowards(diveSource.volume, 0f, dt * 3f);
                    shotSource.volume = Mathf.MoveTowards(shotSource.volume, 0f, dt * 3f);
                    galeSource.volume = Mathf.MoveTowards(galeSource.volume, 0f, dt * 3f);
                    if (clock >= SkipFadeSeconds)
                        Finish();
                    break;
            }
        }

        // ── 준비 ─────────────────────────────────────────────────────────────────────

        /// <summary>월드가 다 만들어졌으면 카메라, 비행기, 소리를 준비한다. 아직이면 false.</summary>
        private bool Prepare()
        {
            view = Camera.main;
            player = menu.playerController != null ? menu.playerController : FindAnyObjectByType<PlayerController>();
            if (view == null || player == null || !LocateWreck())
                return false;

            viewHomePosition = view.transform.localPosition;
            viewHomeRotation = view.transform.localRotation;
            viewHomeFov = view.fieldOfView;

            stage = new GameObject("OpeningStage").transform;
            if (!BuildPlane())
            {
                Destroy(stage.gameObject);
                return false;
            }
            effects = new OpeningEffects(stage, plane);

            jetSource = AddSource("jet_loop", true);
            diveSource = AddSource("dive", false);
            shotSource = AddSource(null, false);
            galeSource = AddSource("gale_loop", true);
            jetSource.volume = 0f;
            jetSource.Play();

            // 메뉴가 멈춘 시간을 다시 흐르게 해 바다와 구름을 움직인다. 게임 쪽 시계는 Sweep이 꺼 둔다.
            Time.timeScale = 1f;
            return true;
        }

        /// <summary>해변의 잔해를 찾아 좌표 기준을 잡는다. 월드를 다시 만들면 잔해가 바뀌므로 다시 부른다.</summary>
        private bool LocateWreck()
        {
            var found = FindAnyObjectByType<AirlinerWreck>();
            if (found == null)
                return false;

            // 모델이 아직 안 붙은 빈 잔해면 다음 프레임에 다시 본다.
            Mesh body = null;
            foreach (MeshFilter filter in found.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh != null && filter.sharedMesh.bounds.size.z > 30f)
                    body = filter.sharedMesh;
            }
            if (body == null)
                return false;

            wreck = found.transform;
            headingYaw = wreck.eulerAngles.y;
            heading = Quaternion.Euler(0f, headingYaw, 0f);
            origin = new Vector3(wreck.position.x, 0f, wreck.position.z);

            // 파일 좌표의 잔해는 떨어져 나간 왼쪽 날개 때문에 -x로 치우쳐 있다. +x로 치우쳐 보이면 뒤집힌 것이다.
            float side = body.bounds.center.x <= 0f ? 1f : -1f;
            rest = new Vector3(WreckFuselage.x * side, wreck.position.y + WreckFuselage.y, WreckFuselage.z);
            // 시작 섬은 항상 월드 원점에 놓인다(WorldMapManager.GenerateStartingIsland).
            islandCenter = Quaternion.Inverse(heading) * -origin;

            Vector3 shore = ToWorld(rest + new Vector3(OpeningShots.ShoreCameraX, 0f, OpeningShots.ShoreCameraZ));
            shoreGroundY = TerrainSampler.SnapToGround(new Vector3(shore.x, 0f, shore.z)).y;
            shoreGroundY = ClearView(shore, shoreGroundY);
            return true;
        }

        /// <summary>
        /// 해변 카메라가 언덕에 묻히거나 앞의 둔덕에 가리지 않도록 높이를 올린다. 섬 모양이 바뀌어도 맞도록
        /// 카메라에서 다가오는 비행기까지의 지면을 실제로 재서, 시선이 그 위를 지나는 데 필요한 만큼만 올린다.
        /// </summary>
        private float ClearView(Vector3 camera, float groundY)
        {
            const int Steps = 14;
            const float LowestEye = 2.9f; // OpeningShots의 해변 카메라가 지면에서 가장 낮아지는 높이
            Vector3 target = ToWorld(new Vector3(rest.x, rest.y, rest.z - 22f));
            float eye = groundY + LowestEye;
            for (int i = 0; i < Steps; i++)
            {
                float k = i / (float)Steps;
                Vector3 point = Vector3.Lerp(camera, target, k);
                float ground = TerrainSampler.SnapToGround(new Vector3(point.x, 0f, point.z)).y + 0.6f;
                // 이 지점에서 지면과 같아지는 시선을 카메라 자리까지 거꾸로 이은 높이
                eye = Mathf.Max(eye, (ground - target.y * k) / (1f - k));
            }
            return Mathf.Min(eye, groundY + LowestEye + 9f) - LowestEye;
        }

        private bool BuildPlane()
        {
            var parts = new Mesh[PlaneParts.Length];
            Mesh merged = null;
            ResourceVisualLibrary.TryLoadMultiPartModel(PlaneModelPath, PlaneParts, parts, ref merged);
            if (!ResourceVisualLibrary.IsMultiPartModelComplete(merged, parts))
                return false;

            plane = new GameObject("OpeningPlane").transform;
            plane.SetParent(stage, false);
            // 겉면은 해변 잔해(AirlinerWreck)와 같은 도장의 새 비행기 그림이다. 날고 있는 동안은 더 매끈하다.
            Material hull = PlaneMaterial(Color.white, 0.55f, 0f);
            hull.SetTexture("_BaseMap", LoadSkin("airliner_clean"));
            Texture2D bumps = LoadSkin("airliner_clean_n");
            if (bumps != null)
            {
                hull.SetTexture("_BumpMap", bumps);
                hull.EnableKeyword("_NORMALMAP");
            }

            var materials = new[]
            {
                hull,
                PlaneMaterial(new Color(0.72f, 0.73f, 0.75f), 0.68f, 0.8f),
                PlaneMaterial(new Color(0.13f, 0.14f, 0.15f), 0.35f, 0f),
                PlaneMaterial(new Color(0.04f, 0.05f, 0.07f), 0.90f, 0f),
                LampMaterial(new Color(1f, 0.10f, 0.05f)),
                LampMaterial(new Color(0.08f, 1f, 0.25f)),
                LampMaterial(new Color(1f, 0.96f, 0.86f)),
            };
            ResourceVisualLibrary.BuildMultiPartVisual(plane, "opening_plane_body", merged, PlaneParts, parts, materials);
            return true;
        }

        private Material PlaneMaterial(Color color, float smoothness, float metallic)
        {
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "MG_OpeningPlane", color = color };
            material.SetFloat("_Smoothness", smoothness);
            material.SetFloat("_Metallic", metallic);
            planeMaterials.Add(material);
            return material;
        }

        /// <summary>스스로 빛나는 등. SetColor는 1보다 큰 값을 더 키우므로 SetVector로 넣는다.</summary>
        private Material LampMaterial(Color color)
        {
            Material material = PlaneMaterial(color, 0.5f, 0f);
            material.EnableKeyword("_EMISSION");
            material.SetVector("_EmissionColor", color.linear * 4f);
            return material;
        }

        /// <summary>오프닝에서만 쓰는 큰 그림이라, 끝나면 내릴 수 있게 적어 둔다.</summary>
        private Texture2D LoadSkin(string name)
        {
            var texture = Resources.Load<Texture2D>("Textures/" + name);
            if (texture != null)
                planeTextures.Add(texture);
            return texture;
        }

        private AudioSource AddSource(string clip, bool loop)
        {
            var source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = loop;
            source.spatialBlend = 0f;
            source.volume = EffectVolume;
            if (clip != null)
                source.clip = LoadClip(clip);
            return source;
        }

        private static AudioClip LoadClip(string name) => Resources.Load<AudioClip>("Audio/Opening/" + name);

        /// <summary>설정 화면의 효과음 볼륨을 그대로 따른다.</summary>
        private static float EffectVolume => AudioManager.Instance != null ? AudioManager.Instance.sfxVolume : 0.7f;

        private void PlayShot(string name, float scale = 1f)
        {
            AudioClip clip = LoadClip(name);
            if (clip != null)
                shotSource.PlayOneShot(clip, scale);
        }

        // ── 게임을 멈추고 되돌리기 ────────────────────────────────────────────────────────

        /// <summary>
        /// 아직 멈추지 않은 것을 찾아 멈춘다. 보스처럼 몇 초 늦게 생기는 것과 늦게 만들어지는 화면이 있어
        /// 가끔 다시 훑는다. 이미 꺼져 있던 것은 건드리지 않으므로 끝날 때 원래대로만 돌아간다.
        /// </summary>
        private void Sweep()
        {
            Suspend<SurvivalClock>();
            Suspend<SurvivalTickDriver>();
            Suspend<WeatherSystem>();
            Suspend<HazardSleep>();      // 멀어서 자던 것이 연출 중에 깨어나지 않게 함께 멈춘다
            Suspend<HazardSource>();
            Suspend<HuntableCreature>();
            Suspend<BossCreature>();
            Suspend<RaftSailing>();
            Suspend<FoodSpoilage>();
            Suspend<FishingSystem>();
            Suspend<CreatureMotion>();
            Suspend<BuildingSystem>();
            Suspend<CameraShake>();
            if (HeldToolType != null)
                Suspend(FindAnyObjectByType(HeldToolType) as Behaviour);
            if (phase != Phase.Title)
            {
                Suspend<SettingsMenuController>();
                Suspend<SaveLoadController>();
                Suspend<CursorLockController>();
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }

            foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Exclude))
            {
                if (!canvas.enabled || !canvas.isRootCanvas || canvas.renderMode == RenderMode.WorldSpace || canvas.sortingOrder >= 15)
                    continue;
                canvas.enabled = false;
                hiddenCanvases.Add(canvas);
            }

            HideRenderers(player.transform, hiddenPlayer); // 손에 든 도구는 카메라에 붙어 있어 같이 가린다
            if (wreckRevealed || (wreck == null && !LocateWreck()))
                return;
            HideRenderers(wreck, hiddenRenderers);
            // 추락하는 비행기 앞에 짐승이 태연히 서 있지 않게, 눈을 뜰 때까지 함께 감춘다.
            foreach (CreatureMotion creature in FindObjectsByType<CreatureMotion>(FindObjectsInactive.Exclude))
                HideRenderers(creature.transform, hiddenRenderers);
            foreach (WildlifeVisual creature in FindObjectsByType<WildlifeVisual>(FindObjectsInactive.Include))
                HideRenderers(creature.transform, hiddenRenderers);
            WildlifeCritters.Hidden = true;
            // 흙자국은 멀리서 섬이 보이는 동안만 감춘다. 해변 장면에서도 감추면 미리 파 둔 고랑의 벽이 풀밭의
            // 검은 틈으로 드러난다.
            if (phase == Phase.Crash && clock >= OpeningShots.TouchdownEnd)
                return;
            GameObject soil = GameObject.Find("CrashSoilOverlay"); // CrashSiteSculptor가 만든다
            if (soil != null)
                HideRenderers(soil.transform, hiddenSoil);
        }

        private void Suspend<T>() where T : Behaviour
        {
            foreach (T item in FindObjectsByType<T>(FindObjectsInactive.Exclude))
                Suspend(item);
        }

        private void Suspend(Behaviour item)
        {
            if (item == null || !item.enabled)
                return;
            item.enabled = false;
            suspended.Add(item);
        }

        /// <summary>
        /// 그리기만 막는다. 오브젝트를 끄면 불러오기가 잔해의 수색 상태를 복원하지 못한다.
        /// </summary>
        private static void HideRenderers(Transform target, List<Renderer> hidden)
        {
            foreach (Renderer item in target.GetComponentsInChildren<Renderer>(true))
            {
                if (item.forceRenderingOff)
                    continue;
                item.forceRenderingOff = true;
                hidden.Add(item);
            }
        }

        private static void Reveal(List<Renderer> hidden)
        {
            foreach (Renderer item in hidden)
            {
                if (item != null)
                    item.forceRenderingOff = false;
            }
            hidden.Clear();
        }

        /// <summary>진짜 잔해와 흙자국을 드러낸다. 이 뒤로는 다시 가리지 않는다.</summary>
        private void RevealWreck()
        {
            wreckRevealed = true;
            WildlifeCritters.Hidden = false;
            Reveal(hiddenRenderers);
            Reveal(hiddenSoil);
        }

        /// <summary>연출을 치우고 카메라, 화면, 멈춘 것들을 돌려놓는다. crashed = 추락까지 진행했거나 건너뛰었다.</summary>
        private void Restore(bool crashed)
        {
            phase = Phase.Done;
            Unhook();
            RevealWreck();
            Reveal(hiddenPlayer);

            foreach (Behaviour item in suspended)
            {
                if (item != null)
                    item.enabled = true;
            }
            suspended.Clear();
            foreach (Canvas canvas in hiddenCanvases)
            {
                if (canvas != null)
                    canvas.enabled = true;
            }
            hiddenCanvases.Clear();

            if (view != null)
            {
                view.transform.localPosition = viewHomePosition;
                view.transform.localRotation = viewHomeRotation;
                view.fieldOfView = viewHomeFov;
            }
            if (crashed)
            {
                GroundPlayer();
                LeaveWreckSmoke();
                RestartMusic();
            }
            if (overlay != null)
                overlay.CloseAndDestroy();
            Destroy(gameObject); // 비행기와 입자, 재질은 OnDestroy가 지운다
        }

        /// <summary>연출이 끝났다. 끝까지 봤든 건너뛰었든 여기로 온다.</summary>
        private void Finish()
        {
            Action done = onDone;
            Restore(true);
            done?.Invoke();
        }

        /// <summary>
        /// 연출을 포기한다. 이미 새 게임을 누른 뒤면 바로 시작하고, 아직 타이틀이면 정지 그림으로 돌아간다.
        /// </summary>
        private void Abort()
        {
            Action done = onDone;
            Restore(done != null);
            if (done != null)
                done.Invoke();
            else
                Time.timeScale = 0f; // 타이틀은 원래 멈춘 화면이다
        }

        // ── 단계별 화면 ────────────────────────────────────────────────────────────────

        /// <summary>메뉴의 "새 게임"이 부른다. done을 부르면 게임이 시작된다.</summary>
        private void Begin(Action done)
        {
            onDone = done;
            if (phase != Phase.Title)
            {
                Abort();
                return;
            }
            try
            {
                overlay = OpeningOverlay.Create();
                phase = Phase.Leaving;
                clock = 0f;
                sweepTimer = 0f;
                var bgm = FindAnyObjectByType<BackgroundMusicPlayer>();
                music = bgm != null ? bgm.GetComponent<AudioSource>() : null;
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Abort();
            }
        }

        private void ShowTitle()
        {
            MovePlane(OpeningShots.TitlePlane(titleClock, islandCenter));
            ApplyView(OpeningShots.TitleView(titleClock, islandCenter));
            jetSource.volume = Mathf.MoveTowards(jetSource.volume, EffectVolume * 0.28f, Time.unscaledDeltaTime * 0.25f);
        }

        private void TickCrash(float before, float t, float dt)
        {
            overlay.SetBars(t / 0.8f);
            overlay.SetBlack(t < OpeningShots.CrashTime ? 1f - t / 0.45f : 1f);
            overlay.SetHint(Mathf.Clamp01(t - 0.4f) * 0.55f);

            if (Crossed(before, t, OpeningShots.CrashTime))
            {
                // 화면이 끊기는 순간. 어둠 속에서 비행기를 치우고 진짜 잔해를 드러낸다.
                jetSource.Stop();
                diveSource.Stop();
                shotSource.Stop();
                galeSource.Stop();
                overlay.SetDim(0f);
                PlayShot("crash");
                PlayShot("ringing", 0.8f);
                RevealWreck();
                stage.gameObject.SetActive(false);
                GroundPlayer();
            }
            if (t >= OpeningShots.CrashTime)
            {
                storm.Tick(before, t, dt, view.transform, Vector3.zero, Vector3.zero, heading, Vector3.zero);
                if (t >= OpeningShots.WakeStart)
                {
                    phase = Phase.Wake;
                    clock = 0f;
                    LeaveWreckSmoke();
                    RestartMusic();
                }
                // 어둠 속에서 미리 깨어날 자리로 옮겨 둔다. 풀과 그림자가 그사이에 준비된다.
                ApplyWake(0f);
                return;
            }

            OpeningShots.Pose pose = OpeningShots.PlaneAt(OpeningShots.FlightTime(t, rest), rest);
            MovePlane(pose);
            bool burning = t >= OpeningShots.ExplosionTime;
            if (Crossed(before, t, OpeningShots.ChaseEnd) || Crossed(before, t, OpeningShots.FlyByEnd))
            {
                effects.CutTo(plane.position, plane.forward * 68f, burning);
                storm.Cut();
            }
            if (Crossed(before, t, OpeningShots.TouchdownEnd))
                storm.Cut();
            OpeningShots.View shot = OpeningShots.CrashView(t, rest, shoreGroundY);
            ApplyView(shot);

            // 따라가는 장면에서는 카메라도 비행기만큼 빠르고, 나머지 장면에서는 서 있다.
            float cameraSpeed = t < OpeningShots.ChaseEnd ? 68f
                : t >= OpeningShots.FlyByEnd && t < OpeningShots.TouchdownEnd ? 60f : 0f;
            storm.Tick(before, t, dt, view.transform, heading * Vector3.forward * cameraSpeed,
                WaterPoint(0f), heading, effects.EnginePosition);
            overlay.SetDim(0.34f * (1f - StormEffects.FlashIntensity01));

            // 가까이 지나갈 때 크게, 멀어질 때 낮게 들린다.
            float distance = Vector3.Distance(shot.position, pose.position);
            float approach = dt > 0f ? (lastDistance - distance) / dt : 0f;
            lastDistance = distance;
            jetSource.volume = EffectVolume * Mathf.Clamp01(26f / Mathf.Max(20f, distance));
            jetSource.pitch = Mathf.MoveTowards(jetSource.pitch, 1f + Mathf.Clamp(approach, -70f, 70f) * 0.0035f, dt * 1.6f);

            if (Crossed(before, t, OpeningShots.ExplosionTime))
            {
                effects.Explode();
                PlayShot("explosion");
                diveSource.volume = EffectVolume * 0.8f;
                diveSource.Play();
                if (music != null)
                    music.Stop();
            }
            if (Crossed(before, t, OpeningShots.TouchdownEnd))
                Reveal(hiddenSoil);
            if (Crossed(before, t, OpeningShots.TouchdownTime))
            {
                effects.Splash(WaterPoint(4f));
                PlayShot("splash");
                PlayShot("slide", 0.9f);
            }
            if (t > OpeningShots.TouchdownTime)
            {
                Vector3 contact = WaterPoint(9f);
                Vector3 ground = TerrainSampler.SnapToGround(contact);
                bool onSand = ground.y > DryGround;
                effects.Slide(onSand ? ground : contact, onSand, dt);
                // 기수는 배보다 먼저 땅에 닿는다. 배 밑을 따라 땅에 닿은 자리마다 흙을 튀긴다.
                foreach (float ahead in DirtSpots)
                {
                    Vector3 spot = TerrainSampler.SnapToGround(WaterPoint(ahead));
                    if (spot.y > DryGround)
                        effects.ThrowDirt(spot, dt);
                }
            }
        }

        private void TickWake(float t)
        {
            ApplyWake(t);
            overlay.SetBlack(1f - t / 0.25f);
            overlay.SetEyes(OpeningShots.EyeOpen(t));
            overlay.SetBars(1f - (t - OpeningShots.WakeSeconds + 2f) / 1.6f);
            overlay.SetHint(0.55f * Mathf.Clamp01((OpeningShots.WakeSeconds - 1.5f - t) / 0.5f));
            if (t >= OpeningShots.WakeSeconds)
                Finish();
        }

        private void ApplyWake(float t)
        {
            OpeningShots.View shot = OpeningShots.WakeView(t, player.transform.position, viewHomePosition.y,
                wreckYaw, startYaw, viewHomeFov);
            view.transform.SetPositionAndRotation(shot.position, shot.rotation);
            view.fieldOfView = shot.fov;
        }

        // ── 도우미 ───────────────────────────────────────────────────────────────────

        private static bool Crossed(float before, float now, float at) => before < at && now >= at;

        private Vector3 ToWorld(Vector3 local) => origin + heading * local;

        private void MovePlane(OpeningShots.Pose pose)
        {
            plane.SetPositionAndRotation(ToWorld(pose.position), heading * pose.rotation);
        }

        private void ApplyView(OpeningShots.View shot)
        {
            view.transform.SetPositionAndRotation(ToWorld(shot.position), heading * shot.rotation);
            view.fieldOfView = shot.fov;
        }

        /// <summary>미끄러지며 흙을 튀기는 자리(기체 중심에서 앞으로 몇 m).</summary>
        private static readonly float[] DirtSpots = { 19f, 12f, 4f };

        /// <summary>이보다 높으면 땅으로 본다. 비행기가 지나는 고랑의 바닥은 해수면 위 0.05m까지 파여 있다(CrashSiteSculptor.MinFloorAboveSea).</summary>
        private const float DryGround = 0.02f;

        /// <summary>비행기 배 앞쪽이 수면과 만나는 점.</summary>
        private Vector3 WaterPoint(float ahead)
        {
            Vector3 point = plane.position + plane.forward * ahead;
            point.y = OceanWaves.SeaLevel;
            return point;
        }

        private void LeaveWreckSmoke()
        {
            if (smokeLeft || wreck == null || effects == null)
                return;
            smokeLeft = true;
            effects.LeaveWreckSmoke(wreck, new Vector3(rest.x, 2.4f, -1f));
        }

        /// <summary>눈을 뜰 때 배경음악을 처음부터 튼다. 추락 전에 건너뛰었으면 그대로 이어진다.</summary>
        private void RestartMusic()
        {
            if (music != null && !music.isPlaying)
                music.Play();
        }

        /// <summary>시작 자리에 나무나 바위가 서 있으면 조금씩 비켜 빈 곳을 찾는다. 없으면 그 자리를 그대로 쓴다.</summary>
        private static Vector3 FreeSpot(Vector3 spot, float radius)
        {
            for (int i = 0; i <= 8; i++)
            {
                Vector3 flat = i == 0 ? spot : spot + Quaternion.Euler(0f, i * 135f, 0f) * Vector3.forward * (1f + i * 0.2f);
                Vector3 ground = TerrainSampler.SnapToGround(new Vector3(flat.x, 0f, flat.z));
                if (ground.y > 0.4f && !Physics.CheckCapsule(ground + Vector3.up * (radius + 0.4f), ground + Vector3.up * 1.7f,
                    radius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    return ground;
            }
            return spot;
        }

        /// <summary>
        /// 플레이어를 바로 아래 바닥에 세운다. 씬에는 공중에 놓여 있어 게임이 시작되면 떨어지는데, 깨어나는
        /// 장면과 이어지려면 이미 서 있어야 한다. 떨어졌을 때 설 자리와 같도록 같은 굵기로 아래를 훑는다.
        /// </summary>
        private void GroundPlayer()
        {
            if (playerGrounded || player == null)
                return;
            playerGrounded = true;

            var body = player.GetComponent<CharacterController>();
            Vector3 position = player.transform.position;
            bool wasEnabled = body != null && body.enabled;
            if (body != null)
                body.enabled = false;
            Physics.SyncTransforms();
            float radius = body != null ? body.radius : 0.4f;
            // 연기 나는 잔해와 산이 함께 보이는 해변에서 깨어난다. 끝까지 봤든 건너뛰었든 같고, 이어하기는 여기로 오지 않는다.
            bool onShore = StartSpot.TryGet(out Vector3 shore);
            if (onShore)
                position = FreeSpot(shore, radius) + Vector3.up;
            Vector3 from = position + Vector3.up * (radius + 0.5f);
            if (Physics.SphereCast(from, radius, Vector3.down, out RaycastHit hit, 80f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                position.y = from.y - hit.distance - radius + (body != null ? body.skinWidth : 0f);
                player.transform.position = position;
            }
            Physics.SyncTransforms();
            if (body != null)
                body.enabled = wasEnabled;

            // 눈을 뜰 때는 연기를 보고, 일어나면서 잔해와 산 사이로 돌아선다. 해변을 못 찾았으면 잔해를 본다.
            CrashDebris site = wreck != null ? wreck.GetComponent<CrashDebris>() : null;
            Vector3 toWreck = site != null ? site.SmokePoint - position
                : wreck != null ? wreck.position - position : player.transform.forward;
            wreckYaw = Mathf.Atan2(toWreck.x, toWreck.z) * Mathf.Rad2Deg;
            startYaw = onShore ? StartSpot.Yaw : wreckYaw;
            player.transform.rotation = Quaternion.Euler(0f, startYaw, 0f);
        }
    }
}
