// SPDX-License-Identifier: AGPL-3.0-only
using Endfield.CardGame.Cloud;

namespace Endfield.CardGame.Core;

public sealed record AssistantState(Position? Position, Observation Frame, bool Ready, bool Paused, bool Automatic,
    bool Busy, Selection? Suggestion, string Status, string? Alert, bool Outside, SeriesProgress? Series = null, int DelayMs = 0, BidDecision? BidDecision = null);

// Called serially from the session loop. The owner cancels the loop's authorization
// immediately on focus loss/stop and validates it again at the physical input boundary.
public sealed class Assistant(Decisions engine, bool replay) : IDisposable
{
    private readonly Tracker _tracker = new();
    private readonly TableEmotes _emotes = new();
    private CancellationTokenSource? _request;
    private Task<Selection>? _pending;
    private VersionKey? _version;
    private TurnExecution? _transaction;
    private Selection? _selection;
    private string? _fault;
    private bool _paused, _auto;
    private bool _sawPlay;
    private MatchRun? _run;
    private Auction? _auction;
    private CancellationTokenSource? _bidStop;
    private Task<BidDecision>? _bidRequest;
    private BidDecision? _newBid;
    private Cards? _confirmedClaim;
    private Observation? _claimFrame;
    private sealed record BidClick(Auction Bid, bool Take, TimeSpan SentAt, int Seconds, int Attempt);
    private BidClick? _bidSent;
    private TimeSpan _bidSeen, _bidSince, _delayStart;
    private int _delayMs;
    private bool _delaying;
    public bool TrackingPointer => !_paused && (HasTransaction || _emotes.Pending || _run?.WaitingForChoice == true ||
        _bidSent != null && _auction == _bidSent.Bid);
    public SeriesProgress? Series => _run?.Progress;

    public void StartSeries(int count)
    {
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (replay) return;
        SetAutomatic(true);
        _run = new(count);
    }
    private TimeSpan _waitSince;
    private bool _waiting;
    public bool Automatic => _auto;
    public bool Paused => _paused;
    public Position? Position => _tracker.Current;
    public bool HasTransaction => _transaction != null;
    public IReadOnlyList<Position> Corrections => _tracker.Game?.Revisions ?? [];

    public void Pause(string reason = "已暂停，可手动接管")
    {
        _emotes.Cancel();
        CancelPending();
        _paused = true;
        _fault = reason;
    }

    public void Resume()
    {
        _emotes.Cancel();
        CancelPending();
        _paused = false;
        _fault = null;
        _tracker.Invalidate();
        _run?.Resume();
        _bidSent = null;
    }

    public void SetAutomatic(bool automatic)
    {
        _run = null;
        _bidSent = null;
        _auto = automatic && !replay;
        _sawPlay = !_tracker.Outside && Position is { Finished: false };
        Resume();
    }

    public void Reset()
    {
        _tracker.Reset();
        _confirmedClaim = null;
        _claimFrame = null;
        _sawPlay = false;
        SetAutomatic(false);
    }

    public void Correct(DealStart start, Turn[] events)
    {
        _auto = false;
        _run = null;
        Pause("记录已修改，请核对后恢复");
        _tracker.Revise(start, events);
    }

    private void CancelBid()
    {
        _bidStop?.Cancel();
        _bidStop?.Dispose();
        _bidStop = null;
        _bidRequest = null;
        _auction = null;
    }

    private void ObserveClaim(Observation o)
    {
        // A click can be ignored or retried. Only the visible result on
        // consecutive fresh frames establishes that we took part in the auction.
        if (o.Stage is Stage.Dealing or Stage.Playing or Stage.Result || o.Entry != Entry.None)
            _confirmedClaim = null;
        if (o.Stage != Stage.Bidding || !o.SelfClaimVisible || o.Hand is not { Count: 17 } hand ||
            o.Clock == Seat.Self || o.Bid != null)
        {
            _claimFrame = null;
            return;
        }
        if (_claimFrame is { } prior && prior.Hand == hand && o.Frame > prior.Frame &&
            (o.Time-prior.Time).TotalMilliseconds is > 0 and <= 500)
        {
            _confirmedClaim = hand;
            _bidSent = null;
        }
        _claimFrame = o;
    }

    private void CheckBid(Observation o, DecisionOptions options, Func<ClickIntent,string?> click)
    {
        if (o.Stage == Stage.Playing || o.Stage == Stage.Dealing ||
            o.Stage == Stage.Bidding && o.Clock is Seat.Left or Seat.Right)
            _bidSent = null;
        if (o.Stage != Stage.Bidding || o.Clock != Seat.Self || o.Bid is not { } bid || o.Seconds is not > 0)
        {
            CancelBid();
            return;
        }
        bid = bid with { Rebid = _confirmedClaim == bid.Hand };
        if (_auction != bid || o.Time - _bidSeen > TimeSpan.FromMilliseconds(500))
        {
            CancelBid();
            _auction = bid;
            _bidSeen = _bidSince = o.Time;
            return;
        }
        if (_bidSeen >= o.Time) return;
        _bidSeen = o.Time;
        int seconds = o.Seconds.Value;
        if (seconds <= options.ReserveSeconds + .4) { Pause("夺权剩余时间不足"); return; }
        double stableMs = (o.Time - _bidSince).TotalMilliseconds;
        if (_bidSent is { } sent)
        {
            // Never repeat a stale decision across a changed bid or a frozen countdown.
            if (bid != sent.Bid || seconds > sent.Seconds) { Pause("争夺局面已变化，请确认后恢复"); return; }
            var wait = (o.Time - sent.SentAt).TotalMilliseconds;
            if (stableMs < 260 || wait < (sent.Attempt == 1 ? 680 : 820)) return;
            if (sent.Attempt >= 3 || wait >= 1650)
            {
                Pause("未收到叫抢反馈，请确认后恢复");
                return;
            }
            if (seconds == sent.Seconds) return;
            SendBid(sent.Take,sent.Attempt+1);
            return;
        }
        if (_bidRequest == null)
        {
            _bidStop = new();
            var token = _bidStop.Token;
            _bidRequest = Task.Run(() => engine.BidAsync(bid, options, seconds, token),token);
            return;
        }
        if (!_bidRequest.IsCompleted || stableMs < 420 && seconds > options.ReserveSeconds + 1.2) return;
        BidDecision result;
        try { result = _bidRequest.GetAwaiter().GetResult(); }
        catch (Exception ex)
        {
            Pause(ex is InvalidDataException or TimeoutException or InvalidOperationException or FileNotFoundException ?
                ex.Message : "叫抢决策失败，请检查模型或服务");
            return;
        }
        _bidStop?.Dispose();
        _bidStop = null;
        _bidRequest = null;
        if (result.Auction != bid) return;
        _newBid = result;
        SendBid(result.Take,1);

        void SendBid(bool claim, int attempt)
        {
            var intent = ClickIntent.Prompt(claim ? CommandKind.Bid : CommandKind.Decline,
                claim ? o.PlayPoint : o.PassPoint,attempt);
            if (click(intent) is { } error) { Pause(error); return; }
            _bidSent = new(bid,claim,o.Time,seconds,attempt);
        }
    }

    private void CancelPending()
    {
        CancelBid();
        _request?.Cancel();
        _request?.Dispose();
        _request = null;
        _pending = null;
        _transaction = null;
        _selection = null;
        _delayMs = 0;
        _delaying = false;
        _waiting = false;
    }

    public AssistantState Observe(Observation o, DecisionOptions options, bool authorized, Func<ClickIntent,string?>? click,
        bool suppressDecisions = false, EmoteOptions? emotes = null)
    {
        _newBid = null;
        if (_emotes.IsTransition(o)) o = o with { Stage = Stage.Covered };
        ObserveClaim(o);
        var p = _tracker.Push(o);
        bool canInput = authorized && !replay && click != null;
        if (_auto && !_paused && !canInput) Pause("窗口失焦，自动已暂停");
        if (_auto && _run != null)
        {
            var navigation = _run.Next(o,p,canInput && !_paused);
            if (_run.Warning != null && !_paused) Pause(_run.Warning);
            if (navigation is { } step)
            {
                if (click!(step) is { } failure) Pause(failure);
                else _run.Sent(o,step);
            }
        }
        if (_auto && (Series?.Complete == true || _run == null && _sawPlay &&
            (p?.Finished == true || o.Stage == Stage.Result || o.Entry is Entry.Home or Entry.ChooseMode or Entry.Match ||
             _tracker.Outside && o.Stage is (Stage.Bidding or Stage.Dealing))))
        {
            _auto = false;
            CancelPending();
        }
        if (o.Stage == Stage.Playing && p != null) _sawPlay = true;
        if (_tracker.Outside && o.Stage is (Stage.Dealing or Stage.Bidding)) _sawPlay = false;

        if (_transaction is { } sent && sent.Submitted)
        {
            sent.Next(o, p, _tracker.Ready, canInput && _auto && !_paused);
            if (sent.Fault != null)
            {
                if (o.Stage == Stage.Result || Series != null && o.Entry == Entry.Again) CancelPending();
                else Pause(sent.Fault);
            }
            if (sent.Done) _transaction = null;
        }
        if (p?.Version != _version)
        {
            if (_transaction != null && !_transaction.Submitted) Pause("局面已变化，已交还控制");
            CancelPending();
            _version = p?.Version;
        }
        if (_auto && !_paused && canInput) CheckBid(o,options,click!);
        if (_auto && !_paused && _tracker.Warning != null && _transaction == null) CancelPending();
        if (p is { Finished: false } && !_paused && !suppressDecisions && !_tracker.Outside)
        {
            if (_tracker.Ready && _pending == null && _selection == null)
            {
                var stop = new CancellationTokenSource();
                _request = stop;
                var token = stop.Token;
                var remaining = !replay && o.Seconds is { } seconds ? TimeSpan.FromSeconds(seconds) : (TimeSpan?)null;
                _pending = Task.Run(() => engine.PickAsync(p, options, remaining, token), token);
            }
            if (_pending is { IsCompleted: true } reply)
            {
                _pending = null;
                _request?.Dispose();
                _request = null;
                try
                {
                    var s = reply.GetAwaiter().GetResult();
                    if (s.Version == p.Version)
                    {
                        _selection = s;
                        if (_auto)
                        {
                            _delayStart = o.Time;
                            _delayMs = options.SampleDelay();
                            _delaying = _delayMs > 0;
                        }
                    }
                }
                catch (HttpRequestException ex) { Pause(ex.StatusCode is { } c ? $"云端返回 HTTP {(int)c}" : "无法连接云端"); }
                catch (Exception ex)
                {
                    Pause(ex is InvalidDataException or InvalidOperationException or TimeoutException or FileNotFoundException
                        ? ex.Message : "决策失败，请检查模型或服务设置");
                }
            }
            if ((_selection != null || _pending != null) && _transaction == null && o.Stage == Stage.Covered)
            {
                // An opponent's effect may arrive after their cards and clock.
                // Discard the decision and require a fresh stable table before acting.
                bool recentEffect = p.Target.Any(m => m.MayAnimate) && p.History.Length > p.Passes &&
                    o.Time - p.History[^(p.Passes + 1)].Time <= TurnExecution.AnimationWindow;
                if (_auto && !recentEffect) Pause("牌桌被遮挡，请接管");
                else CancelPending();
            }
            if (_auto && canInput && !_paused && _selection != null)
            {
                if (_transaction == null && _delaying)
                {
                    var budget = TurnExecution.BudgetMs(_selection.Move.Cards.Count,options.ReserveSeconds);
                    var elapsed = (o.Time-_delayStart).TotalMilliseconds;
                    // The displayed timer is rounded. Recompute the available slack on every frame.
                    double slack = Math.Max(0,(o.Seconds ?? 0)*1000d - budget - 1100);
                    _delayMs = (int)Math.Min(_delayMs,elapsed+slack);
                    _delaying = elapsed < _delayMs;
                    if (o.Stage == Stage.Playing && o.Clock == Seat.Self && !o.Selected.Empty)
                        Pause("检测到手动选牌，已交还控制");
                }
                if (!_paused && !_delaying && _transaction == null && _tracker.Ready && _selection != null)
                    _transaction = new TurnExecution(p, _selection, options.ReserveSeconds);
                if (_transaction is { Submitted: false } tx)
                {
                    var intent = tx.Next(o, p, _tracker.Ready, true);
                    if (tx.Fault != null) Pause(tx.Fault);
                    else if (intent.HasValue && click!(intent.Value) is { } error) Pause(error);
                }
            }
            if (o.Clock == Seat.Self && o.PlayVisible && !_tracker.Ready && _transaction == null)
            {
                if (!_waiting) _waitSince = o.Time;
                _waiting = true;
                if (_auto && !_paused && (o.Time - _waitSince).TotalSeconds > 1.2 && _pending != null) CancelPending();
            }
            else _waiting = false;
        }

        // Observe the play we are answering, even if we are already deciding.
        // The picker can only open on another player's confirmed clock.
        if (emotes is { Enabled: true } && _auto && !_paused && canInput && !suppressDecisions &&
            !_tracker.Outside && _tracker.Warning == null && p is { Finished: false } &&
            (p.Active == Seat.Self || _transaction == null && _selection == null && _pending == null) && _bidRequest == null &&
            o.Entry == Entry.None && (o.Stage is Stage.Playing or Stage.Covered || _emotes.Pending && o.Stage == Stage.Lobby))
        {
            if (_emotes.Next(o,p,emotes) is { } intent && click!(intent) is { } error) Pause(error);
        }
        else _emotes.Cancel();

        var alert = _fault ?? _tracker.Warning ?? o.Warning ??
            (_waiting && (o.Time - _waitSince).TotalSeconds > 1.2 ? "等待可靠的牌面，当前不点击" : null);
        var text = p?.Won is { } won && !_tracker.Outside ? (won ? "本方胜利" : "本方落败") :
            o.Stage switch
            {
                Stage.Dealing => "正在发牌", Stage.Bidding => "等待身份确定", Stage.Covered => "等待牌桌恢复",
                Stage.Result => p?.Won is { } v ? (v ? "本方胜利" : "本方落败") : "结算",
                Stage.Lobby => "等待牌桌",
                _ when p == null || _tracker.Outside => "正在核对牌局",
                _ when _transaction != null => _transaction.Status,
                _ when _pending != null => "正在决策",
                _ when _delaying => "准备出牌",
                _ when _tracker.Ready => "轮到本人",
                _ => o.Clock is { } seat ? $"轮到{seat.Label()}" : "等待轮转"
            };
        if (_emotes.Pending) text = "正在发表情";
        else if (Series?.Complete == true && (o.Stage == Stage.Result || p?.Finished == true)) text = Series.Label;
        else if (o.Entry != Entry.None) text = o.Entry switch
        {
            Entry.Home => "活动主页", Entry.ChooseMode => "选择环带斗牌", Entry.Match => "进入匹配",
            Entry.Matching => "正在匹配", _ => "对局结算"
        };
        else if (o.Bid != null && _auto)
        {
            var stage = _auction?.Rebid == true ? "再次争夺" : "首次叫抢";
            text = _bidSent is { } sentBid ? $"{stage} · {(sentBid.Take ? "夺权" : "放弃")}" : $"{stage}决策中";
        }
        return new(p, o, _tracker.Ready, _paused, _auto, _pending != null || _bidRequest != null,
            _tracker.Ready && !_paused && !_tracker.Outside ? _selection : null, text, alert, _tracker.Outside, Series, _delayMs, _newBid);
    }

    public void Dispose() => CancelPending();
}
