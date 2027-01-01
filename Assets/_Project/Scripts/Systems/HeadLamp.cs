using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using MakeGame.Player;
using MakeGame.UI;

namespace MakeGame.Systems
{
    /// <summary>
    /// 머리에 쓰는 등. 가방에 있으면 L 키로 켜고 끄며, 여러 개면 가장 밝은 것을 켠다. 물속에서도 켜진다.
    /// 켜 둔 상태는 저장하지 않으므로 불러온 뒤에는 꺼져 있다.
    ///
    /// 새 등을 더하려면 Kinds에 한 줄만 적으면 된다.
    /// </summary>
    public class HeadLamp : MonoBehaviour
    {
        /// <summary>등 한 종류.</summary>
        public struct Kind
        {
            public string itemName;
            public float range;      // 빛이 닿는 거리(m)
            public float brightness; // 먼 곳을 볼 때의 밝기
            public float r, g, b;    // 빛의 색
            public float waterGain;  // 물속에서 가까운 곳의 밝기 한도에 곱하는 값. 물이 빛을 삼켜 하얗게 타지 않는다
        }

        /// <summary>켤 수 있는 등의 목록.</summary>
        public static readonly Kind[] Kinds =
        {
            new Kind { itemName = "이마등", range = 40f, brightness = 320f, r = 1f, g = 0.93f, b = 0.80f, waterGain = 1f },
            new Kind { itemName = "잠수등", range = 70f, brightness = 1200f, r = 0.80f, g = 0.97f, b = 1f, waterGain = 2.2f },
        };

        /// <summary>켜고 끄는 키. 설정 화면의 조작 안내도 이 값을 읽는다.</summary>
        public const KeyCode ToggleKey = KeyCode.L;

        private const float NearIntensity = 2.5f;   // 벽에 코를 대도 남는 밝기
        private const float ConeAngle = 74f;
        private const float InnerConeAngle = 36f;
        private const float SideAngle = 15f;        // 가운데 말고 더 살피는 네 방향의 각도
        private const float CheckSeconds = 0.25f;

        private PlayerController player;
        private PlayerInventory inventory;
        private SurvivalStats stats;
        private Light lamp;
        private bool on;
        private int current = -1;
        private float nextLookup;
        private float nextCheck;

        /// <summary>씬이 로드될 때마다 하나를 만든다(CaveLight.Bootstrap과 같은 규칙).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Bootstrap()
        {
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                if (FindAnyObjectByType<HeadLamp>() == null)
                    new GameObject("HeadLamp").AddComponent<HeadLamp>();
            };
        }

        /// <summary>가진 것 중 가장 밝은 등의 번호. 하나도 없으면 -1.</summary>
        public static int BrightestOwned(Predicate<string> owns)
        {
            int best = -1;
            for (int i = 0; i < Kinds.Length; i++)
            {
                if ((best < 0 || Kinds[i].brightness > Kinds[best].brightness) && owns(Kinds[i].itemName))
                    best = i;
            }
            return best;
        }

        /// <summary>보는 곳까지의 거리에 맞춘 밝기. 가까운 벽이 하얗게 타지 않도록 가까울수록 약하다.</summary>
        public static float IntensityAt(float distance, float brightness)
        {
            return Mathf.Clamp(distance * distance * 1.6f, NearIntensity, brightness);
        }

        /// <summary>
        /// 빛 가장자리에 걸린 면이 하얗게 타지 않을 세기의 한도. facing은 면이 빛을 마주 보는 정도(0~1)로,
        /// 비스듬히 깔리는 땅은 빛을 덜 받으므로 한도가 높다.
        /// </summary>
        public static float SideLimit(float distance, float facing)
        {
            return Mathf.Max(NearIntensity, distance * distance * 2.6f / Mathf.Max(0.15f, facing));
        }

        /// <summary>키를 읽고, 켜져 있으면 빛을 시선에 맞춘다.</summary>
        private void LateUpdate()
        {
            if (Input.GetKeyDown(ToggleKey) && Time.timeScale > 0f && Cursor.lockState == CursorLockMode.Locked)
                Toggle();
            if (!on)
                return;

            if (Time.time >= nextCheck || Time.time < nextCheck - CheckSeconds)
            {
                nextCheck = Time.time + CheckSeconds;
                current = FindPlayer() ? BrightestOwned(Owns) : -1;
            }
            // 엔딩은 같은 카메라를 쓰고 플레이어 조작만 끄므로, 조작이 꺼지면 빛도 끈다.
            if (current < 0 || player == null || !player.isActiveAndEnabled || player.cameraTransform == null || (stats != null && stats.IsDead))
            {
                TurnOff();
                return;
            }
            Shine(Kinds[current], player.cameraTransform);
        }

        /// <summary>등을 켜거나 끈다. 가진 등이 없으면 아무 일도 하지 않는다. 밤 항해에 쓰도록 배를 몰 때도 켜진다.</summary>
        private void Toggle()
        {
            if (on)
            {
                TurnOff();
                return;
            }
            if (!FindPlayer() || !player.isActiveAndEnabled || (stats != null && stats.IsDead))
                return;

            current = BrightestOwned(Owns);
            if (current < 0)
                return;
            on = true;
            nextCheck = Time.time + CheckSeconds;
            CombatHudUI.ShowNotice(Kinds[current].itemName + "을 켰다");
        }

        /// <summary>빛을 끈다.</summary>
        private void TurnOff()
        {
            on = false;
            if (lamp != null)
                lamp.enabled = false;
        }

        /// <summary>가방에 이 이름의 물건이 있는가.</summary>
        private bool Owns(string itemName)
        {
            return ProgressionTracker.CountByName(inventory, itemName) > 0;
        }

        /// <summary>
        /// 이마 높이에서 시선 쪽으로 비춘다. 빛을 눈보다 앞과 위에 두어, 손에 든 물건이 원뿔 밖에 있게 한다.
        /// 세기는 가운데 보이는 곳에 맞추고, 둘레 네 방향에 가까운 벽이 있으면 그 벽에 맞춰 낮춘다.
        /// </summary>
        private void Shine(Kind kind, Transform view)
        {
            if (lamp == null)
            {
                lamp = gameObject.AddComponent<Light>();
                lamp.type = LightType.Spot;
                lamp.shadows = LightShadows.None;
                lamp.spotAngle = ConeAngle;
                lamp.innerSpotAngle = InnerConeAngle;
            }
            Vector3 eye = view.position;
            bool seen = Physics.Raycast(eye, view.forward, out RaycastHit hit, kind.range, ~0, QueryTriggerInteraction.Ignore);
            float ahead = seen ? Mathf.Clamp(hit.distance * 0.3f, 0.05f, 1f) : 1f;
            transform.SetPositionAndRotation(eye + view.up * 0.22f + view.forward * ahead, view.rotation);

            float gain = UnderwaterAmbience.IsUnderwater ? kind.waterGain : 1f;
            float target = IntensityAt(seen ? Vector3.Distance(transform.position, hit.point) : kind.range, kind.brightness);
            for (int i = 0; i < 4; i++)
            {
                Vector3 side = Quaternion.AngleAxis(i * 90f, view.forward)
                    * (Quaternion.AngleAxis(SideAngle, view.up) * view.forward);
                if (!Physics.Raycast(eye, side, out hit, kind.range, ~0, QueryTriggerInteraction.Ignore))
                    continue;
                Vector3 toward = hit.point - transform.position;
                target = Mathf.Min(target, SideLimit(toward.magnitude, -Vector3.Dot(hit.normal, toward.normalized)));
            }
            target = Mathf.Min(target * gain, kind.brightness);
            lamp.intensity = lamp.enabled ? Mathf.Lerp(lamp.intensity, target, 1f - Mathf.Exp(-8f * Time.deltaTime)) : target;
            lamp.range = kind.range;
            lamp.color = new Color(kind.r, kind.g, kind.b);
            lamp.enabled = true;
        }

        /// <summary>플레이어 참조를 찾는다. 씬이 바뀌면 다시 찾고, 못 찾으면 1초 쉬었다 찾는다.</summary>
        private bool FindPlayer()
        {
            if (player != null && inventory != null)
                return true;
            if (Time.unscaledTime < nextLookup)
                return false;

            nextLookup = Time.unscaledTime + 1f;
            player = FindAnyObjectByType<PlayerController>();
            inventory = FindAnyObjectByType<PlayerInventory>();
            stats = FindAnyObjectByType<SurvivalStats>();
            return player != null && inventory != null;
        }
    }
}
