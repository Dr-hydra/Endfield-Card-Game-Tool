// SPDX-License-Identifier: AGPL-3.0-only
using System.Text.Json.Serialization;
using Endfield.CardGame.Cloud;

namespace Endfield.CardGame.Core;

public sealed record EmoteOptions(bool Greet = false, bool Urge = false, bool React = false,
    int WaitSeconds = 8, int ReactionPercent = 50, int IntervalSeconds = 12)
{
    [JsonIgnore] public bool Enabled => Greet || Urge || React;
}

public enum Emote { Hello, Hurry, Impressive, Cheer, Helpless, Great, No, StopHim, Strong }
public enum EmotePage { Closed, Unknown, Top, Bottom }
public sealed record EmoteView(PointF Button, EmotePage Page = EmotePage.Closed,
    IReadOnlyDictionary<Emote,PointF>? Choices = null, PointF Scroll = default);

// One outstanding panel at most. Never operate an already-open user panel.
internal sealed class TableEmotes
{
    private VersionKey? _turn, _attempted;
    private Guid? _greeted, _game;
    private TimeSpan _since, _nextAllowed;
    private Observation? _previous;
    private Emote? _reaction;
    private int _reactionTurn;
    private TimeSpan _reactionUntil;
    private Emote? _pending;
    private TimeSpan _sentAt;
    private CommandKind _step;
    private PointF _button;
    public bool Pending => _pending != null;

    // During the picker fade the seat badge can vanish before the hand
    // counter does. Do not let those frames start an apparent new deal.
    public bool IsTransition(Observation frame) =>
        _step is CommandKind.OpenEmotes or CommandKind.SendEmote or CommandKind.CloseEmotes &&
        frame.Stage == Stage.Dealing && frame.Entry == Entry.None &&
        (frame.Time - _sentAt).TotalMilliseconds is >= 0 and < 600;

    public void Cancel()
    {
        _turn = null;
        _previous = null;
        _reaction = _pending = null;
        _step = default;
    }

    public ClickIntent? Next(Observation o, Position p, EmoteOptions options)
    {
        var previous = _previous;
        if (previous != null && (o.Frame <= previous.Frame || o.Time <= previous.Time)) return null;
        _previous = o;
        if (_turn != p.Version)
        {
            if (_game != p.Version.Id)
            {
                _game = p.Version.Id;
                _reaction = null;
                _nextAllowed = default;
            }
            _turn = p.Version;
            _pending = null;
            previous = null;
            if (p.History.LastOrDefault() is { } t && (t.Seat != Seat.Self || !t.Cards.Empty))
            {
                _reaction = options.React && t.Frame == o.Frame && t.Source is Evidence.Vision or Evidence.HandDelta &&
                    !t.Cards.Empty && Random.Shared.Next(100) < options.ReactionPercent ? Reaction(p,t) : null;
                _reactionTurn = t.Number;
                _reactionUntil = o.Time + TimeSpan.FromSeconds(5);
            }
        }
        if (Pending) return Advance(o,previous,p,options);
        if (o.Stage != Stage.Playing || !o.Complete || o.Emotes is not { Page: EmotePage.Closed } view ||
            p.Active == Seat.Self || o.Clock != p.Active || o.PlayVisible || o.Seconds is not >= 3 ||
            o.Counts != p.Counts || o.Hand != p.Hand || o.Landlord != p.Landlord ||
            o.Bottom != p.Start.Bottom || !o.Selected.Empty || o.Warning != null)
        {
            _previous = null;
            return null;
        }
        if (previous == null || previous.Clock != o.Clock || previous.Seconds < o.Seconds ||
            o.Time - previous.Time > TimeSpan.FromMilliseconds(500)) _since = o.Time;
        var wait = (o.Time - _since).TotalSeconds;
        if (_attempted == p.Version || wait < .32 || o.Time < _nextAllowed) return null;

        Emote choice;
        if (options.Greet && _greeted != p.Version.Id && p.Full && p.History.Length <= 1)
        {
            choice = Emote.Hello;
            _greeted = p.Version.Id;
        }
        else if (options.React && _reaction is { } reaction && o.Time <= _reactionUntil &&
                 p.History.Length - _reactionTurn is 0 or 1)
            choice = reaction;
        else if (options.Urge && wait >= options.WaitSeconds)
            choice = Emote.Hurry;
        else return null;

        _reaction = null;
        _attempted = p.Version;
        _nextAllowed = o.Time + TimeSpan.FromSeconds(options.IntervalSeconds);
        _pending = choice;
        _button = view.Button;
        return Step(o,CommandKind.OpenEmotes,view.Button);
    }

    private static Emote? Reaction(Position p, Turn t)
    {
        var bomb = p.Target.Any(m => m.Kind is Kind.Bomb or Kind.Rocket);
        bool nearlyOut = t.Remaining <= 2 && t.Remaining + t.Cards.Count > 2;
        var previous = p.History.Length > 1 ? p.History[^2] : null;
        if (previous is { Cards.Empty: true } && p.History.Length > 2) previous = p.History[^3];
        if (t.Seat == Seat.Self)
            return nearlyOut || bomb && previous is { Cards.Empty: false }
                ? Emote.Strong : null;
        bool ally = p.Landlord != Seat.Self && t.Seat != p.Landlord;
        if (nearlyOut)
            return ally ? Emote.Cheer : p.Landlord == Seat.Self ? Emote.No : Emote.StopHim;
        if (!ally && bomb && previous is { Seat: Seat.Self, Cards.Empty: false })
            return Random.Shared.Next(2) == 0 ? Emote.Helpless : Emote.No;
        if (p.Target.Any(m => m.MayAnimate)) return ally ? Emote.Great : Emote.Impressive;
        return null;
    }

    private ClickIntent Step(Observation o, CommandKind kind, PointF point)
    {
        _step = kind;
        _sentAt = o.Time;
        var intent = new ClickIntent(kind,point) { Emote = _pending };
        // Selecting an emote dismisses the picker in-game. A second click
        // on the toggle could open it again during the closing animation.
        if (kind is CommandKind.SendEmote or CommandKind.CloseEmotes) _pending = null;
        return intent;
    }

    private ClickIntent? Advance(Observation o, Observation? previous, Position p, EmoteOptions options)
    {
        var elapsed = (o.Time - _sentAt).TotalMilliseconds;
        if (elapsed > 1800)
        {
            _pending = null;
            return null;
        }
        if (o.Emotes is not { Page: not EmotePage.Closed } view)
        {
            // An unrecognised picker can still mask the hand while both
            // counters and a side clock (or our buttons) are visible. Only
            // dismiss a sustained cover immediately following our own click.
            static bool Masked(Observation? f) => f is { Stage: Stage.Covered, Hand: null,
                Counts: { Self: < 0, Left: > 0, Right: > 0 } } &&
                (f.PlayVisible || f.Clock is Seat.Left or Seat.Right);
            if (elapsed >= 1100 && Masked(o) && Masked(previous))
                return Step(o,CommandKind.CloseEmotes,_button);
            if (o.Clock == Seat.Self || o.Stage == Stage.Playing && elapsed > 1100 ||
                _step != CommandKind.OpenEmotes && o.Stage == Stage.Playing) _pending = null;
            return null;
        }
        if (elapsed < (_step == CommandKind.OpenEmotes ? 320 : 145)) return null;
        if (elapsed >= 1100 || o.PlayVisible || o.Clock.HasValue && o.Clock != p.Active)
            return Step(o,CommandKind.CloseEmotes,view.Button);
        if (previous?.Emotes?.Page != view.Page || previous.Time < _sentAt ||
            o.Clock != p.Active || o.Seconds is not >= 2 ||
            o.Counts.Left != p.Counts.Left || o.Counts.Right != p.Counts.Right)
            return null;
        var choice = _pending!.Value;
        if (view.Choices != null && view.Choices.TryGetValue(choice,out var target))
        {
            _nextAllowed = o.Time + TimeSpan.FromSeconds(options.IntervalSeconds);
            return Step(o,CommandKind.SendEmote,target);
        }
        if (_step != CommandKind.OpenEmotes || view.Page == EmotePage.Unknown && elapsed < 550) return null;
        var desired = choice is Emote.Great or Emote.No or Emote.StopHim or Emote.Strong ? EmotePage.Bottom : EmotePage.Top;
        if (view.Page == desired) return null;
        return Step(o,desired == EmotePage.Top ? CommandKind.ScrollUp : CommandKind.ScrollDown,view.Scroll);
    }
}
