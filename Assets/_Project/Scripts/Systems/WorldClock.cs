using System;
using System.Collections.Generic;
using System.Diagnostics;
using Debug = UnityEngine.Debug;

namespace MakeGame.Systems
{
    /// <summary>
    /// 월드 만들기에 걸린 시간을 구간별로 더해 "[월드 시간]" 줄로 남긴다. 촬영 도구가 이 줄을 기록에 옮긴다.
    ///
    /// 구간 안에서 다른 구간이 열리면 안쪽 시간은 안쪽에만 더한다. 그래서 모든 줄을 더하면 합계와 같다.
    /// 월드를 만들지 않을 때 부르면 아무 일도 하지 않는다. 배치와 난수에는 영향을 주지 않는다.
    /// </summary>
    public static class WorldClock
    {
        private const string Rest = "그 밖";

        private sealed class Part
        {
            public string name;
            public long ticks, startIslandTicks;
            public int count;
        }

        private static readonly List<Part> parts = new List<Part>();
        private static readonly Dictionary<string, Part> byName = new Dictionary<string, Part>();
        private static readonly Stack<Part> open = new Stack<Part>();
        private static bool running, startIsland;
        private static long begin, mark;

        /// <summary>using으로 감싸는 구간 하나.</summary>
        public readonly struct Section : IDisposable
        {
            private readonly bool active;

            internal Section(bool active)
            {
                this.active = active;
            }

            public void Dispose()
            {
                if (active)
                    Leave();
            }
        }

        /// <summary>재기 시작한다. 앞의 월드에서 남은 값은 버린다.</summary>
        public static void Begin()
        {
            parts.Clear();
            byName.Clear();
            open.Clear();
            running = true;
            startIsland = true;
            begin = mark = Stopwatch.GetTimestamp();
            Enter(Rest);
        }

        /// <summary>시작 섬이 끝났다. 처음 한 번 드는 시간(모델과 그림 읽기)을 나머지 섬과 나눠 보려고 적는다.</summary>
        public static void EndStartIsland()
        {
            if (!running)
                return;
            Settle();
            startIsland = false;
        }

        /// <summary>이름 붙은 구간을 연다. using (WorldClock.Measure("..")) 로 쓴다.</summary>
        public static Section Measure(string name)
        {
            if (!running)
                return new Section(false);
            Enter(name);
            return new Section(true);
        }

        /// <summary>오래 걸린 구간부터 한 줄씩, 끝에 합계 한 줄을 남긴다.</summary>
        public static void Report(string why)
        {
            if (!running)
                return;
            Settle();
            running = false;
            open.Clear();

            parts.Sort((a, b) => b.ticks.CompareTo(a.ticks));
            foreach (Part part in parts)
                Debug.Log($"[월드 시간] {part.name}: {Ms(part.ticks):F0}ms (시작 섬 {Ms(part.startIslandTicks):F0}ms, {part.count}회)");
            Debug.Log($"[월드 시간] 합계: {Ms(mark - begin):F0}ms ({why})");
        }

        private static void Enter(string name)
        {
            Settle();
            if (!byName.TryGetValue(name, out Part part))
            {
                part = new Part { name = name };
                byName.Add(name, part);
                parts.Add(part);
            }
            part.count++;
            open.Push(part);
        }

        private static void Leave()
        {
            // 예외로 월드 만들기가 끊겼다가 다시 시작된 경우를 막는다. 맨 밑의 "그 밖"은 남긴다.
            if (!running || open.Count <= 1)
                return;
            Settle();
            open.Pop();
        }

        /// <summary>마지막으로 잰 뒤의 시간을 지금 열린 구간에 더한다.</summary>
        private static void Settle()
        {
            long now = Stopwatch.GetTimestamp();
            if (open.Count > 0)
            {
                Part part = open.Peek();
                part.ticks += now - mark;
                if (startIsland)
                    part.startIslandTicks += now - mark;
            }
            mark = now;
        }

        private static double Ms(long ticks)
        {
            return ticks * 1000.0 / Stopwatch.Frequency;
        }
    }
}
