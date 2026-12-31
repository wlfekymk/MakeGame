using System.Collections.Generic;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 길들일 수 있는 야생 짐승에 붙는 "친해진 정도". 움직임은 WildlifeAgent가, 먹이를 고르고 쓰는 일은
    /// PetSystem이 한다. 저장하지 않는다(불러오면 처음부터 다시 친해진다).
    /// </summary>
    public class WildBond : MonoBehaviour
    {
        private static readonly List<WildBond> all = new List<WildBond>();

        /// <summary>지금 켜져 있는, 길들일 수 있는 짐승들.</summary>
        public static IReadOnlyList<WildBond> All => all;

        public WildlifeModel Model { get; private set; }
        public int Seed { get; private set; }

        /// <summary>지금까지 먹이를 준 횟수.</summary>
        public int Trust { get; private set; }

        private HuntableCreature prey;
        private float luredUntil;
        private float eatingUntil;
        private float calmUntil;
        private bool leftWithPlayer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => all.Clear();

        /// <summary>길들일 수 있는 종류에만 붙인다. 아니면 null이다.</summary>
        public static WildBond Attach(GameObject go, WildlifeModel model, int seed)
        {
            if (PetRules.Of(model) == null)
                return null;
            var bond = go.AddComponent<WildBond>();
            bond.Model = model;
            bond.Seed = seed;
            return bond;
        }

        private void OnEnable()
        {
            if (!all.Contains(this))
                all.Add(this);
        }

        private void OnDisable() => all.Remove(this);

        private void Start() => prey = GetComponent<HuntableCreature>();

        /// <summary>살아 있어서 먹이를 줄 수 있는가(사냥당해 사라진 동안 false).</summary>
        public bool IsPresent => prey == null || prey.IsAvailable;

        public bool IsEating => Time.time < eatingUntil;

        /// <summary>먹이에 마음을 빼앗겼거나 방금 먹어서, 달아나지 않는 상태.</summary>
        public bool IsCharmed => Time.time < luredUntil || Time.time < calmUntil;

        /// <summary>먹이가 보이는 동안 PetSystem이 매 프레임 부른다.</summary>
        public void Lure() => luredUntil = Time.time + 0.3f;

        /// <summary>먹이 하나를 먹는다.</summary>
        public void Eat()
        {
            Trust++;
            eatingUntil = Time.time + PetRules.EatSeconds;
            calmUntil = Time.time + PetRules.CalmSeconds;
        }

        /// <summary>
        /// 길들어서 플레이어를 따라간다. 사냥감은 잡힌 것과 같게 두어 나중에 다른 개체가 나타나고,
        /// 구경거리는 그 자리에서 없앤다.
        /// </summary>
        public void LeaveWild()
        {
            Trust = 0;
            luredUntil = eatingUntil = calmUntil = 0f;
            if (prey != null)
            {
                leftWithPlayer = true;
                prey.RestoreCaughtState(true);
            }
            else
                Destroy(gameObject);
        }

        /// <summary>방금 길들어 떠났으면 한 번만 true. 이때는 놓친 짐승처럼 달아나는 모습을 보이지 않는다.</summary>
        public bool ConsumeLeft()
        {
            bool left = leftWithPlayer;
            leftWithPlayer = false;
            return left;
        }
    }
}
