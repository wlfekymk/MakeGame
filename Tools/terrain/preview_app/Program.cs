using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using MakeGame.Systems;

/// <summary>게임의 높이 함수를 그대로 돌려 격자 높이와 숲(나무 자리, 숲 정도, 비워 둘 거리)을 파일로 쓴다. preview.py가 읽어 그림과 표를 만든다.</summary>
internal static class Program
{
    /// <summary>인자: 출력 폴더, 월드 시드.</summary>
    private static void Main(string[] args)
    {
        string dir = args[0];
        int seed = args.Length > 1 ? int.Parse(args[1]) : 12345;
        const float Cell = 0.5f;
        var lines = new List<string>();
        var radii = new[] { 80f, 80f, 110f, 80f, 150f, 80f, 110f, 80f };
        // 활엽수 네 가지와 야자 네 가지의 모델 높이(IslandMeshGenerator의 표와 같다)
        var heights = new[] { 10.397f, 12.695f, 7.675f, 14.647f, 7.505f, 8.944f, 11.114f, 13.131f };
        for (int id = 0; id < 8; id++)
        {
            float radius = radii[id];
            var shape = new IslandTerrainShape(seed, id, radius, (IslandTerrainShape.Form)id, 1f, 1f);
            int n = (int)(radius * 2f / Cell) + 1;
            var data = new byte[n * n * 4];
            var watch = Stopwatch.StartNew();
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                    BitConverter.TryWriteBytes(new Span<byte>(data, (j * n + i) * 4, 4),
                        shape.Height(i * Cell - radius, j * Cell - radius));
            double ns = watch.Elapsed.TotalMilliseconds * 1e6 / (n * n);
            File.WriteAllBytes(Path.Combine(dir, $"h{id}.bin"), data);
            var forest = new ForestField(shape, 1234567u + (uint)id, 0.55f, 0.35f, id == 0, heights);
            var trees = new List<string>();
            foreach (var t in forest.PlaceTrees())
                trees.Add(FormattableString.Invariant($"{t.kind} {t.x:F2} {shape.Height(t.x, t.z):F2} {t.z:F2} {t.yaw:F0} {t.scale:F3} {t.lean:F1} {t.leanBearing:F0}"));
            File.WriteAllLines(Path.Combine(dir, $"trees{id}.txt"), trees);
            int m = (int)(radius * 2f) + 1;
            var cover = new byte[m * m * 8];
            for (int j = 0; j < m; j++)
                for (int i = 0; i < m; i++)
                {
                    BitConverter.TryWriteBytes(new Span<byte>(cover, (j * m + i) * 8, 4), forest.Forest(i - radius, j - radius));
                    BitConverter.TryWriteBytes(new Span<byte>(cover, (j * m + i) * 8 + 4, 4), forest.OpenDistance(i - radius, j - radius));
                }
            File.WriteAllBytes(Path.Combine(dir, $"forest{id}.bin"), cover);
            var c = shape.cave;
            lines.Add(FormattableString.Invariant(
                $"{id} {shape.form} {radius} {n} {Cell} {ns:F0} {c.valid} {c.mouthX} {c.mouthZ} {c.outX} {c.outZ} {c.floorY}"));
        }
        File.WriteAllLines(Path.Combine(dir, "index.txt"), lines);
    }
}
