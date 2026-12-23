// SPDX-License-Identifier: AGPL-3.0-only
using Endfield.CardGame.Cloud;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame.Core;

public enum CommandKind { Pick, Submit, Pass, OpenModes, ChooseCards, Match, Again, Bid, Decline,
    OpenEmotes, ScrollUp, ScrollDown, SendEmote, CloseEmotes }
public readonly record struct ClickIntent(CommandKind Kind, PointF Point, int? Rank = null, int Attempt = 1)
{
    public Emote? Emote { get; init; }
    // The fallback points stay inside the same already-verified button.
    public static ClickIntent Prompt(CommandKind kind, PointF point, int attempt)
    {
        double offset = attempt switch { 2 => -.024, 3 => .024, _ => 0 };
        return new(kind, point with { X = point.X + offset }, Attempt:attempt);
    }
}

public sealed record Selection(VersionKey Version, Move Move, string Engine, TimeSpan Elapsed)
{
    public string Explanation(Position p)
    {
        if (Move.Kind == Kind.Pass)
        {
            if (p.Legal().Length == 1) return Tr("无牌可出", "No legal play");
            return p.Leader != p.Landlord && p.Landlord != Seat.Self ? Tr("让队友继续出牌", "Let your partner lead") : Tr("保留手牌", "Save your cards");
        }
        if (Move.Cards == p.Hand) return Tr("这手出完即可获胜", "Play out to win");
        if (p.Leader is { } leader) return English ? $"Beat {leader.Label()} · {p.ToBeat.Display("")}" : $"压过{leader.Label()}的 {p.ToBeat.Display("")}";
        return English ? $"Lead {Move.Name} · {p.Hand.Count - Move.Cards.Count} left" : $"领出{Move.Name}，还剩 {p.Hand.Count - Move.Cards.Count} 张";
    }
}

// Exactly one transaction per AI decision. The caller immediately delivers
// intents on the capture loop or aborts the transaction. There is no click queue.
public sealed class TurnExecution
{
    internal static readonly TimeSpan AnimationWindow = TimeSpan.FromSeconds(5);
    private readonly Position _before;
    private readonly Move _plan;
    private readonly double _reserve;
    private Cards _verified;
    private Cards _expected;
    private bool _waiting;
    private bool _submitted;
    private TimeSpan _sentAt;
    private long _lastFrame = -1;
    private double _clickMs = 235;
    public bool Done { get; private set; }
    public string? Fault { get; private set; }
    public string Status => Fault ?? (Done ? Tr("已确认", "Confirmed") : _submitted ? Tr("等待牌桌确认", "Awaiting confirmation") :
        _plan.Cards.Empty ? Tr("准备过牌", "Preparing pass") : (English ? $"Checking cards  {_verified.Count} / {_plan.Cards.Count}" : $"核对选牌  {_verified.Count} / {_plan.Cards.Count}"));
    public bool Submitted => _submitted;

    public TurnExecution(Position before, Selection selection, double reserveSeconds = 2)
    {
        if (before.Version != selection.Version || !before.Legal().Contains(selection.Move))
            throw new InvalidOperationException(Tr("出牌计划已失效。", "Play plan expired."));
        _before = before;
        _plan = selection.Move;
        _reserve = Math.Max(0, reserveSeconds) * 1000;
    }

    public static double BudgetMs(int cards, double reserveSeconds) =>
        Math.Max(0, reserveSeconds) * 1000 + 600 + Math.Max(cards, 1) * 235;

    public static CardSlot[] Map(Cards cards, CardSlot[] hand)
    {
        var found = new List<CardSlot>();
        var remaining = cards;
        // Rightmost copies first: the next exposed left corner remains visible.
        foreach (var slot in hand.Reverse())
        {
            if (slot.Raised || remaining[slot.Rank] == 0) continue;
            found.Add(slot);
            remaining -= Cards.Of(slot.Rank);
        }
        return remaining.Empty ? found.ToArray() : [];
    }

    public ClickIntent? Abort(string reason)
    {
        Fault ??= reason;
        return null;
    }

    public ClickIntent? Next(Observation o, Position? current, bool ready, bool authorized)
    {
        if (Done || Fault != null) return null;
        if (!authorized) return Abort(Tr("自动操作已取消", "Auto play canceled"));
        if (o.Frame <= _lastFrame) return null;
        _lastFrame = o.Frame;
        if (current == null || current.Version.Id != _before.Version.Id)
            return Abort(Tr("牌局已变化", "Game changed"));
        if (_submitted)
        {
            if (current.Version != _before.Version)
            {
                var committed = current.History.ElementAtOrDefault(_before.History.Length);
                if (committed is not { Seat: Seat.Self } || committed.Cards != _plan.Cards)
                    return Abort(Tr("出牌反馈与计划不同", "Play differs from the plan"));
                Done = true;
            }
            else if (o.Time - _sentAt > TimeSpan.FromMilliseconds(2100))
            {
                // Bombs can obscure the desk for ~2.8 s. Allow time for the
                // original submission to settle, never send it a second time.
                bool obscured = o.Stage == Stage.Covered || o.Stage == Stage.Lobby && o.Entry == Entry.None;
                bool changed = o.Stage == Stage.Playing && !o.PlayVisible &&
                    (o.Counts.Self < 0 || o.Counts.Self == _before.Hand.Count - _plan.Cards.Count) &&
                    (o.Hand == null || o.Hand == _before.Hand - _plan.Cards);
                if (!_plan.MayAnimate || !(obscured || changed) || o.Time - _sentAt > AnimationWindow)
                    return Abort(Tr("提交后未收到确认，请核对", "Play not confirmed. Check the table."));
            }
            return null;
        }

        // A corner can transiently disappear as it slides upward. Wait without
        // sending any input, but only while all other evidence still agrees.
        if (_waiting && o.Hand == null && o.Stage == Stage.Playing && o.PlayVisible &&
            o.Clock == Seat.Self && o.Seconds > 0 && o.Counts == current.Counts &&
            o.Bottom == current.Start.Bottom && o.Landlord == current.Landlord &&
            current.Version == _before.Version && Tracker.MatchesTarget(current,o) &&
            (o.Time - _sentAt).TotalMilliseconds <= 420) return null;
        if (current.Version != _before.Version || o.Clock != Seat.Self || !o.Complete || !o.PlayVisible ||
            o.Hand != current.Hand || o.Bottom != current.Start.Bottom || o.Landlord != current.Landlord ||
            o.Counts != current.Counts || !Tracker.MatchesTarget(current, o) || o.Confidence < .64)
            return Abort(Tr("手牌、回合或按钮变化，请接管", "Hand, turn or buttons changed. Take over."));

        var raised = o.Selected;
        if (o.Seconds is not > 0 || o.Seconds * 1000 < _reserve + 600 + (_plan.Cards.Count - raised.Count) * _clickMs)
            return Abort(Tr("倒计时不足或无法确认", "Timer too low or unreadable"));
        if (_waiting)
        {
            var wait = (o.Time - _sentAt).TotalMilliseconds;
            if (wait > 900) return Abort(Tr("选牌无反馈，请接管", "Selection not confirmed. Take over."));
            if (raised == _verified) return null;
            if (raised != _expected) return Abort(English ? $"Expected {_expected.Display()}, selected {(raised.Empty ? "none" : raised.Display())}" : $"应选 {_expected.Display()}，实际为 {(raised.Empty ? "未选牌" : raised.Display())}");
            if (!ready) return null;
            _clickMs = Math.Max(_clickMs, wait);
            _verified = raised;
            _waiting = false;
        }
        if (raised != _verified) return Abort(Tr("检测到手动选牌，已交还控制", "Manual selection detected. Control returned to you."));
        if (!ready) return null;

        _sentAt = o.Time;
        if (_plan.Kind == Kind.Pass)
        {
            var available = current.Legal().Length > 1;
            if (!current.Leader.HasValue || (available ? o.Pass != PassButton.Skip :
                o.Pass != PassButton.NoMove || !o.NoMoveBanner)) return Abort(Tr("过牌按钮与合法动作不一致", "Pass button does not match legal moves"));
            _submitted = true;
            return new(CommandKind.Pass, o.PassPoint);
        }
        if (o.NoMoveBanner || o.Pass == PassButton.NoMove) return Abort(Tr("游戏显示无牌可出", "Game shows no legal play"));
        var left = _plan.Cards - _verified;
        if (left.Empty)
        {
            if (!o.PlayLit || !current.Legal().Contains(_plan)) return Abort(Tr("出牌尚未亮起或牌型变化", "Play disabled or combination changed"));
            _submitted = true;
            return new(CommandKind.Submit, o.PlayPoint);
        }
        var picks = Map(left, o.Slots);
        if (picks.Length != left.Count || picks[0].Confidence < .65) return Abort(Tr("无法确认下一张牌的位置", "Cannot locate the next card"));
        var slot = picks[0];
        _expected = _verified + Cards.Of(slot.Rank);
        _waiting = true;
        return new(CommandKind.Pick, slot.Click, slot.Rank);
    }
}
