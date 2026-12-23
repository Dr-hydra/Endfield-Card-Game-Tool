// SPDX-License-Identifier: AGPL-3.0-only
using Endfield.CardGame.Cloud;

namespace Endfield.CardGame.Core;

public sealed record TableSound(Seat Seat, string? Voice, string? Effect,
    string? Reminder = null, string? Result = null, bool Spring = false, bool Bidding = false);

// Only confirmed actions produce cues. No input clicks, model predictions or log files.
public sealed class TableSounds
{
    private Position? _last;
    private Observation? _previous;
    private readonly int[] _seen = [-1,-1,-1];
    private bool _claimed, _dealt;
    private Cards? _hand;

    public static string VoiceKey(Move move) => move.Kind switch
    {
        Kind.Single or Kind.Pair or Kind.Triple => $"{move.Kind}_{Cards.Names[move.High]}",
        Kind.PlanePairs or Kind.PlaneSingles => "Plane",
        _ => move.Kind.ToString()
    };

    public TableSound? Observe(Observation frame, Position? position)
    {
        var prev = _previous;
        if (prev != null && frame.Frame == prev.Frame) return null;
        _previous = frame;
        var before = _last;
        _last = position;
        if (frame.Stage == Stage.Result || frame.Entry != Entry.None ||
            frame.Stage == Stage.Playing && position != null)
        {
            _dealt = _claimed = false;
            _hand = null;
            Array.Fill(_seen,-1);
        }

        if (frame.Stage == Stage.Bidding && frame.BidLabels is { } labels)
        {
            if (prev?.Stage != Stage.Bidding || prev.Hand != frame.Hand ||
                frame.Hand is not { Count: 17 } hand || prev.BidLabels is not { } old) return null;
            if (_hand != hand)
            {
                _hand = hand;
                _claimed = false;
                Array.Fill(_seen,-1);
                if (!_dealt)
                {
                    _dealt = true;
                    return new(Seat.Self,null,"Deal");
                }
            }
            foreach (var seat in Enum.GetValues<Seat>())
            {
                int i = (int)seat;
                int value = Label(labels,seat);
                if (value != Label(old,seat)) continue;
                // A new turn with the old label gone allows the same seat to bid again.
                if (frame.Clock == seat)
                {
                    if (prev.Clock == seat && value < 0) _seen[i] = -1;
                    continue;
                }
                if (value < 0 || _seen[i] == value) continue;
                _seen[i] = value;
                string key = _claimed ? (value == 1 ? "Raise" : "NoRaise") : (value == 1 ? "Bid" : "NoBid");
                _claimed |= value == 1;
                return new(seat,key,null,Bidding:true);
            }
        }
        if (frame.Stage != Stage.Playing || position == null || before == null ||
            position.Version.Id != before.Version.Id || position.Version == before.Version ||
            position.History.Length <= before.History.Length) return null;
        var turn = position.History[^1];
        // Skip corrections, including a history extended by hand in the editor.
        if (turn.Source == Evidence.Manual || turn.Frame != frame.Frame) return null;
        var move = turn.Cards.Empty ? default : position.Target[0];
        string? fx = move.Kind switch
        {
            Kind.Bomb => "Bomb", Kind.Rocket => "Rocket", Kind.Pass => "Pass",
            Kind.Plane or Kind.PlanePairs or Kind.PlaneSingles => "Plane", _ => "Play"
        };
        var warning = turn.Cards.Empty ? null : turn.Remaining switch { 1 => "Last1", 2 => "Last2", _ => null };
        string? result = position.Won is bool won ? won ? "Win" : "Lose" : null;
        bool spring = position.Finished && position.Full && (turn.Seat == position.Landlord
            ? position.History.All(t => t.Seat == position.Landlord || t.Cards.Empty)
            : position.History.Count(t => t.Seat == position.Landlord && !t.Cards.Empty) == 1);
        return new(turn.Seat,VoiceKey(move),fx,warning,result,spring);
    }

    private static int Label((int Self,int Left,int Right) v, Seat seat) =>
        seat switch { Seat.Self => v.Self, Seat.Left => v.Left, _ => v.Right };
}
