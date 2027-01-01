using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;
using MakeGame.Player;
using MakeGame.UI;

namespace MakeGame.Systems
{
    /// <summary>
    /// 가방에서 버린 물건 한 무더기. 같은 종류끼리 한 무더기가 되고 E로 다시 줍는다.
    /// 도구는 제 모습으로 눕고 나머지는 천 꾸러미다. 물에 버리면 수면에 떠 있고, 갑판에 버리면 배를 따라간다.
    /// 남은 사용 횟수와 신선도는 그대로 남는다. 놓아둔 동안에는 상자처럼 상하지 않는다.
    /// </summary>
    public class GroundBundle : MonoBehaviour
    {
        /// <summary>세상에 둘 수 있는 무더기 수. 넘으면 버리기를 막는다(물건이 몰래 사라지지 않게).</summary>
        public const int MaxBundles = 120;

        private const float DropDistance = 0.9f;
        private const float MergeRadius = 1.5f;
        private const float BobDistance = 90f;

        private static readonly List<GroundBundle> active = new List<GroundBundle>();

        /// <summary>놓여 있는 무더기(저장용).</summary>
        public static IReadOnlyList<GroundBundle> Active => active;

        private readonly StorageChestState contents = new StorageChestState();
        private GameObject view;
        private BoxCollider box;
        private Transform player;

        /// <summary>담긴 물건. 저장이 상자와 같은 방법으로 읽는다.</summary>
        public StorageChestState Contents => contents;
        public ItemData Data => contents.items.Count > 0 ? contents.items[0].data : null;
        public bool Floating { get; private set; }
        public bool OnDeck => GetComponent<DeckSeat>() != null;

        /// <summary>갑판에 놓였을 때의 무게(부력 단위).</summary>
        public float LoadUnits => Data != null ? RaftLoadCatalog.GetItemUnits(Data.itemName) * contents.items.Count : 0f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => active.Clear();

        private void OnEnable() => active.Add(this);

        private void OnDisable() => active.Remove(this);

        // ── 내려놓기 ─────────────────────────────────────────────────────────────

        /// <summary>
        /// 가방의 물건을 발 앞에 내려놓는다. first가 있으면 그것부터, 나머지는 목록 끝에서 꺼낸다.
        /// 자리가 없으면 false이고 가방은 그대로다.
        /// </summary>
        public static bool DropFrom(PlayerInventory inventory, InventoryItem first, ItemData data, int count)
        {
            if (inventory == null || data == null || count <= 0)
                return false;
            Transform player = GroundWalker.FindPlayer();
            if (player == null)
                player = inventory.transform;

            SurfaceSpot spot = SurfaceSpot.AheadOrDeck(player, DropDistance);
            GroundBundle pile = FindPile(data, spot.position);
            if (pile == null && active.Count >= MaxBundles)
            {
                CombatHudUI.ShowNotice("내려놓은 물건이 너무 많다. 먼저 몇 개를 주워야 한다");
                return false;
            }

            var moved = new List<InventoryItem>();
            if (first != null && first.data == data && inventory.items.Remove(first))
                moved.Add(first);
            for (int i = inventory.items.Count - 1; i >= 0 && moved.Count < count; i--)
            {
                if (inventory.items[i] != null && inventory.items[i].data == data)
                {
                    moved.Add(inventory.items[i]);
                    inventory.items.RemoveAt(i);
                }
            }
            if (moved.Count == 0)
                return false;

            if (pile == null)
                Create(moved, spot.position, player.eulerAngles.y, spot.water, spot.raft != null);
            else
            {
                pile.contents.items.AddRange(moved);
                pile.RefreshView();
            }
            inventory.NotifyInventoryChanged();
            return true;
        }

        /// <summary>뒤집힌 배의 상자에서 쏟아진 물건을 종류별 꾸러미로 물에 띄운다. 상한을 넘는 몫은 가라앉는다.</summary>
        public static void Spill(List<InventoryItem> items, Vector3 around)
        {
            var piles = new Dictionary<ItemData, List<InventoryItem>>();
            foreach (InventoryItem item in items)
            {
                if (item == null || item.data == null)
                    continue;
                if (!piles.TryGetValue(item.data, out List<InventoryItem> pile))
                    piles.Add(item.data, pile = new List<InventoryItem>());
                pile.Add(item);
            }
            int n = 0;
            foreach (List<InventoryItem> pile in piles.Values)
            {
                if (active.Count >= MaxBundles)
                    return;
                // 배에서 조금 떨어진 둘레에 나선으로 흩어 놓는다.
                float angle = n * 2.4f, radius = 5.5f + n * 0.35f;
                n++;
                Vector3 at = around + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                at.y = OceanWaves.SeaLevel;
                Create(pile, at, angle * Mathf.Rad2Deg, true, false);
            }
        }

        /// <summary>한 무더기를 세운다. 버릴 때와 저장을 불러올 때 함께 쓴다.</summary>
        public static GroundBundle Create(List<InventoryItem> items, Vector3 position, float yaw, bool floating, bool onDeck)
        {
            var go = new GameObject("GroundBundle");
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            var bundle = go.AddComponent<GroundBundle>();
            bundle.contents.items.AddRange(items);
            bundle.Floating = floating;
            bundle.box = go.AddComponent<BoxCollider>();
            bundle.box.isTrigger = true;      // 겨눌 수만 있고 길은 막지 않는다
            bundle.RefreshView();
            if (onDeck)
                DeckSeat.TrySeat(go.transform, true);
            return bundle;
        }

        /// <summary>불러오기 전에 모두 치운다.</summary>
        public static void ClearAll()
        {
            for (int i = active.Count - 1; i >= 0; i--)
                Destroy(active[i].gameObject);
            active.Clear();
        }

        /// <summary>같은 종류의 가까운 무더기. 낱개마다 상태가 다른 도구는 합치지 않는다.</summary>
        private static GroundBundle FindPile(ItemData data, Vector3 position)
        {
            if (!data.IsStackable)
                return null;
            foreach (GroundBundle bundle in active)
            {
                if (bundle.Data == data && (bundle.transform.position - position).sqrMagnitude < MergeRadius * MergeRadius)
                    return bundle;
            }
            return null;
        }

        // ── 줍기 ─────────────────────────────────────────────────────────────────

        /// <summary>가방에 들어가는 만큼 줍는다. 남은 것은 그 자리에 둔다.</summary>
        public void PickUp(PlayerInventory inventory)
        {
            ItemData data = Data;
            if (inventory == null || data == null)
                return;
            int taken = 0;
            while (contents.items.Count > 0 && inventory.CanAccept(data))
            {
                InventoryItem item = contents.items[contents.items.Count - 1];
                contents.items.RemoveAt(contents.items.Count - 1);
                inventory.AddItemIgnoringCapacity(data, item.remainingUses, item.spoilAgeSeconds);
                taken++;
            }
            if (taken == 0)
            {
                CombatHudUI.ShowNotice("가방에 자리가 없다");
                AudioManager.Instance?.PlayActionFail();
                return;
            }
            inventory.NotifyInventoryChanged();
            AudioManager.Instance?.PlayPickup();
            if (contents.items.Count == 0)
            {
                box.enabled = false;
                Destroy(gameObject);
            }
            else
                RefreshView();
        }

        /// <summary>조준했을 때의 안내문.</summary>
        public void BuildPrompt(PlayerInventory inventory, string key, out string main, out string sub, out bool blocked)
        {
            ItemData data = Data;
            string amount = contents.items.Count > 1 ? $" {contents.items.Count}개" : "";
            main = data != null ? $"{key} {data.itemName}{amount} 줍기" : "";
            blocked = data != null && inventory != null && !inventory.CanAccept(data);
            sub = blocked ? "가방에 자리가 없다"
                : data != null && !data.IsStackable && data.maxUses > 1 ? $"남은 사용 {contents.items[0].remainingUses}회" : "";
        }

        // ── 모습 ─────────────────────────────────────────────────────────────────

        private void Update()
        {
            // 배가 뒤집히면 갑판의 물건은 물에 떨어져 뜬다.
            RaftStructure raft = transform.parent != null ? transform.parent.GetComponentInParent<RaftStructure>() : null;
            if (raft != null && raft.IsCapsized)
                FallInWater();
            if (!Floating)
                return;

            if (player == null)
                player = GroundWalker.FindPlayer();
            Vector3 at = transform.position;
            if (player == null || (player.position - at).sqrMagnitude > BobDistance * BobDistance)
                return;
            at.y = OceanWaves.VisualSurfaceY(at, OceanWaves.SeaLevel) - 0.12f;
            transform.position = at;
        }

        private void FallInWater()
        {
            DeckSeat.Leave(transform);
            Vector3 at = transform.position;
            at.y = OceanWaves.SeaLevel;
            transform.SetPositionAndRotation(at, Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
            Floating = true;
            RefreshView();
        }

        /// <summary>담긴 것에 맞춰 겉모습과 조준 상자를 다시 만든다.</summary>
        private void RefreshView()
        {
            if (view != null)
            {
                view.SetActive(false);
                Destroy(view);
            }

            HandToolModels.Definition tool = Floating ? null : HandToolModels.Find(Data);
            view = tool != null ? HandToolModels.Create(tool, transform, true) : null;
            if (view != null)
            {
                // 자루를 눕혀 바닥에 놓는다. 모델의 길이는 도구마다 달라 경계를 재서 가운데를 맞춘다.
                view.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                Bounds bounds = MeasureLocal(view.transform);
                view.transform.localPosition = new Vector3(-bounds.center.x, 0.01f - bounds.min.y, -bounds.center.z);
                box.size = new Vector3(Mathf.Max(0.5f, bounds.size.x), 0.35f, Mathf.Max(0.4f, bounds.size.z));
                box.center = new Vector3(0f, 0.15f, 0f);
                return;
            }

            float size = Mathf.Lerp(0.75f, 1.25f, (contents.items.Count - 1) / 19f);
            view = StationModels.Attach(transform, "bundle", Vector3.zero, Quaternion.identity, Vector3.one * size);
            box.size = new Vector3(0.6f, 0.5f, 0.6f) * size;
            box.center = new Vector3(0f, 0.22f * size, 0f);
        }

        /// <summary>눕힌 도구가 이 오브젝트의 좌표에서 차지하는 범위.</summary>
        private Bounds MeasureLocal(Transform root)
        {
            var bounds = new Bounds();
            bool any = false;
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>())
            {
                if (filter.sharedMesh == null)
                    continue;
                Bounds mesh = filter.sharedMesh.bounds;
                Matrix4x4 toHere = transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = toHere.MultiplyPoint3x4(mesh.center + Vector3.Scale(mesh.extents,
                        new Vector3((i & 1) * 2 - 1, (i >> 1 & 1) * 2 - 1, (i >> 2 & 1) * 2 - 1)));
                    if (any)
                        bounds.Encapsulate(corner);
                    else
                        bounds = new Bounds(corner, Vector3.zero);
                    any = true;
                }
            }
            return bounds;
        }
    }
}
