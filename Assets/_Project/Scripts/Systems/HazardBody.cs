using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 위험 생물(상어, 대왕 크랩, 독사, 전갈, 식인종)의 새 모델을 루트에 붙이고 자세를 넣는다.
    ///
    /// 루트의 위치, 회전, 크기, 콜라이더는 읽기만 한다. 이동과 공격은 다른 쪽이 정하고, 여기서는 루트가 실제로 움직인
    /// 거리로 걸음을 돌리고 플레이어가 가까우면 덤비려는 자세를 보여 줄 뿐이다.
    /// 숨김도 루트 렌더러를 따른다. HazardSource가 물리친 생물의 렌더러를 모두 끄면 이쪽도 손대지 않는다.
    /// </summary>
    public class HazardBody : MonoBehaviour
    {
        /// <summary>모델 자식의 이름.</summary>
        public const string PartName = "HazardModel";

        private const float ActiveDistance = 140f;
        private const float WarpSpeed = 14f;       // 이보다 빠르면 걷는 것이 아니라 옮겨진 것이다

        private WildlifeVisual visual;
        private Transform holder;
        private MeshRenderer root;
        private HazardBrain brain;                 // 싸움을 정하는 쪽. 처음 자세를 넣을 때 찾는다
        private bool brainSought;
        private Vector3 holderBase;
        private Vector3 lastPosition;
        private float unitUp = 1f;                 // 월드 1m에 해당하는 루트 로컬 길이(위쪽 축)
        private Vector3 localUp;
        private Vector3 localForward;
        private bool swims;
        private float threatRange;
        private float speed;
        private Vector3 liftedAt = Vector3.one * float.MaxValue;

        /// <summary>
        /// 새 모델을 붙인다. 모델이나 셰이더가 없으면 false이고 아무것도 바꾸지 않는다(부르는 쪽이 옛 모습을 만든다).
        /// </summary>
        /// <param name="nominal">개체별 크기 편차가 들어가기 전의 루트 크기.</param>
        /// <param name="lying">루트가 z축으로 90도 누워 있는가(로컬 +x가 위, +y가 앞).</param>
        /// <param name="ground">루트 피벗에서 땅까지의 거리(m). 상어처럼 떠 있으면 0.</param>
        /// <param name="size">모델 크기 배율.</param>
        public static bool TryAttach(GameObject body, WildlifeModel model, Vector3 nominal, bool lying, float ground,
            float size, float threatRange, Color tint)
        {
            if (body == null || !WildlifeVisual.IsReady(model))
                return false;

            var holderObject = new GameObject(PartName);
            Transform holder = holderObject.transform;
            holder.SetParent(body.transform, false);
            // 비균등 크기의 루트 아래에서는 90도 단위로만 돌려야 모델이 눌리지 않는다. 모델 축이 놓이는 루트 축의 크기로 나눈다.
            holder.localRotation = lying ? Quaternion.LookRotation(Vector3.up, Vector3.right) : Quaternion.identity;
            holder.localScale = lying
                ? new Vector3(size / nominal.z, size / nominal.x, size / nominal.y)
                : new Vector3(size / nominal.x, size / nominal.y, size / nominal.z);

            Vector3 at = body.transform.position;
            float seed = Mathf.Repeat(at.x * 0.37f + at.z * 0.73f, 1f);
            WildlifeVisual visual = WildlifeVisual.Create(holder, model, tint, seed);
            if (visual == null)
            {
                Destroy(holderObject);
                return false;
            }

            var driver = body.AddComponent<HazardBody>();
            driver.visual = visual;
            driver.holder = holder;
            driver.root = body.GetComponent<MeshRenderer>();
            driver.localUp = lying ? Vector3.right : Vector3.up;
            driver.localForward = lying ? Vector3.up : Vector3.forward;
            driver.unitUp = 1f / (lying ? nominal.x : nominal.y);
            driver.holderBase = -driver.localUp * (ground * driver.unitUp);
            driver.swims = model == WildlifeModel.Shark;
            driver.threatRange = threatRange;
            holder.localPosition = driver.holderBase;
            return true;
        }

        private void OnEnable()
        {
            lastPosition = transform.position;
            speed = 0f;
        }

        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || visual == null || root == null || !root.enabled)
                return;

            Vector3 position = transform.position;
            Transform player = GroundWalker.FindPlayer();
            Vector3 toPlayer = player != null ? player.position - position : Vector3.one * 9999f;
            float distance = toPlayer.magnitude;
            visual.SetDistance(distance);
            if (distance > ActiveDistance)
            {
                lastPosition = position;
                return;
            }

            Vector3 step = position - lastPosition;
            lastPosition = position;
            if (!swims)
                step.y = 0f;
            float measured = step.magnitude / dt;
            if (measured > WarpSpeed)
                measured = 0f;
            speed = Mathf.Lerp(speed, measured, 1f - Mathf.Exp(-10f * dt));

            if (!swims)
                StandOnCover(position);

            // 고개는 플레이어 쪽으로. 등 뒤에 있으면 돌리지 않는다.
            Vector3 forward = transform.TransformDirection(localForward);
            forward.y = 0f;
            Vector3 flat = new Vector3(toPlayer.x, 0f, toPlayer.z);
            float yaw = distance < threatRange * 2f ? Vector3.SignedAngle(forward, flat, Vector3.up) : 0f;
            if (Mathf.Abs(yaw) > 110f)
                yaw = 0f;
            if (!brainSought)
            {
                brainSought = true;
                brain = GetComponent<HazardBrain>();
            }
            // 싸우는 생물은 공격을 예고할 때 자세를 끝까지 올린다. 늘 들고 있으면 언제 피할지 알 수 없다.
            float threat = brain != null
                ? brain.Menace
                : 1f - Mathf.Clamp01((distance - threatRange) / (threatRange * 0.5f));
            // 상어는 제자리에 떠 있어도 헤엄친다.
            visual.PoseHazard(dt, swims ? Mathf.Max(speed, 0.9f) : speed, yaw, threat);
        }

        /// <summary>보이는 모래와 풀은 지형보다 조금 위에 있다. 그만큼 모델만 올려 발과 뱀이 묻히지 않게 한다.</summary>
        private void StandOnCover(Vector3 position)
        {
            if ((position - liftedAt).sqrMagnitude < 0.04f)
                return;
            liftedAt = position;
            float scale = Mathf.Max(0.01f, transform.TransformVector(localUp).magnitude * unitUp);
            Vector3 feet = position + transform.TransformVector(holderBase);
            float lift = ForestDecor.CoverLift(feet) / scale;
            holder.localPosition = holderBase + localUp * (lift * unitUp);
        }
    }
}
