using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 먼바다를 항해한 시간을 재어, 때가 되면 상어 한 마리를 배로 보낸다.
    /// 상어의 움직임은 HazardBrain.RaftRam이 맡는다.
    /// </summary>
    public class SharkRaid : MonoBehaviour
    {
        private const float CheckSeconds = 1f;
        private const float StartDistance = 60f;
        private const float ShoreProbe = 45f;
        private const float BossClearance = 150f;
        private const float MinSpeed = 0.3f;

        private static SharkRaid instance;

        private float sailed;
        private float wait;
        private float checkTimer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (instance != null)
                return;
            var go = new GameObject("SharkRaid");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<SharkRaid>();
            instance.wait = SharkRamRules.FirstDelay(Random.value);
        }

        private void Update()
        {
            checkTimer += Time.deltaTime;
            if (checkTimer < CheckSeconds)
                return;
            float passed = checkTimer;
            checkTimer = 0f;

            RaftStructure raft = FindRiddenRaft();
            if (raft == null || raft.Sailing.Speed < MinSpeed || !CanRam(raft) || !IsOpenSea(raft.transform.position))
                return;
            sailed += passed;
            // 그림자나 고래를 만나는 중이면 끝날 때까지 미룬다.
            if (sailed >= wait && FindAnyObjectByType<DeepCreatureVisual>() == null && Send(raft))
            {
                sailed = 0f;
                wait = SharkRamRules.NextDelay(Random.value);
            }
        }

        /// <summary>기다리지 않고 바로 습격을 시작한다(자동 검사와 촬영용). 배에 타고 깊은 바다에 있어야 한다.</summary>
        public static bool StartNow()
        {
            RaftStructure raft = FindRiddenRaft();
            return raft != null && CanRam(raft) && Send(raft);
        }

        /// <summary>습격을 시작하거나 이어 갈 수 있는 배인지. 얕은 물, 좌초, 뒤집힘이면 아니다.</summary>
        public static bool CanRam(RaftStructure raft)
        {
            return raft != null && raft.Exists && raft.IsPlaced && raft.Sailing != null && raft.Sailing.HasLaunched
                && !raft.Sailing.IsBeached && !raft.IsCapsized && raft.IsRiderAboard && IsDeep(raft.transform.position);
        }

        /// <summary>바닥이 상어가 다닐 만큼 깊은지. 섬 둘레 밖의 난바다는 늘 깊다.</summary>
        public static bool IsDeep(Vector3 at)
        {
            return !SeabedGenerator.TrySampleSeabed(at, out float bed) || bed < OceanWaves.SeaLevel - SharkRamRules.MinDepth;
        }

        private static bool IsOpenSea(Vector3 at)
        {
            return IsDeep(at + Vector3.right * ShoreProbe) && IsDeep(at + Vector3.left * ShoreProbe)
                && IsDeep(at + Vector3.forward * ShoreProbe) && IsDeep(at + Vector3.back * ShoreProbe);
        }

        private static RaftStructure FindRiddenRaft()
        {
            foreach (RaftStructure raft in RaftStructure.All)
            {
                if (raft != null && raft.IsPlaced && raft.Sailing != null && raft.IsRiderAboard)
                    return raft;
            }
            return null;
        }

        /// <summary>배 뒤쪽 비스듬한 곳에 상어를 데려온다. 보스가 가까우면 겹치지 않게 미룬다.</summary>
        private static bool Send(RaftStructure raft)
        {
            Vector3 at = raft.transform.position;
            HazardBrain shark = HazardSource.FindRaider(at, BossClearance);
            if (shark == null)
                return false;
            Vector3 behind = Quaternion.Euler(0f, 180f + Random.Range(-70f, 70f), 0f) * raft.Sailing.HullForward;
            Vector3 from = at + behind * StartDistance;
            return IsDeep(from) && shark.BeginRaid(raft, from);
        }
    }
}
