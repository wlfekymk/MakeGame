using UnityEngine;

namespace MakeGame.Player
{
    /// <summary>
    /// 달리기 기력. 달리면 줄고, 멈추면 잠깐 뒤부터 다시 찬다. 바닥나도 걷기는 그대로이고
    /// 조금 찰 때까지만 다시 달리지 못한다. 저장하지 않는다(불러오면 가득 찬 채 시작한다).
    /// </summary>
    public class RunStamina
    {
        private const float RunSeconds = 8f;         // 가득 찬 기력으로 달리는 시간
        private const float RefillSeconds = 5f;      // 빈 기력이 가득 차는 시간
        private const float RestSeconds = 0.8f;      // 멈춘 뒤 차기 시작할 때까지
        private const float WindedUntil = 0.25f;     // 바닥난 뒤 다시 달릴 수 있는 양

        private float restTimer;

        /// <summary>남은 기력(0~1).</summary>
        public float Ratio { get; private set; } = 1f;

        /// <summary>바닥나서 다시 찰 때까지 달리지 못하는 중인가.</summary>
        public bool Winded { get; private set; }

        /// <summary>
        /// 지금 쥔 Shift가 달리기인가. 쥔 채로 움직이기 시작하면 달리기가 되고 뗄 때까지 유지된다.
        /// 서서 쥐고 있는 동안은 false라서 커서 풀기로 쓰인다.
        /// </summary>
        public static bool KeyMeansRun(bool wasRun, bool keyHeld, bool moving)
        {
            return keyHeld && (wasRun || moving);
        }

        /// <summary>
        /// 한 번에 기력을 쓴다(센 공격, 물속 대시). 지쳐 있으면 쓰지 못하고 false다.
        /// 모자라도 남은 만큼 쓰고 해 주지만, 바닥나서 한동안 지친다.
        /// </summary>
        public bool TrySpend(float amount)
        {
            if (Winded)
                return false;
            restTimer = RestSeconds;
            Ratio = Mathf.Max(0f, Ratio - amount);
            Winded = Ratio <= 0f;
            return true;
        }

        /// <summary>한 프레임을 진행하고, 이번 프레임에 달리는지를 돌려준다.</summary>
        /// <param name="wantsRun">달리기 키를 누르고 달릴 수 있는 자세인가.</param>
        /// <param name="deltaTime">지난 시간(초).</param>
        public bool Tick(bool wantsRun, float deltaTime)
        {
            if (wantsRun && !Winded)
            {
                restTimer = RestSeconds;
                Ratio = Mathf.Max(0f, Ratio - deltaTime / RunSeconds);
                Winded = Ratio <= 0f;
                return true;
            }

            restTimer -= deltaTime;
            if (restTimer <= 0f)
                Ratio = Mathf.Min(1f, Ratio + deltaTime / RefillSeconds);
            if (Ratio >= WindedUntil)
                Winded = false;
            return false;
        }
    }
}
