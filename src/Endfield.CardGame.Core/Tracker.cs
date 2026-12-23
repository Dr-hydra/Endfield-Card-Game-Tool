// SPDX-License-Identifier: AGPL-3.0-only
using Endfield.CardGame.Cloud;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame.Core;

public sealed class Tracker
{
    private Observation? _previous;
    private readonly bool[] _passSeen = new bool[3];
    private long _lastFrame = -1;
    private TimeSpan? _mismatch;
    private bool _outside;
    public Deal? Game { get; private set; }
    public Position? Current => Game?.Current;
    public string? Warning { get; private set; }
    public bool Ready { get; private set; }
    public bool Outside => _outside;

    public void Reset()
    {
        Game = null;
        Array.Clear(_passSeen);
        _outside = false;
        Invalidate();
    }

    public void Invalidate()
    {
        Ready = false;
        Warning = null;
        _previous = null;
        _mismatch = null;
        _lastFrame = -1;
    }

    public void Revise(DealStart start, Turn[] events)
    {
        if (Game == null)
        {
            var revised = new Deal(start);
            if (events.Length > 0) revised.Revise(start, events);
            Game = revised;
        }
        else Game.Revise(start, events);
        Invalidate();
        _outside = false;
        Array.Clear(_passSeen);
        foreach (var turn in events) _passSeen[(int)turn.Seat] = turn.Cards.Empty;
    }

    public Position? Push(Observation o)
    {
        if (o.Frame <= _lastFrame) return Current;
        _lastFrame = o.Frame;
        var prev = _previous;
        _previous = o;
        Ready = false;
        Warning = null;
        if (o.Stage != Stage.Playing)
        {
            if (o.Stage != Stage.Covered && (o.Stage != Stage.Lobby || o.Entry != Entry.None) &&
                prev?.Stage == o.Stage && Game != null)
            {
                _outside = true;
                if (o.Stage is Stage.Dealing or Stage.Bidding) Game = null;
            }
            return Current;
        }
        if (prev is not { Stage: Stage.Playing } || o.Time <= prev.Time || o.Time - prev.Time > TimeSpan.FromSeconds(1))
            return Current;
        if (o.Landlord == null || prev.Landlord != o.Landlord) return Current;

        // A stable initial deal is a stronger new-game signal than a scene change.
        if (o.Complete && prev.Complete && prev.Counts == o.Counts && prev.Bottom == o.Bottom && prev.Hand == o.Hand)
        {
            bool initial = DealStart.InitialCounts(o.Landlord.Value) == o.Counts;
            if (initial && (Game == null || _outside || Game.Current.Finished ||
                            Game.Current.Landlord != o.Landlord || Game.Current.Start.Bottom != o.Bottom))
            {
                try { Start(DealStart.New(o.Landlord.Value, o.Hand!.Value, o.Bottom!.Value), o); }
                catch (InvalidOperationException ex) { Warning = ex.Message; return Current; }
            }
            else if (!initial && Game == null && o.Clock.HasValue && o.Clock == prev.Clock)
                Join(o, prev);
        }
        if (Current is not { Finished: false } p || p.Landlord != o.Landlord || _outside) return Current;

        // Clear a pass latch only when that seat gets a new turn or the old label actually disappears.
        foreach (var seat in Enum.GetValues<Seat>())
            if (o.Clock == seat && prev.Clock == seat ||
                o.At(seat).Kind is DeskKind.Empty or DeskKind.Cards && prev.At(seat).Kind == o.At(seat).Kind)
                _passSeen[(int)seat] = false;

        if (o.Counts != prev.Counts || o.Counts is { Self: < 0 } or { Left: < 0 } or { Right: < 0 } ||
            o.Hand == null || prev.Hand != o.Hand) return Current;
        if (o.Bottom != null && p.Start.Bottom != o.Bottom)
        {
            Warning = Tr("底牌与本局不符", "Bonus cards do not match this game");
            return Current;
        }

        // Only commit a play after the correct seat lost exactly this multiset
        // (or this count for an opponent). Never charge from an input attempt.
        var active = p.Active;
        var desk = o.At(active);
        bool stable = desk.Kind == prev.At(active).Kind && desk.Cards == prev.At(active).Cards;
        var delta = p.Counts.Get(active) - o.Counts.Get(active);
        bool sameHand = o.Hand == p.Hand;
        if (delta > 0 && stable && desk.Kind == DeskKind.Cards && desk.Cards.Count == delta
            && (active != Seat.Self ? sameHand : p.Hand.Contains(desk.Cards) && p.Hand - desk.Cards == o.Hand))
        {
            Commit(active, desk.Cards, o, Evidence.Vision);
            if (Warning == null) return Current;
        }

        if (o.Counts == p.Counts && sameHand && !p.ToBeat.Empty && o.Clock != active)
        {
            if (stable && desk.Kind == DeskKind.Pass && !_passSeen[(int)active])
            {
                Commit(active, default, o, Evidence.Vision);
                return Current;
            }
            // Missing pass animations can be recovered only from an unambiguous
            // next clock plus unchanged counts. A pass can never start a trick.
            if (o.Clock == prev.Clock && (o.Clock == active.Next() ||
                o.Clock == active.Previous() && p.Passes == 0 && p.Leader == o.Clock))
            {
                Commit(active, default, o, Evidence.Rotation);
                return Current;
            }
        }

        bool off = o.Counts != p.Counts || !sameHand || (o.Clock.HasValue && o.Clock != active && o.Clock == prev.Clock);
        bool badTarget = o.Clock == Seat.Self && o.PlayVisible && !MatchesTarget(p,o);
        if (off || badTarget)
        {
            _mismatch ??= o.Time;
            if (o.Time - _mismatch > TimeSpan.FromMilliseconds(630))
            {
                // A long animation may cover the desk after the hand has settled.
                // Only our own hand gives exact ranks independently of the desk.
                if (active == Seat.Self && delta >= 2 && p.Hand.Contains(o.Hand.Value) &&
                    o.Counts.Left == p.Counts.Left && o.Counts.Right == p.Counts.Right)
                {
                    var played = p.Hand - o.Hand.Value;
                    bool Consistent(Observation frame) => frame.Complete && frame.Confidence >= .64 &&
                        frame.Bottom == p.Start.Bottom && !frame.PlayVisible && frame.Clock != Seat.Self &&
                        frame.At(Seat.Self) is { Kind: not DeskKind.Pass } seen &&
                        seen.Cards.Count < delta && played.Contains(seen.Cards);
                    if (played.Count == delta && Consistent(prev) && Consistent(o) &&
                        Rules.Parse(played).Any(m => m.MayAnimate))
                    {
                        Commit(active,played,o,Evidence.HandDelta);
                        return Current;
                    }
                }
                Warning = delta > 0 && desk.Cards.Count != delta
                    ? (English ? $"{active.Label()} played {delta} cards. Could not read all ranks." : $"{active.Label()}少了 {delta} 张，桌面牌未读全")
                    : Tr("正在重新核对余数与待压牌", "Rechecking counts and previous play");
                if (o.Complete && prev.Complete && o.Clock == prev.Clock && o.Clock != null &&
                    o.Bottom == prev.Bottom && p.Hand.Contains(o.Hand.Value) &&
                    o.Counts.Left <= p.Counts.Left && o.Counts.Right <= p.Counts.Right &&
                    o.Counts is { Self: > 0, Left: > 0, Right: > 0 })
                {
                    if (RecoverRotation(p,o,prev)) Warning = null;
                    else if (o.Clock == Seat.Self && o.PlayVisible && prev.PlayVisible &&
                        o.Time - _mismatch > TimeSpan.FromMilliseconds(940))
                        Join(o,prev);
                }
            }
            return Current;
        }
        _mismatch = null;
        Ready = o.Clock == Seat.Self && prev.Clock == Seat.Self && o.PlayVisible && prev.PlayVisible &&
                o.Complete && prev.Complete && o.Bottom == p.Start.Bottom && prev.Bottom == p.Start.Bottom &&
                o.Selected == prev.Selected && o.Pass == prev.Pass && o.PlayLit == prev.PlayLit &&
                MatchesTarget(p, o) && MatchesTarget(p, prev);
        return Current;
    }

    public static bool MatchesTarget(Position p, Observation o)
    {
        if (p.Leader is { } leader)
        {
            var last = o.At(leader);
            if (last.Kind != DeskKind.Cards || last.Cards.Empty || last.Confidence < .58) return false;
            if (last.Cards != p.ToBeat)
            {
                // A later partial corner reading must not turn an already
                // confirmed pair into a single. Require the exact ledger turn
                // and unchanged player, hand, counts and bottom cards.
                if (!p.ToBeat.Contains(last.Cards) || p.Active != Seat.Self || o.Clock != Seat.Self ||
                    o.Hand != p.Hand || o.Counts != p.Counts || o.Landlord != p.Landlord ||
                    o.Bottom != p.Start.Bottom || p.History.Length <= p.Passes) return false;
                var turn = p.History[^(p.Passes + 1)];
                if (turn.Seat != leader || turn.Cards != p.ToBeat || turn.Remaining != o.Counts.Get(leader)) return false;
            }
            if (p.Passes == 1 && o.At(leader.Next()).Kind != DeskKind.Pass) return false;
            return o.Pass != PassButton.Absent;
        }
        return o.Pass == PassButton.Absent && o.At(Seat.Left).Kind == DeskKind.Empty && o.At(Seat.Right).Kind == DeskKind.Empty;
    }

    private void Start(DealStart start, Observation o)
    {
        Game = new Deal(start);
        _outside = false;
        _mismatch = null;
        for (int i = 0; i < 3; ++i) _passSeen[i] = o.Desks[i].Kind == DeskKind.Pass;
    }

    // A missed pass can leave two exposed actions between stable frames.
    // Validate the whole sequence against the clock and all counts before committing.
    private bool RecoverRotation(Position p, Observation o, Observation prev)
    {
        var seat = p.Active;
        var moves = new List<(Seat Seat,Cards Cards)>();
        while (seat != o.Clock && moves.Count < 2)
        {
            var desk = o.At(seat);
            if (!desk.HasMove || desk.Kind != prev.At(seat).Kind || desk.Cards != prev.At(seat).Cards ||
                desk.Cards.Count != p.Counts.Get(seat) - o.Counts.Get(seat)) return false;
            moves.Add((seat,desk.Cards));
            seat = seat.Next();
        }
        if (moves.Count == 0) return false;
        try
        {
            var probe = new Deal(p.Start);
            foreach (var t in p.History) probe.Commit(t.Seat,t.Cards,t.Time,t.Source,t.Frame);
            foreach (var m in moves) probe.Commit(m.Seat,m.Cards,o.Time,Evidence.Rotation,o.Frame);
            if (probe.Current.Counts != o.Counts || probe.Current.Hand != o.Hand ||
                o.Clock == Seat.Self && !MatchesTarget(probe.Current,o)) return false;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { return false; }
        foreach (var m in moves) Commit(m.Seat,m.Cards,o,Evidence.Rotation);
        return true;
    }

    private void Join(Observation o, Observation prev)
    {
        var active = o.Clock!.Value;
        Play? target = null;
        int passes = 0;
        foreach (var seat in new[] { active.Previous(), active.Next() })
        {
            var d = o.At(seat);
            if (prev.At(seat).Kind != d.Kind || prev.At(seat).Cards != d.Cards || d.Kind == DeskKind.Unclear) return;
            if (d.Kind == DeskKind.Pass) passes++;
            else if (d.Kind == DeskKind.Cards)
            {
                target = new(seat, d.Cards.Tokens());
                break;
            }
            else break;
        }
        if (target == null && active == Seat.Self && o.Pass != PassButton.Absent) return;
        try
        {
            var start = new DealStart(o.Landlord!.Value,o.Hand!.Value,o.Bottom!.Value,o.Counts,active,target,false,
                target == null ? 0 : passes);
            if (Game != null)
            {
                // A partial row can itself look like a legal straight. Never
                // resync to it if the missing play is the only count change.
                var before = Game.Current;
                if (before.Active == active && before.Counts == o.Counts && before.Hand == o.Hand) return;
                if (target != null && before.Active == target.Seat &&
                    before.Counts.Total() - o.Counts.Total() == before.Counts.Get(target.Seat) - o.Counts.Get(target.Seat) &&
                    before.Counts.Total() - o.Counts.Total() != target.Cards.Length) return;
                var sample = new Deal(start).Current;
                if (!MatchesTarget(sample,o) || !MatchesTarget(sample,prev) ||
                    o.Pass != prev.Pass || o.Selected != prev.Selected || o.Confidence < .64) return;
                if (o.Pass == PassButton.NoMove && sample.Legal().Length > 1) return;
            }
            Start(start,o);
            Warning = null;
        }
        catch (InvalidOperationException ex) { Warning = ex.Message; }
    }

    private void Commit(Seat active, Cards cards, Observation o, Evidence source)
    {
        try
        {
            Game!.Commit(active, cards, o.Time, source, o.Frame);
            _passSeen[(int)active] = cards.Empty;
            _mismatch = null;
        }
        catch (InvalidOperationException ex) { Warning = ex.Message; }
    }
}
