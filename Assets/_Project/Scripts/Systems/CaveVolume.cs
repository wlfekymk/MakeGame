using System.Collections.Generic;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 걸어 들어가는 육지 동굴의 영역 표시. 동굴 모델의 루트에 하나 붙이고 방과 입구의 자리를 적는다.
    /// 건축, 실내 판정, 비가 이 값만 보고 "여기는 동굴 안"인지 안다.
    ///
    /// 약속:
    ///  · 좌표는 전부 이 트랜스폼의 로컬 값(m)이다. 트랜스폼은 크기 1, 회전은 y축만 쓴다.
    ///  · 방(rooms)은 서로 조금씩 겹치게 놓는다. 굽은 통로는 돌린 상자를 이어서 만든다.
    ///  · 입구(openings)는 바깥과 통하는 구멍 **전부**다. 하나라도 빠지면 뚫린 동굴이 집으로 인정된다.
    ///    입구의 폭 안쪽 끝은 방 상자 안에 들어 있어야 한다.
    ///  · 동굴 모델의 충돌체는 이 오브젝트의 자식으로 둔다(이름은 자유). 바닥, 벽, 천장이 건축 대상이 된다.
    ///  · 충돌체가 없어도 동작한다. 그때는 방에 적은 바닥 높이를 쓴다(모델 없이 시험할 때).
    ///
    /// 물리 트리거가 아니라 좌표 계산으로 판정하는 이유는 AirPocketZone과 같다(CharacterController의
    /// 트리거 이벤트는 믿을 수 없다). 저장하는 상태는 없다.
    /// </summary>
    [DisallowMultipleComponent]
    public class CaveVolume : MonoBehaviour
    {
        /// <summary>동굴 방 또는 통로 한 토막. y축으로만 돌릴 수 있는 상자다.</summary>
        [System.Serializable]
        public class Room
        {
            [Tooltip("바닥면의 가운데(로컬). y가 걸어 다니는 바닥 높이다.")]
            public Vector3 floorCenter;

            [Tooltip("바닥의 가로(x)와 세로(z) 길이(m).")]
            public Vector2 size = new Vector2(6f, 6f);

            [Tooltip("바닥에서 천장까지의 높이(m).")]
            public float height = 3.5f;

            [Tooltip("상자의 회전(도, 로컬 y축).")]
            public float yaw;

            [Tooltip("천장이 뚫려 하늘이 보이는 자리. 비가 들어오고, 지붕을 덮어야 실내가 된다.\n" +
                "큰 방 안에 뚫린 부분만 작은 상자로 겹쳐 놓으면 그 자리만 뚫린 것으로 본다.")]
            public bool openSky;
        }

        /// <summary>바깥과 통하는 입구 하나.</summary>
        [System.Serializable]
        public class Opening
        {
            [Tooltip("입구 바닥의 가운데(로컬).")]
            public Vector3 floorCenter;

            [Tooltip("동굴 안에서 바깥을 향하는 방향(도, 로컬 y축. 0 = +Z).")]
            public float yaw;

            [Tooltip("입구 폭(m). 벽 2칸(4m)으로 막을 수 있게 2~4m를 권한다.")]
            public float width = 3f;

            [Tooltip("입구 높이(m). 벽 한 층(2.5m)에 맞춘다.")]
            public float height = 3f;
        }

        [Header("방과 통로")]
        public List<Room> rooms = new List<Room>();

        [Header("바깥과 통하는 입구 전부")]
        public List<Opening> openings = new List<Opening>();

        /// <summary>바닥이 울퉁불퉁해 발이 적힌 바닥보다 조금 낮아도 안으로 본다.</summary>
        private const float FloorSlack = 0.6f;

        /// <summary>바닥을 잴 때 방 바닥에서 아래로 더 훑는 깊이(물웅덩이, 패인 곳).</summary>
        private const float FloorProbeDepth = 2f;

        /// <summary>입구에서 이만큼 들어오면 바깥 소리가 가장 작아진다(m).</summary>
        private const float FullDepthDistance = 6f;

        private const string TerrainNamePrefix = "Island_";

        private static readonly List<CaveVolume> activeCaves = new List<CaveVolume>();
        private static readonly RaycastHit[] floorHits = new RaycastHit[16];

        /// <summary>동굴이 생기거나 사라질 때마다 오른다. 실내 판정 캐시를 버리는 기준이다.</summary>
        public static int Version { get; private set; }

        /// <summary>도메인 리로드를 끈 플레이 모드에서 이전 실행의 동굴이 남지 않게 비운다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStaticRegistry()
        {
            activeCaves.Clear();
            Version = 0;
        }

        /// <summary>켜질 때 등록부에 오른다.</summary>
        private void OnEnable()
        {
            if (!activeCaves.Contains(this))
                activeCaves.Add(this);
            Version++;
        }

        /// <summary>꺼질 때 등록부에서 빠진다(월드를 다시 만들 때 옛 동굴이 바로 빠진다).</summary>
        private void OnDisable()
        {
            activeCaves.Remove(this);
            Version++;
        }

        // ── 어디가 동굴 안인가 ─────────────────────────────────────────────────

        /// <summary>이 월드 좌표를 품은 동굴. 없으면 null이다.</summary>
        public static CaveVolume At(Vector3 worldPos)
        {
            for (int i = 0; i < activeCaves.Count; i++)
            {
                CaveVolume cave = activeCaves[i];
                if (cave != null && cave.FindRoom(cave.transform.InverseTransformPoint(worldPos)) != null)
                    return cave;
            }
            return null;
        }

        /// <summary>동굴 천장 아래라 비가 닿지 않는 자리인지. 입구가 열려 있어도 참이다.</summary>
        public static bool IsCovered(Vector3 worldPos)
        {
            CaveVolume cave = At(worldPos);
            return cave != null && !cave.IsOpenSkyAt(worldPos);
        }

        /// <summary>
        /// 동굴 안에 얼마나 들어왔는지(0 = 밖이거나 입구, 1 = 가장 가까운 입구에서 6m 넘게 안쪽). 소리에 쓴다.
        /// 뚫린 천장 아래는 바깥 소리가 위에서 들어오므로 절반까지만 오른다.
        /// </summary>
        public static float DepthAt(Vector3 worldPos)
        {
            CaveVolume cave = At(worldPos);
            if (cave == null)
                return 0f;

            Vector3 local = cave.transform.InverseTransformPoint(worldPos);
            float nearest = float.MaxValue;
            for (int i = 0; i < cave.openings.Count; i++)
                nearest = Mathf.Min(nearest, DistanceToOpening(cave.openings[i], local));

            float depth = Mathf.Clamp01(nearest / FullDepthDistance);
            return cave.IsOpenSkyAt(worldPos) ? Mathf.Min(depth, 0.5f) : depth;
        }

        /// <summary>입구의 폭을 이은 선까지의 수평 거리(로컬 좌표).</summary>
        private static float DistanceToOpening(Opening opening, Vector3 local)
        {
            float dx = local.x - opening.floorCenter.x;
            float dz = local.z - opening.floorCenter.z;
            float sin = Mathf.Sin(opening.yaw * Mathf.Deg2Rad);
            float cos = Mathf.Cos(opening.yaw * Mathf.Deg2Rad);
            float outward = dx * sin + dz * cos;
            float sideways = Mathf.Max(0f, Mathf.Abs(dx * cos - dz * sin) - opening.width * 0.5f);
            return Mathf.Sqrt(outward * outward + sideways * sideways);
        }

        /// <summary>이 자리의 천장이 뚫려 있는지(위에서 내려다본 위치만 본다).</summary>
        public bool IsOpenSkyAt(Vector3 worldPos)
        {
            Vector3 local = transform.InverseTransformPoint(worldPos);
            for (int i = 0; i < rooms.Count; i++)
            {
                if (rooms[i].openSky && ContainsHorizontally(rooms[i], local))
                    return true;
            }
            return false;
        }

        /// <summary>높이를 무시하고 위에서 내려다봤을 때 방이나 통로 안인지.</summary>
        public bool ContainsHorizontally(Vector3 worldPos)
        {
            Vector3 local = transform.InverseTransformPoint(worldPos);
            for (int i = 0; i < rooms.Count; i++)
            {
                if (ContainsHorizontally(rooms[i], local))
                    return true;
            }
            return false;
        }

        /// <summary>로컬 좌표를 품은 방. 겹친 방이 여럿이면 바닥이 가장 가까운 방을 고른다.</summary>
        private Room FindRoom(Vector3 local)
        {
            Room best = null;
            float bestDelta = float.MaxValue;
            for (int i = 0; i < rooms.Count; i++)
            {
                Room room = rooms[i];
                float up = local.y - room.floorCenter.y;
                if (up < -FloorSlack || up > room.height || !ContainsHorizontally(room, local))
                    continue;

                float delta = Mathf.Abs(up);
                if (delta >= bestDelta)
                    continue;

                bestDelta = delta;
                best = room;
            }
            return best;
        }

        /// <summary>로컬 좌표가 방 상자의 바닥 넓이 안인지(높이는 보지 않는다).</summary>
        private static bool ContainsHorizontally(Room room, Vector3 local)
        {
            float dx = local.x - room.floorCenter.x;
            float dz = local.z - room.floorCenter.z;
            float sin = Mathf.Sin(room.yaw * Mathf.Deg2Rad);
            float cos = Mathf.Cos(room.yaw * Mathf.Deg2Rad);
            return Mathf.Abs(dx * cos - dz * sin) <= room.size.x * 0.5f
                && Mathf.Abs(dx * sin + dz * cos) <= room.size.y * 0.5f;
        }

        // ── 바닥 ───────────────────────────────────────────────────────────────

        /// <summary>
        /// 동굴 안이면 그 자리의 동굴 바닥 높이를 준다. 천장 아래에서 재므로 동굴 위 산등성이를
        /// 바닥으로 읽지 않는다. 동굴 밖이면 false이고, 부르는 쪽이 예전 방식으로 잰다.
        /// </summary>
        public static bool TryGetFloor(Vector3 worldPos, out float floorY)
        {
            floorY = 0f;
            CaveVolume cave = At(worldPos);
            if (cave == null)
                return false;

            Room room = cave.FindRoom(cave.transform.InverseTransformPoint(worldPos));
            float roomFloorY = cave.transform.position.y + room.floorCenter.y;
            float top = Mathf.Min(worldPos.y + 1f, roomFloorY + room.height - 0.1f);
            floorY = roomFloorY;

            int count = Physics.RaycastNonAlloc(new Vector3(worldPos.x, top, worldPos.z), Vector3.down, floorHits,
                top - roomFloorY + FloorProbeDepth, ~0, QueryTriggerInteraction.Ignore);

            float closest = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = floorHits[i];
                if (hit.collider == null || hit.distance >= closest || hit.normal.y < 0.5f)
                    continue;
                if (!IsCaveCollider(hit.collider.transform)
                    && !hit.collider.gameObject.name.StartsWith(TerrainNamePrefix, System.StringComparison.Ordinal))
                    continue;

                closest = hit.distance;
                floorY = hit.point.y;
            }
            return true;
        }

        /// <summary>설치물을 내려놓을 높이로 옮긴다. 동굴 안이면 동굴 바닥, 아니면 섬 지형이다.</summary>
        public static Vector3 SnapToGround(Vector3 worldPos)
        {
            return TryGetFloor(worldPos, out float floorY)
                ? new Vector3(worldPos.x, floorY, worldPos.z)
                : TerrainSampler.SnapToGround(worldPos);
        }

        /// <summary>이 충돌체가 동굴 모델의 일부인지(부모를 거슬러 올라가며 본다).</summary>
        public static bool IsCaveCollider(Transform t)
        {
            if (activeCaves.Count == 0)
                return false;

            for (; t != null; t = t.parent)
            {
                for (int i = 0; i < activeCaves.Count; i++)
                {
                    if (activeCaves[i] != null && ReferenceEquals(activeCaves[i].transform, t))
                        return true;
                }
            }
            return false;
        }

        // ── 입구 ───────────────────────────────────────────────────────────────

        /// <summary>입구 바닥 가운데의 월드 좌표.</summary>
        public Vector3 OpeningPosition(int index)
        {
            return transform.TransformPoint(openings[index].floorCenter);
        }

        /// <summary>입구가 바깥을 향하는 월드 방향(도).</summary>
        public float OpeningYaw(int index)
        {
            return transform.eulerAngles.y + openings[index].yaw;
        }
    }
}
