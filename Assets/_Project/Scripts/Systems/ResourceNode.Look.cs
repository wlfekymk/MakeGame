using System.Collections.Generic;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 채집물이 캘 때마다 줄어들고, 다 캐면 사라지거나 그루터기만 남는 모습. 남은 횟수만 보고 정하므로
    /// 저장을 불러와도 따라간다. 채집 횟수, 수확량, 다시 차는 시간은 바꾸지 않는다.
    /// </summary>
    public partial class ResourceNode
    {
        /// <summary>다 캤을 때 남는 모습.</summary>
        private enum Leftover
        {
            /// <summary>모습을 따로 바꾸지 않는다(열매 식물과 달빛버섯은 ripeVisuals가 맡는다).</summary>
            Unchanged,
            /// <summary>통째로 집어 간 물건. 자리가 비고 겨눠지지도 않는다.</summary>
            Nothing,
            /// <summary>붙어 있던 것만 떼어 가고 몸통은 남는다.</summary>
            Body,
            /// <summary>깨진 바위의 낮은 밑동.</summary>
            Rubble,
            /// <summary>베어 낸 대나무 밑동.</summary>
            Stump,
        }

        private enum Matter { Other, Wood, Rock }

        private const float RubbleScale = 0.5f;
        private const float StumpHeight = 0.12f;
        private const float GoneScale = 0.05f;
        /// <summary>한 번만 더 캐면 끝날 때의 크기가 이 값 쪽으로 줄어든다.</summary>
        private const float WornScale = 0.76f;
        /// <summary>대나무는 한 번에 여러 대씩 베어 내므로 포기의 폭이 더 많이 줄어든다.</summary>
        private static readonly Vector2 WornClump = new Vector2(0.52f, 0.72f);
        private const float JoltSeconds = 0.28f;

        private static readonly List<ResourceNode> active = new List<ResourceNode>();

        /// <summary>켜져 있는 모든 채집물(채집 표시용).</summary>
        internal static IReadOnlyList<ResourceNode> Active => active;

        private Leftover leftover;
        private Matter matter;
        private bool lookReady;
        private int lookCount;
        private readonly List<GameObject> pieces = new List<GameObject>(); // 하나씩 집어 가는 조각
        private readonly List<GameObject> leaves = new List<GameObject>(); // 밑동만 남으면 숨기는 잎
        private readonly List<GameObject> stems = new List<GameObject>(); // 대나무 모델. 다 베면 숨기고 그루터기를 세운다
        private GameObject stump;
        private CapsuleCollider clump;                                    // 대나무의 채집 판정. 포기가 가늘어져도 폭을 지킨다
        private float clumpRadius;
        private MeshRenderer body;                                        // 금이 가는 몸통. 바위만 갖는다
        private Material bodyMaterial;
        private Collider[] colliders;

        private Vector3 foot;        // 바닥 가운데. 크기와 기울기는 이 점을 중심으로 바뀐다
        private Vector3 homeScale;
        private Quaternion homeRotation;
        private float homeHalfHeight;
        private Vector2 size = Vector2.one;       // x = 가로, y = 세로 배율
        private Vector2 targetSize = Vector2.one;
        private float joltLeft;
        private Vector3 joltAxis;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetActive() => active.Clear();

        private void OnEnable() => active.Add(this);

        private void OnDisable() => active.Remove(this);

        /// <summary>모습이 다 붙은 뒤(Start) 한 번 부른다.</summary>
        private void SetUpLook()
        {
            if (yieldItem == null)
                return;

            Classify(yieldItem.itemName, out leftover, out matter, out bool pile);
            if (ripeVisuals != null && leftover != Leftover.Unchanged)
                leftover = Leftover.Unchanged;

            homeScale = transform.localScale;
            homeRotation = transform.rotation;
            homeHalfHeight = RootTopLocalY() * homeScale.y;
            foot = transform.position + Vector3.down * homeHalfHeight;
            colliders = GetComponents<Collider>();

            TryGetComponent(out MeshRenderer root);
            if (matter == Matter.Rock && root != null && root.enabled)
                body = root;
            foreach (Transform child in transform)
            {
                if (child.name == "OreRockModel")
                    body = child.GetComponent<MeshRenderer>();
                else if (child.name.StartsWith("BambooModel", System.StringComparison.Ordinal))
                    stems.Add(child.gameObject);
                else if (child.name.EndsWith("Leaves", System.StringComparison.Ordinal)
                    || child.name.StartsWith("Sprig", System.StringComparison.Ordinal))
                    leaves.Add(child.gameObject);
                else if (pile)
                    pieces.Add(child.gameObject);
            }
            if (body != null)
                bodyMaterial = body.sharedMaterial;
            if (leftover == Leftover.Stump)
            {
                if (TryGetComponent(out clump))
                    clumpRadius = clump.radius;
            }

            lookReady = true;
            lookCount = maxHarvestCount;
            if (remainingHarvestCount != lookCount)
                ApplyLook(true);
        }

        private static void Classify(string itemName, out Leftover leftover, out Matter matter, out bool pile)
        {
            leftover = Leftover.Nothing;
            matter = Matter.Other;
            pile = false;
            switch (itemName)
            {
                case "대나무":
                    leftover = Leftover.Stump;
                    matter = Matter.Wood;
                    break;
                case "나뭇가지":
                    matter = Matter.Wood;
                    pile = true;
                    break;
                case "야자잎":
                case "송진":
                    leftover = Leftover.Body;
                    matter = Matter.Wood;
                    pile = true;
                    break;
                case "돌조각":
                case "부싯돌":
                case "소금":
                    matter = Matter.Rock;
                    pile = true;
                    break;
                case "석재":
                case "대리석":
                case "천둥석":
                case "흑요석":
                    leftover = Leftover.Rubble;
                    matter = Matter.Rock;
                    pile = true;
                    break;
                case "코코넛":
                    pile = true;
                    break;
                case "달빛버섯":
                    leftover = Leftover.Unchanged;
                    break;
            }
        }

        private void UpdateLook(float dt)
        {
            if (!lookReady)
                return;
            if (remainingHarvestCount != lookCount)
                ApplyLook(false);
            if (dt <= 0f || (size == targetSize && joltLeft <= 0f))
                return;

            // 집어 갈 때는 빠르게, 다시 차오를 때는 천천히.
            float speed = targetSize.y < size.y ? 7f : 1.1f;
            size = Vector2.MoveTowards(size, targetSize, speed * dt);
            joltLeft = Mathf.Max(0f, joltLeft - dt);
            if (leftover == Leftover.Nothing && lookCount <= 0 && size == targetSize)
                ShowAll(false);
            Pose();
        }

        /// <summary>남은 횟수에 맞는 모습으로 바꾼다. instant면 움직임 없이 바로 바뀐다.</summary>
        private void ApplyLook(bool instant)
        {
            bool wasGone = lookCount <= 0;
            lookCount = remainingHarvestCount;
            if (leftover == Leftover.Unchanged)
                return;

            bool gone = lookCount <= 0;
            float ratio = Mathf.Clamp01(lookCount / (float)Mathf.Max(1, maxHarvestCount));
            if (gone)
            {
                targetSize = leftover == Leftover.Nothing ? Vector2.one * GoneScale
                    : leftover == Leftover.Rubble ? Vector2.one * RubbleScale
                    : leftover == Leftover.Stump ? new Vector2(1f, StumpHeight)
                    : Vector2.one;
            }
            else
            {
                targetSize = leftover == Leftover.Body ? Vector2.one
                    : leftover == Leftover.Stump ? Vector2.Lerp(WornClump, Vector2.one, ratio)
                    : Vector2.one * Mathf.Lerp(WornScale, 1f, ratio);
                if (wasGone)
                    ShowAll(true);
            }

            // 부서지는 것은 조각과 먼지가 그 순간을 가리므로 바로 바뀐다.
            if (instant || (gone && matter != Matter.Other))
                size = targetSize;

            bool empties = leftover == Leftover.Nothing;
            if (!(gone && empties))
            {
                // 다 집어 가는 더미는 몸통까지 세고, 몸통이 남는 것은 붙은 조각만 센다.
                int extra = empties ? 1 : 0;
                int shown = ((pieces.Count + extra) * Mathf.Max(0, lookCount) + maxHarvestCount - 1) / Mathf.Max(1, maxHarvestCount) - extra;
                for (int i = 0; i < pieces.Count; i++)
                    SetActive(pieces[i], i < shown);
            }
            for (int i = 0; i < leaves.Count; i++)
                SetActive(leaves[i], !gone);
            if (stems.Count > 0)
                ShowStump(gone);

            if (empties)
            {
                for (int i = 0; i < colliders.Length; i++)
                    colliders[i].enabled = !gone;
                if (gone && size == targetSize)
                    ShowAll(false);
            }

            if (body != null)
            {
                Material crack = ratio < 1f && !gone ? BreakDebris.CrackMaterial(ratio < 0.5f) : null;
                body.sharedMaterials = crack != null ? new[] { bodyMaterial, crack } : new[] { bodyMaterial };
            }
            Pose();
        }

        /// <summary>통째로 사라지는 채집물의 그림을 모두 끄거나 켠다.</summary>
        private void ShowAll(bool show)
        {
            if (leftover != Leftover.Nothing)
                return;
            if (TryGetComponent(out MeshRenderer root))
                root.enabled = show;
            foreach (Transform child in transform)
                SetActive(child.gameObject, show);
        }

        /// <summary>
        /// 대나무 모델과 그루터기를 바꿔 낀다. 모델을 납작하게 눌러 밑동으로 쓰면 휜 줄기가 뿔처럼 눕는다.
        /// </summary>
        private void ShowStump(bool show)
        {
            if (show && stump == null)
            {
                Transform model = stems[0].transform;
                var source = stems[0].GetComponent<MeshRenderer>();
                Mesh mesh = BambooStumps.Get(ResourceVisualLibrary.BambooVariantOf(stems[0].GetComponent<MeshFilter>().sharedMesh));
                if (mesh != null)
                {
                    stump = new GameObject("Stump");
                    stump.transform.SetParent(transform, false);
                    stump.transform.localPosition = model.localPosition;
                    stump.transform.localRotation = model.localRotation;
                    // 다 벤 포기는 세로로 StumpHeight만큼 눌려 있으므로 그만큼 되돌린다.
                    Vector3 scale = model.localScale;
                    stump.transform.localScale = new Vector3(scale.x, scale.y / StumpHeight, scale.z);
                    stump.AddComponent<MeshFilter>().sharedMesh = mesh;
                    stump.AddComponent<MeshRenderer>().sharedMaterials = new[]
                    {
                        source.sharedMaterials[0], ResourceVisualLibrary.GetMaterial(new Color(0.80f, 0.72f, 0.48f), "noise")
                    };
                }
            }
            SetActive(stump, show);
            for (int i = 0; i < stems.Count; i++)
                SetActive(stems[i], !show);
        }

        private static void SetActive(GameObject part, bool show)
        {
            if (part != null && part.activeSelf != show)
                part.SetActive(show);
        }

        private void Pose()
        {
            Quaternion jolt = Quaternion.identity;
            if (joltLeft > 0f)
            {
                float t = 1f - joltLeft / JoltSeconds;
                float lean = leftover == Leftover.Stump ? 3.5f : 5f;
                jolt = Quaternion.AngleAxis(lean * Mathf.Sin(t * Mathf.PI * 3f) * (1f - t), joltAxis);
            }
            transform.localScale = new Vector3(homeScale.x * size.x, homeScale.y * size.y, homeScale.z * size.x);
            if (clump != null)
                clump.radius = clumpRadius / size.x;
            transform.SetPositionAndRotation(foot + jolt * (Vector3.up * (homeHalfHeight * size.y)), jolt * homeRotation);
        }

        /// <summary>
        /// 방금 한 번 캔 것을 보여 준다. 나무는 쪼개진 조각이 튀고 대나무는 마지막에 쓰러진다. 돌은 파편과 먼지가 난다.
        /// 나무나 돌이 아니면 아무것도 하지 않고 false다. from은 캔 사람의 자리다.
        /// </summary>
        private bool PlayBreak(Vector3 from)
        {
            if (!lookReady)
                return false;

            Vector3 away = foot - from;
            away.y = 0f;
            away = away.sqrMagnitude > 0.01f ? away.normalized : Vector3.forward;
            joltAxis = Vector3.Cross(Vector3.up, away);
            joltLeft = JoltSeconds;
            if (matter == Matter.Other)
                return false;

            bool last = remainingHarvestCount <= 0;
            MeshRenderer source = body != null ? body : FindVisible();
            if (source == null)
                return false;

            Material material = body != null ? bodyMaterial : source.sharedMaterial;
            bool stump = leftover == Leftover.Stump;
            // 대나무는 키가 커서 손이 닿는 높이에서 조각이 튄다.
            Vector3 at = stump ? foot + Vector3.up * 0.7f - away * 0.15f : source.bounds.center;
            float spread = stump ? 0.18f : Mathf.Clamp(source.bounds.extents.magnitude * 0.6f, 0.08f, 0.35f);
            if (last && stump)
                BreakDebris.Topple(this, foot, away);
            // 나뭇가지는 발치에 낮게 깔려 조각이 작으면 풀에 묻힌다. 야자잎은 잎 조각이 높이 떴다가 나풀거리며 내려온다.
            BreakDebris.Burst(at, foot.y, spread, away, material, matter == Matter.Rock, last, stump ? 1f : 1.9f, yieldItem.itemName == "야자잎");
            return true;
        }

        private MeshRenderer FindVisible()
        {
            foreach (MeshRenderer part in GetComponentsInChildren<MeshRenderer>())
            {
                if (part.enabled)
                    return part;
            }
            return null;
        }
    }
}
