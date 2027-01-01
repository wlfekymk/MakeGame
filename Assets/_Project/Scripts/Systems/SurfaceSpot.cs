using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 플레이어 앞에 물건을 놓을 자리. 마룻바닥, 동굴 바닥, 땅, 뗏목 갑판, 물 위를 같은 방법으로 찾는다.
    /// 버린 물건, 통발과 새덫, 궤짝이 함께 쓴다.
    /// </summary>
    public struct SurfaceSpot
    {
        public Vector3 position;
        public Vector3 normal;

        /// <summary>뗏목 갑판 위면 그 뗏목. 아니면 null.</summary>
        public RaftStructure raft;

        /// <summary>물 위인지. 이때 position.y는 잔잔한 수면이다.</summary>
        public bool water;

        /// <summary>물 깊이(m). 바닥이 없는 난바다면 999.</summary>
        public float depth;

        private const float ChestHeight = 1.1f;
        private const float ShallowWater = 0.35f;     // 이보다 얕으면 젖은 땅으로 본다
        private static readonly RaycastHit[] hits = new RaycastHit[24];

        /// <summary>플레이어가 보는 쪽으로 ahead만큼 앞의 자리. 사이에 벽이 있으면 벽 앞이다.</summary>
        public static SurfaceSpot Ahead(Transform player, float ahead)
        {
            Vector3 forward = Vector3.ProjectOnPlane(player.forward, Vector3.up).normalized;
            Vector3 chest = player.position + Vector3.up * ChestHeight;
            if (Nearest(chest, forward, ahead + 0.3f, player, false, out RaycastHit wall) && wall.normal.y < 0.5f)
                ahead = Mathf.Max(0f, wall.distance - 0.3f);
            return Below(chest + forward * ahead, player);
        }

        /// <summary>Ahead와 같지만, 배에 타고 있으면 바다가 아니라 갑판 위로 당겨 온다.</summary>
        public static SurfaceSpot AheadOrDeck(Transform player, float ahead)
        {
            SurfaceSpot spot = Ahead(player, ahead);
            if (!spot.water)
                return spot;
            Vector3 wanted = player.position + player.forward * ahead;
            SurfaceSpot deck = Below(DeckSeat.KeepOnDeck(player.position, wanted) + Vector3.up * ChestHeight, player);
            return deck.raft != null ? deck : spot;
        }

        /// <summary>from에서 아래로 처음 닿는 자리. ignore와 그 자식은 무시한다.</summary>
        public static SurfaceSpot Below(Vector3 from, Transform ignore)
        {
            float sea = OceanWaves.SeaLevel;
            var spot = new SurfaceSpot { position = from, normal = Vector3.up };
            bool floor = Nearest(from, Vector3.down, 60f, ignore, true, out RaycastHit hit);
            if (floor)
            {
                spot.position = hit.point;
                spot.normal = hit.normal;
                spot.raft = hit.collider.GetComponentInParent<RaftStructure>();
                if (spot.raft != null)
                    return spot;
            }

            float bottom = floor ? hit.point.y : float.MinValue;
            if (SeabedGenerator.TrySampleSeabed(from, out float seabed))
                bottom = Mathf.Max(bottom, seabed);
            if (bottom >= sea - ShallowWater || CaveVolume.IsCovered(from))
            {
                if (!floor)
                    spot.position = CaveVolume.SnapToGround(from);
                return spot;
            }

            spot.water = true;
            spot.depth = bottom > float.MinValue ? sea - bottom : 999f;
            spot.position = new Vector3(from.x, sea, from.z);
            spot.normal = Vector3.up;
            return spot;
        }

        /// <summary>몸이 있는 것(사람, 생물)과 트리거를 빼고 가장 먼저 닿는 충돌체를 찾는다.</summary>
        private static bool Nearest(Vector3 from, Vector3 direction, float length, Transform ignore, bool onlyRaftTiles, out RaycastHit nearest)
        {
            nearest = default;
            int count = Physics.RaycastNonAlloc(from, direction, hits, length,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hits[i];
                if (hit.distance >= best || hit.collider is CharacterController)
                    continue;
                Transform body = hit.collider.transform;
                if (ignore != null && body.IsChildOf(ignore))
                    continue;
                if (hit.collider.GetComponentInParent<HazardSource>() != null
                    || hit.collider.GetComponentInParent<HuntableCreature>() != null)
                    continue;
                // 바닥판이 없는 곳(승선 발판 등)은 배가 떠날 때 사라지므로 바닥으로 치지 않는다.
                if (onlyRaftTiles)
                {
                    var raft = hit.collider.GetComponentInParent<RaftStructure>();
                    if (raft != null && !OverTile(raft, hit.point))
                        continue;
                }
                best = hit.distance;
                nearest = hit;
            }
            return best < float.MaxValue;
        }

        /// <summary>그 점이 바로 선 뗏목의 바닥판 위인지.</summary>
        public static bool OverTile(RaftStructure raft, Vector3 point)
        {
            if (raft.IsCapsized)
                return false;
            Vector3 local = raft.transform.InverseTransformPoint(point);
            return raft.HasBaseTileAt(Mathf.FloorToInt(local.x / RaftStructure.BaseTilePitch),
                Mathf.FloorToInt(local.z / RaftStructure.BaseTilePitch));
        }
    }
}
