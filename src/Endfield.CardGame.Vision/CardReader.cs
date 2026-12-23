// SPDX-License-Identifier: AGPL-3.0-only
using Endfield.CardGame.Cloud;
using Endfield.CardGame.Core;
using OpenCvSharp;

namespace Endfield.CardGame.Vision;

internal sealed class CardReader(Mat frame, Mat green, Layout layout)
{
    private readonly record struct Glyph(int Rank, Rect Box, double Quality)
    {
        public double X => Box.X + Box.Width * 0.5;
    }

    private List<Glyph> Scan(Rect search, int top, int tolerance, int height, bool hand = false, int? cut = null)
    {
        int dark = cut ?? (hand ? 109 : 125);
        int maxH = height + Math.Max(3, height / 7);
        var found = GlyphReader.Components(green, search, false, dark, height / 2 - 2, maxH)
            .Where(r => (Math.Abs(r.Y - top) <= tolerance || hand && Math.Abs(r.Y - top + 23) <= tolerance)
                      && r.Width >= height * 0.22 && r.Width <= height * 1.57)
            .ToArray();
        List<Glyph> result = [];
        // Overlapping raised jokers can contribute a second letter at baseline height.
        for (int i = 0; i < found.Length; ++i)
        {
            var box = found[i];
            // A joker has a short initial J followed by vertical lettering. The
            // second letter of a raised joker can be in the unraised row.
            if (box.Height < height * 0.76)
            {
                if (found.Any(g => Math.Abs(g.X - box.X) < 6 && g.Y < box.Y - 12)) continue;
                if (box.Width > height * 0.62 || box.Height > height * 0.70) continue;
                using var above = green[new Rect(box.X, box.Y - 3, box.Width, 3)];
                if (above.Mean().Val0 < 161) continue;
                using var below = green[new Rect(box.X, box.Bottom + 1, box.Width, box.Height + 2)];
                if (below.Mean().Val0 > 212) continue;
                using var letter = frame[box];
                var color = letter.Mean();
                int joker = color.Val2 - color.Val1 > 27 ? Cards.Big : Cards.Small;
                result.Add(new(joker, box, 0.92));
                continue;
            }
            // The 1 and the 0 may touch at low resolution, or form separate components.
            if (box.Width < box.Height * 0.47 && i + 1 < found.Length)
            {
                var zero = found[i + 1];
                if (zero.X - box.Right is >= -2 and <= 7 && Math.Abs(zero.Y - box.Y) <= 3 &&
                    Math.Abs(zero.Height - box.Height) <= 3)
                {
                    box = box.Union(zero);
                    i++;
                }
            }
            if (box.Width < box.Height * 0.45) continue;
            int rank = GlyphReader.Classify(green, box, false, dark, out double confidence);
            if (confidence >= 0.50) result.Add(new(rank, box, confidence));
        }
        return result.OrderBy(g => g.X).ToList();
    }

    public Cards? Bottom(out double confidence)
    {
        confidence = 0;
        var glyphs = Scan(Layout.Zones[Area.Bottom].Box, 74, 4, 34);
        if (glyphs.Count != 3 || glyphs.Where((g,i) => Math.Abs(g.X - (884 + 102*i)) > 16).Any()) return null;
        confidence = glyphs.Min(g => g.Quality);
        return Combine(glyphs);
    }

    public (Cards? Hand, CardSlot[] Slots) Hand(int count)
    {
        var glyphs = Scan(new(428,647,1064,138), 694, 6, 43, true);
        if (count == 0 && glyphs.Count == 0) return (default(Cards), []);
        if (count > 0 && glyphs.Count != count || glyphs.Count is < 1 or > 20) return (null, []);
        // A centered row fans out up to its maximum width; the last card has a full face.
        double span = Math.Min(850, (glyphs.Count - 1) * 55);
        List<CardSlot> slots = [];
        for (int i = 0; i < glyphs.Count; i++)
        {
            var g = glyphs[i];
            var expectedX = 930 - span/2 + i * span / Math.Max(1, glyphs.Count - 1);
            if (Math.Abs(g.X - expectedX) > 18 || i > 0 && glyphs[i - 1].Rank < g.Rank) return (null, []);
            bool raised = g.Box.Y < 684;
            slots.Add(new(g.Rank, raised, layout.Map(Area.Hand, g.X, g.Box.Y - 6),
                layout.Map(Area.Hand, g.X, g.Box.Y + 24), g.Quality));
        }
        var cards = Combine(glyphs);
        return cards.HasValue ? (cards, slots.ToArray()) : (null, []);
    }

    private static Cards? Combine(IEnumerable<Glyph> glyphs)
    {
        Cards cards = default;
        foreach (var g in glyphs)
        {
            var next = Cards.Of(g.Rank);
            if (!cards.CanAdd(next)) return null;
            cards += next;
        }
        return cards;
    }

    public Desk DeskFor(Seat seat)
    {
        bool me = seat == Seat.Self;
        var center = seat switch { Seat.Left => 663, Seat.Right => 1257, _ => 960 };
        int y = me ? 589 : 393;
        var badge = new Rect(center - 58, y - 25, 116, 50);
        var caption = GlyphReader.Components(green, badge, true, 161, 26, 38)
            .Where(b => b.Width is >= 26 and <= 40 && Math.Abs(b.Y + b.Height / 2 - y) < 4).ToArray();
        if (caption.Length == 2 && Math.Abs(caption[0].X - center + 35) < 5 &&
            Math.Abs(caption[1].X - center - 3) < 4) return new(DeskKind.Pass, default, .95);

        int cx = seat switch { Seat.Left => 768, Seat.Right => 1152, _ => 960 };
        Rect search = me ? Layout.Zones[Area.Self].Box : Layout.Zones[seat == Seat.Left ? Area.Left : Area.Right].Box;

        using var table = green[new Rect(cx - 25, me ? 551 : 383, 50, 54)];
        using var white = table.Threshold(182,255,ThresholdTypes.Binary);
        double ratio = white.CountNonZero() / 2700d;
        if (ratio < .23) return default;
        if (ratio < .35) return new(DeskKind.Unclear);
        Desk best = new(DeskKind.Unclear);
        // A blurred downscaled corner needs a higher threshold than a crisp native glyph.
        foreach (int threshold in new[] { 126, 145, 109, 158 })
        {
            var glyphs = Scan(search, me ? 540 : 375, 13, me ? 26 : 22, cut: threshold);
            if (glyphs.Count == 0) continue;
            var desk = ReadGroup(cx, glyphs);
            if (desk.Confidence > best.Confidence) best = desk;
            if (best.Confidence > .77) break;
        }
        if (best.Kind == DeskKind.Cards) return best;

        // A plane with wings is drawn in two overlapping rows. Validate both
        // rows separately so suit symbols never stand in for extra cards.
        foreach (int threshold in new[] { 126, 145, 109, 158 })
        {
            int height = me ? 26 : 22;
            var body = Scan(search, me ? 518 : 355, 10, height, cut: threshold);
            if (body.Count < 6 || body.Count % 3 != 0) continue;
            var top = ReadGroup(cx, body);
            if (top.Kind != DeskKind.Cards || !Rules.Parse(top.Cards).Any(m => m.Kind == Kind.Plane)) continue;
            int len = body.Count / 3;
            var row = Scan(search, me ? 560 : 390, 9, height, cut: threshold);
            foreach (int count in new[] { len * 2, len })
            {
                if (row.Count < count) continue;
                var wings = row.OrderBy(g => Math.Abs(g.X - cx + 24)).Take(count).OrderBy(g => g.X).ToList();
                if (Math.Abs((wings.First().X + wings.Last().X) / 2 - (cx - 24)) > 14 ||
                    wings.Zip(wings.Skip(1)).Any(pair => pair.Second.X - pair.First.X is < 20 or > 49)) continue;
                if (Combine(wings) is not { } extra || !top.Cards.CanAdd(extra)) continue;
                var together = top.Cards + extra;
                if (Rules.Parse(together).Any(m => m.Kind is Kind.PlaneSingles or Kind.PlanePairs && m.Wings == extra))
                    return new(DeskKind.Cards, together, Math.Min(top.Confidence, wings.Min(g => g.Quality)));
            }
        }
        return best;
    }

    private static Desk ReadGroup(int cx, List<Glyph> glyphs)
    {
        var cards = Combine(glyphs);
        if (!cards.HasValue || Rules.Parse(cards.Value).Length == 0) return new(DeskKind.Unclear);
        double mid = (glyphs.First().X + glyphs.Last().X) / 2;
        if (Math.Abs(mid - (cx - 21)) > 14) return new(DeskKind.Unclear);
        for (var i = 1; i < glyphs.Count; i++)
        {
            var delta = glyphs[i].X - glyphs[i - 1].X;
            if (delta < 14 || delta > 48) return new(DeskKind.Unclear);
        }
        return new(DeskKind.Cards, cards.Value, glyphs.Min(g => g.Quality));
    }
}
