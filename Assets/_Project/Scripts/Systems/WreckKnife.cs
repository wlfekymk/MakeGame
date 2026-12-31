using UnityEngine;
using MakeGame.Player;

namespace MakeGame.Systems
{
    /// <summary>
    /// 여객기 잔해에서 찾는 칼. 새 게임은 맨손으로 시작하고, 잔해를 처음 살펴볼 때 칼을 얻는다.
    ///
    /// 끊어진 동체 옆에 칼이 꽂힌 여행 가방을 하나 놓아 눈에 띄게 하지만, 잔해의 어느 곳(동체 수색, 좌석,
    /// 짐칸)을 뒤져도 칼이 나온다. 가방을 못 보고 지나치거나 가방을 놓을 자리가 없어도 칼을 놓치지 않는다.
    ///
    /// 찾았는지는 목표 기록(QuestSystem.WreckQuestId)으로 저장된다. 따로 저장하는 값은 없다.
    /// </summary>
    public class WreckKnife : MonoBehaviour
    {
        private const string CaseModel = "crash_opencase_a";
        private const float KnifeScale = 1.3f; // 풀과 짐 사이에서 알아볼 수 있는 크기
        private const float RefreshSeconds = 0.5f;

        private float nextRefresh;
        private PlayerInventory inventory;
        private Collider caseCollider;
        private GameObject knife;

        /// <summary>처음부터 갖고 시작하는 물건인가. 씬의 시작 목록에 칼이 들어 있어 이름으로 거른다.</summary>
        public static bool IsStartingItem(string itemName)
        {
            return itemName != CombatSystem.KnifeItemName;
        }

        /// <summary>
        /// 잔해에서 칼이 나오는가. 찾은 기록이 있거나 이미 칼을 갖고 있으면 나오지 않는다.
        /// 잔해 쪽에는 챙겼다는 표시를 따로 두지 않는다. 챙기기 전 저장을 불러왔을 때 칼을 못 찾게 되기 때문이다.
        /// </summary>
        public static bool CanFind(bool foundBefore, bool carrying)
        {
            return !foundBefore && !carrying;
        }

        /// <summary>칼이나 정제 칼을 갖고 있는가.</summary>
        public static bool IsCarrying(PlayerInventory inventory)
        {
            return ProgressionTracker.CountByName(inventory, CombatSystem.KnifeItemName) > 0
                || ProgressionTracker.CountByName(inventory, CombatSystem.RefinedKnifeItemName) > 0;
        }

        /// <summary>겨눈 것이 칼이 꽂힌 가방인가. 가방은 칼만 주고, 잔해의 다른 곳은 원래 물건도 함께 준다.</summary>
        public bool IsCase(GameObject target)
        {
            return caseCollider != null && target == caseCollider.gameObject;
        }

        /// <summary>칼이 아직 있으면 준다. 가방이 가득 차 못 받으면 칼은 그대로 남는다. 칼을 주었으면 true.</summary>
        public bool TryTake(PlayerInventory receiver)
        {
            if (receiver == null || !Available(receiver))
                return false;

            var loot = AirlinerSalvagePoint.BuildLootList(
                new[] { new AirlinerSalvagePoint.LootEntry(CombatSystem.KnifeItemName, 1) }, "[WreckKnife]");
            if (loot == null || loot.Count == 0 || AirlinerSalvagePoint.GrantPending(loot, receiver) == 0)
                return false;

            QuestSystem.Instance?.RefreshNow(); // 바로 저장해도 찾은 기록이 남게 한다
            ShowKnife(false);
            return true;
        }

        /// <summary>지금 잔해에 칼이 남아 있는가.</summary>
        private bool Available(PlayerInventory receiver)
        {
            bool foundBefore = QuestSystem.Instance != null && QuestSystem.Instance.IsCompleted(QuestSystem.WreckQuestId);
            return CanFind(foundBefore, IsCarrying(receiver));
        }

        /// <summary>불러오기로 상황이 바뀔 수 있으므로 가끔 확인해 꽂힌 칼을 보이거나 감춘다.</summary>
        private void Update()
        {
            if (Time.unscaledTime < nextRefresh)
                return;
            nextRefresh = Time.unscaledTime + RefreshSeconds;

            if (inventory == null)
                inventory = FindAnyObjectByType<PlayerInventory>();
            if (inventory != null)
                ShowKnife(Available(inventory));
        }

        /// <summary>칼과 조준용 충돌체를 함께 켜고 끈다. 칼이 없는 가방은 다른 짐처럼 장식으로만 남는다.</summary>
        private void ShowKnife(bool visible)
        {
            if (knife != null && knife.activeSelf != visible)
                knife.SetActive(visible);
            if (caseCollider != null)
                caseCollider.enabled = visible;
        }

        /// <summary>잔해에 칼을 넣고, 자리가 있으면 가방도 놓는다. 둘레의 나무와 자원이 자리 잡은 뒤에 부른다.</summary>
        public static void Place(Transform wreck, Vector3 breakPoint)
        {
            if (wreck.GetComponent<WreckKnife>() != null)
                return;

            var found = wreck.gameObject.AddComponent<WreckKnife>();
            if (TryFindSpot(wreck, breakPoint, out Vector3 spot, out Vector3 outward))
                found.BuildCase(wreck, spot, outward);
        }

        /// <summary>
        /// 끊어진 동체에서 깨어난 자리 쪽으로 나가며 빈 땅을 찾는다. 걸어오는 길에 보이는 쪽이다.
        /// 곧은 길이 막혀 있으면 좌우로 조금씩 돌려 본다.
        /// </summary>
        private static bool TryFindSpot(Transform wreck, Vector3 breakPoint, out Vector3 spot, out Vector3 outward)
        {
            Vector3 toStart = StartSpot.TryGet(out Vector3 start) ? start - breakPoint : wreck.right;
            toStart.y = 0f;
            toStart.Normalize();

            for (int turn = 0; turn < 7; turn++)
            {
                float angle = (turn + 1) / 2 * 14f * (turn % 2 == 0 ? 1f : -1f);
                outward = Quaternion.Euler(0f, angle, 0f) * toStart;
                for (float distance = 4f; distance <= 14f; distance += 0.8f)
                {
                    Vector3 flat = breakPoint + outward * distance;
                    spot = TerrainSampler.SnapToGround(new Vector3(flat.x, 0f, flat.z));
                    if (spot.y >= 0.5f && !CrashDebris.Blocked(spot, 0.7f))
                        return true;
                }
            }

            spot = breakPoint;
            outward = toStart;
            return false;
        }

        /// <summary>열린 여행 가방과, 옷 사이에 손잡이를 위로 하고 꽂힌 칼을 만든다.</summary>
        private void BuildCase(Transform wreck, Vector3 spot, Vector3 outward)
        {
            var box = new GameObject("WreckKnifeCase");
            box.transform.SetParent(wreck, false);
            box.transform.SetPositionAndRotation(spot, Quaternion.LookRotation(outward) * Quaternion.Euler(0f, 20f, 0f));

            string[] parts = { "case_shell", "case_clothes" };
            var meshes = new Mesh[parts.Length];
            Mesh merged = null;
            ResourceVisualLibrary.TryLoadMultiPartModel("Models/" + CaseModel, parts, meshes, ref merged);
            if (ResourceVisualLibrary.IsMultiPartModelComplete(merged, meshes))
            {
                ResourceVisualLibrary.BuildMultiPartVisual(box.transform, CaseModel, merged, parts, meshes, new[]
                {
                    ResourceVisualLibrary.GetMaterial(new Color(0.44f, 0.29f, 0.17f), "noise"),
                    ResourceVisualLibrary.GetMaterial(new Color(0.80f, 0.77f, 0.70f), "noise"),
                });
            }

            // 도구 모델은 손잡이가 아래, 날이 위다. 뒤집어 날 끝만 옷 속에 묻는다.
            knife = HandToolModels.Create(HandToolModels.Find(CombatSystem.KnifeItemName), box.transform, castShadows: true);
            if (knife != null)
            {
                knife.transform.localScale = Vector3.one * KnifeScale;
                knife.transform.localPosition = new Vector3(0.05f, 0.54f, 0.02f);
                knife.transform.localRotation = Quaternion.Euler(168f, 35f, 0f);
            }

            var aim = box.AddComponent<BoxCollider>();
            aim.center = new Vector3(0f, 0.3f, -0.1f);
            aim.size = new Vector3(1.0f, 0.6f, 0.9f);
            caseCollider = aim;
        }
    }
}
