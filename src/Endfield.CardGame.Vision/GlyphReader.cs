// SPDX-License-Identifier: AGPL-3.0-only
using Endfield.CardGame.Core;
using OpenCvSharp;
using System.Text.Json;

namespace Endfield.CardGame.Vision;

// Class centroids: 9 x 11 foreground occupancy features. No screenshots or game textures.
internal sealed class GlyphReader
{
    private static readonly (int Value, byte[] Weights)[] Values, Digits;
    static GlyphReader()
    {
        using var stream = typeof(GlyphReader).Assembly.GetManifestResourceStream(typeof(GlyphReader), "Glyphs.json")!;
        var json = JsonSerializer.Deserialize<Dictionary<string, byte[]>>(stream)!;
        Values = json.Where(k => k.Key.StartsWith("card")).Select(k => (Cards.Parse(k.Key[4..]).Highest, k.Value)).ToArray();
        Digits = json.Where(k => k.Key.StartsWith("digit")).Select(k => (k.Key[^1] - '0', k.Value)).ToArray();
    }

    public static List<Rect> Components(Mat channel, Rect area, bool white, int threshold, int minHeight, int maxHeight)
    {
        using var roi = channel[area];
        using var mask = roi.Threshold(threshold, 255, white ? ThresholdTypes.Binary : ThresholdTypes.BinaryInv);
        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();
        int n = Cv2.ConnectedComponentsWithStats(mask, labels, stats, centroids);
        List<Rect> items = [];
        for (int i = 1; i < n; i++)
        {
            int h = stats.At<int>(i, 3), w = stats.At<int>(i, 2);
            if (h < minHeight || h > maxHeight || w < 3 || w > 74 || stats.At<int>(i, 4) < 10) continue;
            items.Add(new(area.X + stats.At<int>(i, 0), area.Y + stats.At<int>(i, 1), w, h));
        }
        items.Sort((a,b) => a.X.CompareTo(b.X));
        return items;
    }

    public static unsafe int Classify(Mat channel, Rect area, bool white, int threshold, out double confidence)
    {
        using var crop = channel[area];
        using var ink = crop.Threshold(threshold, 255, white ? ThresholdTypes.Binary : ThresholdTypes.BinaryInv);
        using var small = ink.Resize(new Size(9,11), 0, 0, InterpolationFlags.Area);
        var features = (byte*)small.DataPointer;
        int best = -1, first = int.MaxValue, second = int.MaxValue;
        foreach (var (value, prototype) in white ? Digits : Values)
        {
            int score = 0;
            for (int i = 0; i < 99; i++)
            {
                var delta = (int)features[i] - prototype[i];
                score += delta * delta;
            }
            if (score < first) (best, first, second) = (value, score, first);
            else if (score < second) second = score;
        }
        // Penalize both distance from the class and ambiguous nearest neighbours.
        confidence = Math.Clamp(1 - first / (99 * 65025.0) * 2.5 - Math.Max(0, 0.24 - (second - first) / 850000.0), 0, 1);
        return best;
    }

    public static int Number(Mat channel, Rect area, int top, int height, int threshold, out double confidence)
    {
        confidence = 1;
        var boxes = Components(channel, area, true, threshold, height - 3, height + 3)
            .Where(r => Math.Abs(r.Y - top) <= 3 && r.Width <= height + 1 && r.Width >= 4).ToArray();
        if (boxes.Length is 0 or > 2) return -1;
        var num = 0;
        foreach (var box in boxes)
        {
            int digit = Classify(channel, box, true, threshold, out double score);
            if (box.Width < 0.49 * box.Height && digit != 1) return -1;
            if (score < 0.56) return -1;
            num = num * 10 + digit;
            confidence = Math.Min(confidence, score);
        }
        // At 20 seconds the leading 2 can be joined to the bright clock bezel.
        // A surviving zero is to the right of centre, unlike a real timeout.
        if (height >= 22 && num == 0 && boxes[0].X + boxes[0].Width / 2 > area.X + area.Width / 2 + 5)
            return 20;
        return num <= 20 ? num : -1;
    }
}
