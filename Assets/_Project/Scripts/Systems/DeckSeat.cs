using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 배 위에 놓은 시설(제작대, 훈연기, 밭, 모닥불, 물 증류기, 쉼터)을 갑판에 붙인다.
    /// 붙은 시설은 배의 자식이 되어 함께 움직이고 기울며, 무게로도 잡힌다.
    /// 부모를 바꾸는 것은 Start에서 한다. 놓는 순간(Awake, 활성화 중)에는 계층을 바꾸지 않는다.
    /// </summary>
    public class DeckSeat : MonoBehaviour
    {
        /// <summary>갑판 윗면에서 이만큼 아래, 위까지를 "배 위에 놓았다"로 본다(m).</summary>
        private const float Below = 0.8f;
        private const float Above = 3.5f;

        /// <summary>칸 가장자리에서 띄우는 거리(m).</summary>
        private const float EdgeInset = 0.6f;

        private RaftStructure raft;
        private Vector3 localPosition;
        private Quaternion localRotation;

        /// <summary>
        /// 배 위라면 갑판에 붙이고 true. 아니면 아무것도 바꾸지 않고 false.
        /// keepHeight면 높이는 그대로 둔다(원점이 바닥이 아닌 시설).
        /// </summary>
        public static bool TrySeat(Transform target, bool keepHeight)
        {
            if (target.GetComponent<DeckSeat>() != null)
                return true; // 훈연기에 붙는 모닥불처럼 같은 물체에서 두 번 불린 경우

            RaftStructure raft = FindDeckUnder(target.position, out Vector3 local);
            if (raft == null)
                return false;

            if (!keepHeight)
                local.y = raft.DeckTopLocalY;

            DeckSeat seat = target.gameObject.AddComponent<DeckSeat>();
            seat.raft = raft;
            seat.localPosition = local;
            seat.localRotation = Quaternion.Euler(0f, target.eulerAngles.y - raft.AnchorYaw, 0f);
            target.SetPositionAndRotation(raft.transform.TransformPoint(local),
                raft.transform.rotation * seat.localRotation);
            return true;
        }

        private void Start()
        {
            if (raft == null)
                return;

            transform.SetParent(raft.PlacedStructures, false);
            transform.localPosition = localPosition;
            transform.localRotation = localRotation;
        }

        /// <summary>갑판에서 떼어 낸다(끌어서 옮기거나 물에 떨어질 때). 붙어 있지 않았으면 아무 일도 없다.</summary>
        public static void Leave(Transform target)
        {
            DeckSeat seat = target.GetComponent<DeckSeat>();
            if (seat == null)
                return;
            DestroyImmediate(seat);     // 같은 프레임에 다시 붙일 수 있어야 한다
            target.SetParent(null, true);
        }

        /// <summary>
        /// 배에 서서 놓는 물건은 배 위에 놓이게 한다. 바로 앞이 바다라면 갑판이 나올 때까지 당겨 온다.
        /// 배에 타고 있지 않으면 wanted를 그대로 돌려준다.
        /// </summary>
        public static Vector3 KeepOnDeck(Vector3 from, Vector3 wanted)
        {
            RaftStructure raft = FindDeckUnder(from, out Vector3 start);
            if (raft == null || !raft.IsRiderAboard)
                return wanted;

            Vector3 end = raft.transform.InverseTransformPoint(wanted);
            Vector3 best = start;
            for (int i = 10; i >= 3; i--)
            {
                float t = i / 10f;
                Vector3 p = new Vector3(Mathf.Lerp(start.x, end.x, t), 0f, Mathf.Lerp(start.z, end.z, t));
                if (!HasRoom(raft, p))
                    continue;
                best = p;
                break;
            }

            best.y = raft.DeckTopLocalY;
            return raft.transform.TransformPoint(best);
        }

        /// <summary>저장할 위치. 갑판에 붙은 시설은 파도와 기울기를 뺀, 잔잔할 때의 자리로 적는다.</summary>
        public static Vector3 SavePosition(Transform target)
        {
            DeckSeat seat = target.GetComponent<DeckSeat>();
            return seat == null || seat.raft == null
                ? target.position
                : seat.raft.AnchorPosition + Quaternion.Euler(0f, seat.raft.AnchorYaw, 0f) * seat.localPosition;
        }

        public static float SaveYaw(Transform target)
        {
            DeckSeat seat = target.GetComponent<DeckSeat>();
            return seat == null || seat.raft == null
                ? target.eulerAngles.y
                : seat.raft.AnchorYaw + seat.localRotation.eulerAngles.y;
        }

        private static RaftStructure FindDeckUnder(Vector3 world, out Vector3 local)
        {
            var rafts = RaftStructure.All;
            for (int i = 0; i < rafts.Count; i++)
            {
                RaftStructure raft = rafts[i];
                if (raft == null || !raft.IsPlaced)
                    continue;

                local = raft.transform.InverseTransformPoint(world);
                float height = local.y - raft.DeckTopLocalY;
                if (height >= -Below && height <= Above && HasTile(raft, local.x, local.z))
                    return raft;
            }

            local = Vector3.zero;
            return null;
        }

        private static bool HasRoom(RaftStructure raft, Vector3 p)
        {
            return HasTile(raft, p.x - EdgeInset, p.z - EdgeInset) && HasTile(raft, p.x + EdgeInset, p.z - EdgeInset)
                && HasTile(raft, p.x - EdgeInset, p.z + EdgeInset) && HasTile(raft, p.x + EdgeInset, p.z + EdgeInset);
        }

        private static bool HasTile(RaftStructure raft, float x, float z)
        {
            return raft.HasBaseTileAt(Mathf.FloorToInt(x / RaftStructure.BaseTilePitch),
                Mathf.FloorToInt(z / RaftStructure.BaseTilePitch));
        }
    }
}
