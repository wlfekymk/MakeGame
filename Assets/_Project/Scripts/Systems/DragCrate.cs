using System.Collections.Generic;
using UnityEngine;
using MakeGame.Player;
using MakeGame.UI;

namespace MakeGame.Systems
{
    /// <summary>
    /// 끌고 다니는 궤짝. 상자처럼 E로 열고, Shift+E로 끈을 잡으면 뒤를 따라온다. 끄는 동안 E를 누르면 놓는다.
    /// 물에 뜨고, 뗏목 갑판 위에서 놓으면 배에 붙어 무게와 기울기에 들어간다(DeckSeat).
    /// 내용물은 StorageChest가 맡는다.
    /// </summary>
    public class DragCrate : MonoBehaviour
    {
        public const string KitItemName = "궤짝키트";

        private const float LiftSpeed = 4f;            // 턱이나 갑판을 오르내리는 빠르기(m/s)
        private const float StepUp = 1.3f;
        private const float BobDistance = 90f;
        private const int RopePoints = 17;

        /// <summary>끈이 묶인 자리. 끌개 모델(cratesled)의 가로대에 감긴 매듭이다.</summary>
        private static readonly Vector3 TowKnot = new Vector3(0f, 0.122f, 0.545f);

        private static readonly List<DragCrate> active = new List<DragCrate>();
        private static readonly RaycastHit[] hits = new RaycastHit[16];
        private static Material ropeMaterial;

        /// <summary>세워져 있는 궤짝(저장용).</summary>
        public static IReadOnlyList<DragCrate> Active => active;

        /// <summary>지금 끌고 있는 궤짝. 없으면 null.</summary>
        public static DragCrate Dragged { get; private set; }

        /// <summary>끄는 동안의 걸음과 헤엄 배율. 끌지 않으면 1.</summary>
        public static float SpeedFactor => Dragged != null ? CrateTow.SpeedFactor(Dragged.cargoUnits, Dragged.Floating) : 1f;

        private StorageChest chest;
        private PlayerController player;
        private LineRenderer rope;
        private float cargoUnits;

        public StorageChest Chest => chest;
        public bool Floating { get; private set; }
        public bool OnDeck => GetComponent<DeckSeat>() != null || transform.parent != null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            active.Clear();
            Dragged = null;
            ropeMaterial = null;
        }

        private void OnEnable()
        {
            active.Add(this);
            StorageChest.TierChanged += OnTierChanged;
        }

        private void OnDisable()
        {
            active.Remove(this);
            StorageChest.TierChanged -= OnTierChanged;
            if (Dragged == this)
                Dragged = null;
        }

        /// <summary>궤짝을 세운다. 처음 놓을 때와 저장을 불러올 때 함께 쓴다.</summary>
        public static DragCrate Create(Vector3 position, float yaw, StorageChestState state, bool floating, bool onDeck)
        {
            var go = new GameObject("DragCrate");
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            var crate = go.AddComponent<DragCrate>();
            crate.chest = go.AddComponent<StorageChest>();
            if (state != null)
                crate.chest.Bind(state);
            crate.Floating = floating;
            crate.MeasureCargo();
            crate.Rebuild();
            if (onDeck)
                DeckSeat.TrySeat(go.transform, true);
            return crate;
        }

        /// <summary>불러오기 전에 모두 치운다.</summary>
        public static void ClearAll()
        {
            for (int i = active.Count - 1; i >= 0; i--)
                Destroy(active[i].gameObject);
            active.Clear();
            Dragged = null;
        }

        /// <summary>등급에 맞는 상자 모습과 밑의 끌개를 만든다.</summary>
        private void Rebuild()
        {
            BuildPieceVisualBuilder.RebuildChest(gameObject, chest.Tier);
            StationModels.Attach(transform, "cratesled");
        }

        private void OnTierChanged(StorageChest changed)
        {
            if (changed == chest)
                Rebuild();
        }

        private void MeasureCargo()
        {
            cargoUnits = 0f;
            foreach (InventoryItem item in chest.State.items)
            {
                if (item != null && item.data != null)
                    cargoUnits += RaftLoadCatalog.GetItemUnits(item.data.itemName);
            }
        }

        // ── 끈 잡기와 놓기 ───────────────────────────────────────────────────────

        /// <summary>끈을 잡는다.</summary>
        public void Grab()
        {
            if (Dragged != null)
                Dragged.Release();
            if (player == null)
                player = FindAnyObjectByType<PlayerController>();
            if (player == null || player.MovementSuspended)
                return;
            DeckSeat.Leave(transform);
            MeasureCargo();
            SetSolid(false);
            Dragged = this;
            AudioManager.Instance?.PlayPickup();
            CombatHudUI.ShowNotice("끈을 잡았다. E를 누르면 놓는다");
        }

        /// <summary>끈을 놓는다. 갑판 위면 배에 붙인다.</summary>
        public void Release()
        {
            if (Dragged != this)
                return;
            Dragged = null;
            SetSolid(true);
            // 턱을 오르내리던 중이면 공중에 남지 않게 바닥에 내린다.
            if (!Floating)
            {
                Vector3 at = transform.position;
                at.y = SurfaceSpot.Below(at + Vector3.up * StepUp, transform).position.y;
                transform.position = at;
            }
            if (rope != null)
                rope.enabled = false;
            if (transform.parent != null)
            {
                transform.SetParent(null, true);
                if (DeckSeat.TrySeat(transform, true))
                    CombatHudUI.ShowNotice("궤짝을 배에 실었다");
            }
            AudioManager.Instance?.PlayPickup();
        }

        /// <summary>끄는 동안에는 몸이 걸리지 않게 충돌체를 트리거로 바꾼다.</summary>
        private void SetSolid(bool solid)
        {
            foreach (BoxCollider box in GetComponents<BoxCollider>())
                box.isTrigger = !solid;
        }

        // ── 따라오기 ─────────────────────────────────────────────────────────────

        /// <summary>플레이어와 배가 움직인 뒤에 따라온다.</summary>
        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;
            if (Dragged == this)
                Follow(dt);
            else if (Floating)
                Bob();
        }

        private void Follow(float dt)
        {
            if (player == null || player.MovementSuspended || !player.isActiveAndEnabled)
            {
                Release();
                return;
            }

            Vector3 at = transform.position;
            Vector3 step = CrateTow.Pull(at, player.transform.position);
            if (step != Vector3.zero && !Blocked(at, step))
                at += step;
            Vector3 gap = player.transform.position - at;
            if (new Vector2(gap.x, gap.z).magnitude > CrateTow.SlipDistance || Mathf.Abs(gap.y) > 6f)
            {
                CombatHudUI.ShowNotice("궤짝이 걸려 끈을 놓쳤다");
                Release();
                return;
            }

            SurfaceSpot spot = SurfaceSpot.Below(at + Vector3.up * StepUp, transform);
            Floating = spot.water;
            Transform deck = spot.raft != null ? spot.raft.DeckRoot : null;
            if (transform.parent != deck)
                transform.SetParent(deck, true);

            float y = spot.water ? OceanWaves.VisualSurfaceY(at, OceanWaves.SeaLevel) - CrateTow.Draft(cargoUnits) : spot.position.y;
            at.y = Mathf.MoveTowards(at.y, y, LiftSpeed * dt);

            Vector3 heading = player.transform.position - at;
            heading.y = 0f;
            Quaternion turn = transform.rotation;
            if (step != Vector3.zero && heading.sqrMagnitude > 0.01f)
                turn = Quaternion.FromToRotation(Vector3.up, spot.normal.y > 0.5f ? spot.normal : Vector3.up)
                    * Quaternion.LookRotation(heading);
            transform.SetPositionAndRotation(at, Quaternion.Slerp(transform.rotation, turn, 1f - Mathf.Exp(-7f * dt)));
            DrawRope();
        }

        /// <summary>끌려갈 쪽이 벽이나 바위로 막혔는지. 비탈과 뗏목의 옆면은 타고 오른다.</summary>
        private bool Blocked(Vector3 at, Vector3 step)
        {
            int count = Physics.SphereCastNonAlloc(at + Vector3.up * 0.5f, 0.26f, step.normalized, hits,
                step.magnitude + 0.3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hits[i];
                // distance 0은 이미 겹친 것이라 어느 쪽이 막혔는지 알 수 없다. 갇히지 않게 지나가게 둔다.
                if (hit.distance <= 0f || hit.normal.y > 0.35f || hit.collider is CharacterController
                    || hit.collider.transform.IsChildOf(transform))
                    continue;
                var raft = hit.collider.GetComponentInParent<RaftStructure>();
                if (raft != null && raft.transform.InverseTransformPoint(hit.point).y <= raft.DeckTopLocalY + 0.05f)
                    continue;
                return true;
            }
            return false;
        }

        /// <summary>물에 떠 있는 궤짝을 물결에 맞춘다.</summary>
        private void Bob()
        {
            if (player == null)
                player = FindAnyObjectByType<PlayerController>();
            Vector3 at = transform.position;
            if (player == null || (player.transform.position - at).sqrMagnitude > BobDistance * BobDistance)
                return;
            at.y = Mathf.Lerp(at.y, OceanWaves.VisualSurfaceY(at, OceanWaves.SeaLevel) - CrateTow.Draft(cargoUnits), 1f - Mathf.Exp(-4f * Time.deltaTime));
            transform.SetPositionAndRotation(at, Quaternion.Slerp(transform.rotation,
                Quaternion.Euler(0f, transform.eulerAngles.y, 0f), 1f - Mathf.Exp(-2f * Time.deltaTime)));
        }

        /// <summary>궤짝과 손 사이에 처진 끈을 그린다.</summary>
        private void DrawRope()
        {
            if (rope == null)
            {
                var go = new GameObject("DragRope");
                go.transform.SetParent(transform, false);
                rope = go.AddComponent<LineRenderer>();
                rope.positionCount = RopePoints;
                rope.widthMultiplier = 0.03f;
                rope.numCapVertices = 3;
                rope.generateLightingData = true;     // 없으면 빛을 받지 못해 잿빛 띠로 보인다
                rope.useWorldSpace = true;
                if (ropeMaterial == null)
                    ropeMaterial = StructureVisualBuilder.CreateColorMaterial(new Color(0.76f, 0.61f, 0.38f));
                rope.sharedMaterial = ropeMaterial;
            }
            rope.enabled = true;
            Vector3 from = transform.TransformPoint(TowKnot);
            Transform body = player.transform;
            Vector3 to = body.position + Vector3.up * 0.95f + body.right * 0.22f;
            float sag = CrateTow.Sag(Vector3.Distance(from, to));
            // 많이 처진 끈은 땅(물 위면 수면)에 닿아 눕는다. 땅속으로 들어가지 않게 두 끝의 발밑을 잇는 선에서 막는다.
            float floorFrom = transform.position.y + 0.05f + (Floating ? CrateTow.Draft(cargoUnits) : 0f);
            float floorTo = Floating ? floorFrom : body.position.y + 0.05f;
            for (int i = 0; i < RopePoints; i++)
            {
                float t = i / (RopePoints - 1f);
                Vector3 point = Vector3.Lerp(from, to, t) + Vector3.down * (sag * 4f * t * (1f - t));
                point.y = Mathf.Max(point.y, Mathf.Min(Mathf.Lerp(floorFrom, floorTo, t), Mathf.Lerp(from.y, to.y, t)));
                rope.SetPosition(i, point);
            }
        }

        /// <summary>조준했을 때의 안내문.</summary>
        public void BuildPrompt(string key, out string main, out string sub)
        {
            main = $"{key} 궤짝 열기";
            sub = $"{chest.UsedSlots}/{chest.SlotCapacity}칸 · Shift+E로 끈을 잡고 끌기";
        }
    }
}
