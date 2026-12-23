// SPDX-License-Identifier: AGPL-3.0-only
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame.Core;

public enum Kind
{
    Pass, Single, Pair, Triple, TripleSingle, TriplePair, Straight, Pairs,
    Plane, PlaneSingles, PlanePairs, FourSingles, FourPairs, Bomb, Rocket
}

public readonly record struct Move(Cards Cards, Kind Kind, int High, int Length = 1, Cards Wings = default)
{
    internal bool MayAnimate => Kind is Kind.Rocket or Kind.Bomb or Kind.Straight or Kind.Pairs
        or Kind.Plane or Kind.PlaneSingles or Kind.PlanePairs or Kind.FourSingles or Kind.FourPairs;

    public string Name => Kind switch
    {
        Kind.Single => Tr("单张", "Single"),
        Kind.Pair => Tr("对子", "Pair"),
        Kind.Triple => Tr("三张", "Triple"),
        Kind.TripleSingle => Tr("三带一", "Triple + single"),
        Kind.TriplePair => Tr("三带一对", "Triple + pair"),
        Kind.Straight => Tr("顺子", "Straight"),
        Kind.Pairs => Tr("连对", "Pair straight"),
        Kind.Plane => Tr("飞机", "Airplane"),
        Kind.PlaneSingles => Tr("飞机带单", "Airplane + singles"),
        Kind.PlanePairs => Tr("飞机带对", "Airplane + pairs"),
        Kind.FourSingles => Tr("四带二", "Four + two"),
        Kind.FourPairs => Tr("四带两对", "Four + two pairs"),
        Kind.Bomb => Tr("炸弹", "Bomb"),
        Kind.Rocket => Tr("火箭", "Rocket"),
        _ => Tr("过牌", "Pass")
    };
    public bool Beats(Move target) => Kind != Kind.Pass && target.Kind != Kind.Rocket &&
        (target.Kind == Kind.Pass || Kind == Kind.Rocket || (Kind == Kind.Bomb && target.Kind != Kind.Bomb)
          || (Kind == target.Kind && Length == target.Length && High > target.High));
}

public static class Rules
{
    public static Move[] Parse(Cards cards) =>
        cards.Empty ? [default] : Generate(cards, cards.Count).Where(m => m.Cards == cards).ToArray();

    public static Move[] Legal(Cards hand, IReadOnlyList<Move> targets)
    {
        bool follow = targets.Count > 0;
        var moves = new List<Move>();
        var seen = new HashSet<Cards>();
        foreach (var m in Generate(hand, follow ? targets[0].Cards.Count : 0))
        {
            if (follow && !targets.Any(m.Beats)) continue;
            if (seen.Add(m.Cards)) moves.Add(m);
        }
        if (follow) moves.Add(default);
        return moves.ToArray();
    }

    // Restrict the ordinary shapes to the desired size before generating attachments.
    private static IEnumerable<Move> Generate(Cards hand, int size)
    {
        bool Want(int n) => size == 0 || size == n;
        if (hand[Cards.Small] == 1 && hand[Cards.Big] == 1)
            yield return new(Cards.Of(Cards.Small) + Cards.Of(Cards.Big), Kind.Rocket, Cards.Big);
        for (int r = 0; r <= hand.Highest; ++r)
        {
            int n = hand[r];
            if (n == 0) continue;
            if (Want(1)) yield return new(Cards.Of(r), Kind.Single, r);
            if (n >= 2 && Want(2)) yield return new(Cards.Of(r, 2), Kind.Pair, r);
            if (n >= 3)
            {
                var triple = Cards.Of(r, 3);
                if (Want(3)) yield return new(triple, Kind.Triple, r);
                var rest = hand - Cards.Of(r, n);
                if (Want(4))
                    foreach (var a in Attach(rest, 1, false)) yield return new(triple + a, Kind.TripleSingle, r, 1, a);
                if (Want(5))
                    foreach (var a in Attach(rest, 1, true)) yield return new(triple + a, Kind.TriplePair, r, 1, a);
                if (n == 4)
                {
                    var four = Cards.Of(r, 4);
                    yield return new(four, Kind.Bomb, r);
                    if (Want(6))
                        foreach (var a in Attach(rest, 2, false)) yield return new(four + a, Kind.FourSingles, r, 1, a);
                    if (Want(8))
                        foreach (var a in Attach(rest, 2, true)) yield return new(four + a, Kind.FourPairs, r, 1, a);
                }
            }

            for (int copies = 1; copies <= Math.Min(3, n); ++copies)
            {
                Cards series = default, rest = hand;
                for (int high = r; high <= 11 && hand[high] >= copies; ++high)
                {
                    series += Cards.Of(high, copies);
                    rest -= Cards.Of(high, hand[high]);
                    int len = high - r + 1;
                    if (copies == 1 && len >= 5 && Want(len)) yield return new(series, Kind.Straight, high, len);
                    if (copies == 2 && len >= 3 && Want(2 * len)) yield return new(series, Kind.Pairs, high, len);
                    if (copies != 3 || len < 2) continue;
                    if (Want(3 * len)) yield return new(series, Kind.Plane, high, len);
                    if (Want(4 * len))
                        foreach (var a in Attach(rest, len, false)) yield return new(series + a, Kind.PlaneSingles, high, len, a);
                    if (Want(5 * len))
                        foreach (var a in Attach(rest, len, true)) yield return new(series + a, Kind.PlanePairs, high, len, a);
                }
            }
        }
    }

    private static IEnumerable<Cards> Attach(Cards available, int groups, bool pairs, int start = 0)
    {
        if (available.Count < groups * (pairs ? 2 : 1)) yield break;
        for (int r = start; r <= available.Highest; r++)
        {
            int max = pairs ? (available[r] >= 2 ? 1 : 0) : Math.Min(groups, available[r]);
            for (int n = 1; n <= max; ++n)
            {
                var part = Cards.Of(r, pairs ? 2 : n);
                if (groups == n) yield return part;
                else if (r < Cards.Small)
                    foreach (var tail in Attach(available - part, groups - n, pairs, r + 1))
                        yield return part + tail;
            }
        }
    }
}
