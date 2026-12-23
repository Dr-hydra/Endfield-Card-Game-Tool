// SPDX-License-Identifier: AGPL-3.0-only
using Endfield.CardGame.Cloud;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame.Core;

public sealed record DealStart(Seat Landlord, Cards Hand, Cards Bottom, CardCounts Counts, Seat First,
    Play? Target = null, bool Full = true, int Passes = 0)
{
    public static DealStart New(Seat landlord, Cards hand, Cards bottom) =>
        new(landlord, hand, bottom, InitialCounts(landlord), landlord);

    public static CardCounts InitialCounts(Seat lord) => new(lord == Seat.Self ? 20 : 17,
        lord == Seat.Left ? 20 : 17, lord == Seat.Right ? 20 : 17);
}

public enum Evidence { Vision, Rotation, Manual, Simulation, HandDelta }
public sealed record Turn(int Number, Seat Seat, Cards Cards, int Remaining, TimeSpan Time, Evidence Source, long Frame);
public readonly record struct VersionKey(Guid Id, int Revision);
public sealed record Position(VersionKey Version, DealStart Start, Cards Hand, CardCounts Counts,
    Seat Active, Seat? Leader, Move[] Target, int Passes, Turn[] History)
{
    public Seat Landlord => Start.Landlord;
    public bool Full => Start.Full;
    public bool Finished => Counts.Self == 0 || Counts.Left == 0 || Counts.Right == 0;
    public bool? Won => !Finished ? null : (Counts.Get(Landlord) == 0) == (Landlord == Seat.Self);
    public Cards Played => History.Aggregate(default(Cards), (set, t) => set + t.Cards);
    public Cards? Unplayed => Full ? Cards.Deck - Played : null;
    public Cards? Outside => Unplayed - Hand;
    public Cards ToBeat => Target.Length == 0 ? default : Target[0].Cards;
    public Move[] Legal() => Finished || Active != Seat.Self ? [] : Rules.Legal(Hand, Target);
    public TableView PublicView() => new(Landlord, Hand.Tokens(), Start.Bottom.Tokens(), Counts,
        Leader.HasValue && !ToBeat.Empty ? new(Leader.Value, ToBeat.Tokens()) : null,
        History.Select(t => new Play(t.Seat, t.Cards.Tokens())).ToArray(), Full);
}

public static class CountExtensions
{
    public static int Get(this CardCounts n, Seat seat) => seat switch
    {
        Seat.Self => n.Self, Seat.Left => n.Left, Seat.Right => n.Right, _ => throw new ArgumentOutOfRangeException(nameof(seat))
    };
    public static CardCounts Set(this CardCounts n, Seat seat, int value) => seat switch
    {
        Seat.Self => n with { Self = value }, Seat.Left => n with { Left = value },
        Seat.Right => n with { Right = value }, _ => throw new ArgumentOutOfRangeException(nameof(seat))
    };
    public static int Total(this CardCounts c) => c.Left + c.Right + c.Self;
}

// A new position is published only after the whole transaction passes validation.
// A rejected correction leaves the previous version and its evidence intact.
public sealed class Deal
{
    public Position Current { get; private set; }
    public List<Position> Revisions { get; } = [];

    public Deal(DealStart start)
    {
        var initial = DealStart.InitialCounts(start.Landlord);
        Require(start.Hand.Count == start.Counts.Self, Tr("手牌与本人余数不符", "Your hand size does not match your card count"));
        foreach (var s in Enum.GetValues<Seat>())
            Require(start.Counts.Get(s) > 0 && start.Counts.Get(s) <= initial.Get(s), Tr("座位余数不正确", "Invalid card count for a seat"));
        Require(start.Bottom.Count == 3 || !start.Full && start.Bottom.Empty, Tr("底牌应为三张", "Enter exactly three bonus cards"));
        if (start.Full)
        {
            Require(start.First == start.Landlord && start.Target == null && start.Counts == initial, Tr("初始座次或张数不正确", "Invalid starting seat or card count"));
            Require(start.Landlord == Seat.Self ? start.Hand.Contains(start.Bottom) : start.Hand.CanAdd(start.Bottom),
                    Tr("底牌归属与手牌矛盾", "Bonus cards conflict with your starting hand"));
        }
        var target = start.Target is null ? default : Cards.Parse(string.Join(" ", start.Target.Cards));
        var patterns = target.Empty ? Array.Empty<Move>() : Rules.Parse(target);
        Require(target.Empty ? start.Passes == 0 && start.Target == null :
            patterns.Length > 0 && start.Passes is 0 or 1 && start.Target!.Seat ==
                (start.Passes == 0 ? start.First.Previous() : start.First.Next()), Tr("待压牌或过牌次数不正确", "Invalid previous move or pass count"));
        Require(target.CanAdd(start.Hand), Tr("待压牌与当前手牌冲突", "The previous play conflicts with your hand"));
        Current = new(new(Guid.NewGuid(), 0), start, start.Hand, start.Counts, start.First,
            start.Target?.Seat, patterns, start.Passes, []);
    }

    public void Commit(Seat seat, Cards cards, TimeSpan time, Evidence source, long frame = 0)
    {
        var p = Current;
        Require(!p.Finished && p.Active == seat, Tr("行动顺序不正确", "Incorrect turn order"));
        var remaining = p.Counts.Get(seat) - cards.Count;
        Require(remaining >= 0, Tr("出牌超过该座位余数", "Play exceeds the cards remaining"));
        if (seat == Seat.Self) Require(p.Hand.Contains(cards), Tr("本人手牌中没有这些牌", "You do not hold these cards"));
        var hand = seat == Seat.Self ? p.Hand - cards : p.Hand;
        var counts = p.Counts.Set(seat, remaining);
        var played = p.Played;
        Require(played.CanAdd(cards) && (played + cards).CanAdd(hand), Tr("点数超过一副牌", "Rank count exceeds one deck"));
        if (!p.Full && p.Start.Target is { } known)
            Require((played + cards + hand).CanAdd(Cards.Parse(string.Join(" ",known.Cards))), Tr("已知牌数冲突", "Known cards conflict"));
        if (p.Full)
        {
            Require(counts.Total() + played.Count + cards.Count == 54, Tr("牌数不守恒", "Card totals do not add up"));
            // Cards played by other seats cannot consume the landlord's known bottom cards.
            if (p.Landlord != Seat.Self)
            {
                var others = p.History.Where(x => x.Seat != p.Landlord).Aggregate(hand, (sum, x) => sum + x.Cards);
                if (seat != p.Landlord) others += cards;
                Require(others.CanAdd(p.Start.Bottom), Tr("公开底牌与拓荒者持牌矛盾", "A Pioneer cannot hold the Warlord’s bonus cards"));
            }
        }
        var targets = p.Target;
        var leader = p.Leader;
        int passes = p.Passes;
        if (cards.Empty)
        {
            Require(targets.Length != 0, Tr("领出不能过牌", "You cannot pass on the lead"));
            if (++passes == 2)
            {
                Require(leader == seat.Next(), Tr("过牌轮次矛盾", "Pass order is inconsistent"));
                targets = [];
                passes = 0;
                leader = null;
            }
        }
        else
        {
            var options = Rules.Parse(cards);
            targets = options.Where(m => p.Target.Length == 0 || p.Target.Any(m.Beats)).ToArray();
            Require(targets.Length != 0, Tr("牌型不合法或压不过上一手", "Invalid combination or too low to beat the last play"));
            leader = seat;
            passes = 0;
        }
        var t = new Turn(p.History.Length + 1, seat, cards, remaining, time, source, frame);
        Current = new(new(p.Version.Id, p.Version.Revision + 1), p.Start, hand, counts, seat.Next(),
            leader, targets, passes, [.. p.History, t]);
    }

    public void Revise(DealStart start, IEnumerable<Turn> corrected)
    {
        var rebuilt = new Deal(start);
        foreach (var t in corrected) rebuilt.Commit(t.Seat, t.Cards, t.Time, t.Source, t.Frame);
        Revisions.Add(Current);
        Current = rebuilt.Current with { Version = new(Current.Version.Id, Current.Version.Revision + 1) };
    }

    private static void Require(bool valid, string error)
    {
        if (!valid) throw new InvalidOperationException(error);
    }
}
