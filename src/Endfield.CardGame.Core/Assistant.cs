// SPDX-License-Identifier: AGPL-3.0-only
using Endfield.CardGame.Cloud;

namespace Endfield.CardGame.Core;

public sealed record AssistantState(Position? Position, Observation Frame, bool Ready, bool Paused, bool Automatic,
    bool Busy, Selection? Suggestion, string Status, string? Alert, bool Outside, SeriesProgress? Series = null);

// Called serially from the session loop. The owner cancels the loop's authorization
// immediately on focus loss/stop and validates it again at the physical input boundary.
public sealed class Assistant(Decisions engine, bool replay) : IDisposable
{
    private readonly Tracker _tracker = new();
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
    private Task<bool>? _bidRequest;
    private Cards? _bidSent;
    private TimeSpan _bidTime, _bidSeen;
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
        CancelPending();
        _paused = true;
        _fault = reason;
    }

    public void Resume()
    {
        CancelPending();
        _paused = false;
        _fault = null;
        _tracker.Invalidate();
        _run?.Resume();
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
        if (_bidSent == bid.Hand)
        {
            if (o.Time - _bidTime > TimeSpan.FromSeconds(3)) Pause("夺权操作未得到确认，请手动接管");
            return;
        }
        if (_auction != bid || o.Time - _bidSeen > TimeSpan.FromMilliseconds(500))
        {
            CancelBid();
            _auction = bid;
            _bidSeen = o.Time;
            return;
        }
        if (_bidSeen >= o.Time) return;
        _bidSeen = o.Time;
        int seconds = o.Seconds.Value;
        if (seconds <= options.ReserveSeconds + .4) { Pause("夺权剩余时间不足"); return; }
        if (_bidRequest == null)
        {
            _bidStop = new();
            var token = _bidStop.Token;
            _bidRequest = Task.Run(() => engine.BidAsync(bid, options, seconds, token),token);
            return;
        }
        if (!_bidRequest.IsCompleted) return;
        bool take;
        try { take = _bidRequest.GetAwaiter().GetResult(); }
        catch (Exception ex)
        {
            Pause(ex is InvalidDataException or TimeoutException or InvalidOperationException or FileNotFoundException ?
                ex.Message : "叫抢决策失败，请检查模型或服务");
            return;
        }
        CancelBid();
        var intent = take ? new ClickIntent(CommandKind.Bid,o.PlayPoint) : new ClickIntent(CommandKind.Decline,o.PassPoint);
        if (click(intent) is { } error) { Pause(error); return; }
        _bidSent = bid.Hand;
        _bidTime = o.Time;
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
        _waiting = false;
    }

    public AssistantState Observe(Observation o, DecisionOptions options, bool authorized, Func<ClickIntent,string?>? click,
        bool suppressDecisions = false)
    {
        var p = _tracker.Push(o);
        bool canInput = authorized && !replay && click != null;
        if (_auto && !_paused && !canInput) Pause("窗口失焦，自动已暂停");
        if (_auto && _run != null)
        {
            var navigation = _run.Next(o,p,canInput && !_paused);
            if (_run.Warning != null && !_paused) Pause(_run.Warning);
            if (navigation.HasValue && click!(navigation.Value) is { } failure) Pause(failure);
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
                    if (s.Version == p.Version) _selection = s;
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
                if (_auto) Pause("牌桌被遮挡，请接管");
                else CancelPending();
            }
            if (_auto && canInput && !_paused && _selection != null)
            {
                if (_transaction == null && _tracker.Ready)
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
                _ when _tracker.Ready => "轮到本人",
                _ => o.Clock is { } seat ? $"轮到{seat.Label()}" : "等待轮转"
            };
        if (Series?.Complete == true && (o.Stage == Stage.Result || p?.Finished == true)) text = Series.Label;
        else if (o.Entry != Entry.None) text = o.Entry switch
        {
            Entry.Home => "活动主页", Entry.ChooseMode => "选择环带斗牌", Entry.Match => "进入匹配",
            Entry.Matching => "正在匹配", _ => "对局结算"
        };
        else if (o.Bid != null && _auto) text = _bidSent.HasValue ? "等待夺权反馈" : "叫抢决策中";
        return new(p, o, _tracker.Ready, _paused, _auto, _pending != null || _bidRequest != null,
            _tracker.Ready && !_paused && !_tracker.Outside ? _selection : null, text, alert, _tracker.Outside, Series);
    }

    public void Dispose() => CancelPending();
}
