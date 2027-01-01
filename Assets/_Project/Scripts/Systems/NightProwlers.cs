using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 위험한 밤에 플레이어를 찾아오는 적을 만들고, 날이 밝으면 거둔다. 섬에 원래 있는 적과 달리 저장하지 않는다.
    /// 집 안이나 동굴, 모닥불 곁, 물 위에 있는 동안에는 새로 오지 않는다.
    /// </summary>
    public class NightProwlers : MonoBehaviour
    {
        private const float FirstDelaySeconds = 25f;
        private const float NextDelaySeconds = 55f;
        private const float RetrySeconds = 4f;
        private const float MinDistance = 34f;
        private const float MaxDistance = 48f;
        private const int SpotTries = 12;

        /// <summary>플레이어와 높이가 이보다 다르면 길이 이어지지 않는다고 본다(m).</summary>
        private const float MaxHeightGap = 9f;

        /// <summary>물가에서 이만큼은 높은 땅에만 놓는다(m).</summary>
        private const float MinAboveSea = 0.6f;

        /// <summary>식인종은 이 번째 밤부터 온다.</summary>
        private const int CannibalNight = 3;

        private static bool hintShown;

        private readonly List<HazardSource> prowlers = new List<HazardSource>();
        private readonly System.Random rng = new System.Random();
        private WorldMapManager world;
        private float timer;
        private float nextLookup;
        private int night = -1;
        private int spawnedTonight;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => hintShown = false;

        /// <summary>게임이 시작되면 씬 전환에도 남는 오브젝트 하나를 만든다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            var go = new GameObject("NightProwlers");
            DontDestroyOnLoad(go);
            go.AddComponent<NightProwlers>();
        }

        private void Update()
        {
            if (Time.deltaTime <= 0f)
                return;

            if (!NightRules.IsDangerous)
            {
                night = -1;
                if (prowlers.Count > 0)
                    Withdraw();
                return;
            }

            // 새 밤이거나, 저장을 불러와 다른 밤이 됐다.
            if (night != NightRules.NightNumber)
            {
                night = NightRules.NightNumber;
                spawnedTonight = 0;
                timer = FirstDelaySeconds;
                ShowHint();
            }

            timer -= Time.deltaTime;
            if (timer > 0f)
                return;

            Transform player = GroundWalker.FindPlayer();
            IslandInstance island = player != null ? FindIsland(player.position) : null;
            if (island == null)
            {
                timer = RetrySeconds;
                return;
            }

            if (spawnedTonight >= NightRules.ProwlerCount(night, GameSettings.Difficulty, island.isStartingIsland))
                return;

            if (IsSheltered(player.position) || !TryFindSpot(player.position, out Vector3 spot))
            {
                timer = RetrySeconds;
                return;
            }

            // spawnOrder가 음수라 저장 대상에서 빠진다(SaveLoadController.SaveHazardsAndCreatures).
            HazardSource hazard = world.hazardSpawner.SpawnHazardAtPosition(PickType(island.isStartingIsland), spot,
                world.transform, rng, island.islandId, -1);
            hazard.Prowling = true;
            NightProwlerCues.Attach(hazard);
            prowlers.Add(hazard);
            spawnedTonight++;
            timer = NextDelaySeconds;
        }

        /// <summary>둘째 밤이 되면 한 번 알려 준다.</summary>
        private static void ShowHint()
        {
            if (hintShown)
                return;
            hintShown = true;
            MakeGame.UI.SaveNoticeUI.Show("어두워지면 짐승들이 찾아다닙니다. 불을 피운 모닥불 곁은 안전합니다.");
        }

        /// <summary>날이 밝았다. 싸우는 중이 아닌 것부터 거둔다.</summary>
        private void Withdraw()
        {
            for (int i = prowlers.Count - 1; i >= 0; i--)
            {
                HazardSource hazard = prowlers[i];
                if (hazard != null)
                {
                    if (hazard.IsActive && hazard.TryGetComponent(out HazardBrain brain) && !brain.Unaware)
                        continue;
                    hazard.gameObject.SetActive(false);
                    Destroy(hazard.gameObject);
                }
                prowlers.RemoveAt(i);
            }
        }

        /// <summary>그 자리를 품은 섬. 바다 위이거나 월드가 아직 없으면 null이다.</summary>
        private IslandInstance FindIsland(Vector3 position)
        {
            if (world == null)
            {
                if (Time.unscaledTime < nextLookup)
                    return null;
                nextLookup = Time.unscaledTime + 1f;
                world = FindAnyObjectByType<WorldMapManager>();
            }
            if (world == null || world.hazardSpawner == null)
                return null;

            foreach (IslandInstance island in world.islands)
            {
                float dx = island.mapPosition.x - position.x, dz = island.mapPosition.z - position.z;
                float radius = IslandSizeMetrics.GetTerrainRadius(island.size);
                if (dx * dx + dz * dz < radius * radius)
                    return island;
            }
            return null;
        }

        /// <summary>적이 새로 찾아오지 않는 자리인지(집 안, 동굴, 모닥불 곁).</summary>
        private static bool IsSheltered(Vector3 position)
        {
            return NightRules.IsFirelit(position) || CaveVolume.IsCovered(position)
                || BuildingSystem.IsInsideEnclosedStructure(position);
        }

        /// <summary>플레이어에게서 떨어진, 걸어올 수 있는 마른 땅을 찾는다.</summary>
        private bool TryFindSpot(Vector3 player, out Vector3 spot)
        {
            for (int i = 0; i < SpotTries; i++)
            {
                float angle = rng.NextFloat(0f, Mathf.PI * 2f);
                float distance = rng.NextFloat(MinDistance, MaxDistance);
                var wanted = new Vector3(player.x + Mathf.Cos(angle) * distance, player.y, player.z + Mathf.Sin(angle) * distance);
                spot = SpawnLandPlacement.SnapToGroundWithHit(wanted, out bool hit);
                if (hit && spot.y > world.seaLevel + MinAboveSea && Mathf.Abs(spot.y - player.y) < MaxHeightGap
                    && IslandTerrainForms.IsWalkable(spot) && !IsSheltered(spot))
                    return true;
            }
            spot = player;
            return false;
        }

        /// <summary>오늘 밤 찾아올 종류. 시작 섬에는 작은 것만 온다.</summary>
        private HazardType PickType(bool startingIsland)
        {
            if (!startingIsland && night >= CannibalNight && rng.NextValue01() < 0.4f)
                return HazardType.Cannibal;
            return rng.NextValue01() < 0.5f ? HazardType.Scorpion : HazardType.VenomousSnake;
        }
    }
}
