// SPDX-License-Identifier: AGPL-3.0-only
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Endfield.CardGame.Core;
using Endfield.CardGame.Vision;
using OpenCvSharp;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame;

internal sealed record ScreenState(AssistantState? Table, BitmapSource? Picture, WindowGeometry Geometry,
    TimeSpan At, TimeSpan Duration, string Source, string? Message = null, bool Ended = false);

internal sealed class Session : IDisposable
{
    private readonly object _sync = new();
    private readonly Assistant _assistant;
    private readonly CancellationTokenSource _stop = new();
    private readonly Recognizer _recognizer = new();
    private readonly string? _path;
    private readonly Task _worker;
    private volatile Preferences _preferences;
    private volatile ScreenState? _latest;
    private volatile bool _hold, _disposed;
    private long _seek = -1;
    private volatile bool _rebuilding;
    private TableSounds _sounds = new();
    private readonly ConcurrentQueue<TableSound> _pending = new();
    public bool Rebuilding => _rebuilding || Interlocked.Read(ref _seek) >= 0;
    public TableSound? TakeSound() => _pending.TryDequeue(out var cue) ? cue : null;
    public void DiscardSounds()
    {
        if (!_pending.IsEmpty) _pending.Clear();
    }
    private long _sequence;
    private int _inputEpoch;
    private int _speed = 1;
    private bool _arm;
    private VersionKey? _logged, _recommended;
    private string? _lastAlert;
    private SeriesProgress? _lastRun;
    private Stage? _lastStage;
    private EmotePage? _lastPage;
    private Entry? _entry;
    private bool _wasPaused;
    private bool _autoMode;
    private TimeSpan _lastProblem;
    public SeriesProgress? Series { get { lock (_sync) return _assistant.Series; } }
    private MouseOutput? _mouse;
    public GameWindow? Window { get; }
    public bool IsReplay => Window == null;
    public bool Holding => _hold;
    public bool ArmPending { get { lock (_sync) return _arm; } }
    public bool Paused { get { lock (_sync) return _assistant.Paused; } }
    public bool Automatic { get { lock (_sync) return _assistant.Automatic || _arm; } }
    public ScreenState? Latest => _latest;
    public volatile bool Preview = true;
    public int Speed { get => Volatile.Read(ref _speed); set => Volatile.Write(ref _speed, value); }

    public Session(Decisions engine, Preferences settings, GameWindow? target, string? path)
    {
        Window = target;
        _path = path;
        _preferences = settings;
        _assistant = new(engine, IsReplay);
        _worker = Task.Run(Run);
    }

    public void SetOptions(Preferences prefs)
    {
        Interlocked.Increment(ref _inputEpoch);
        lock (_sync)
        {
            if (prefs.AI != _preferences.AI || prefs.Layout != _preferences.Layout)
            {
                _arm = false;
                _mouse = null;
                _assistant.SetAutomatic(false);
            }
            _preferences = prefs;
        }
    }

    public void AutomaticMode(bool enabled, int games = 0)
    {
        Interlocked.Increment(ref _inputEpoch);
        lock (_sync)
        {
            _mouse = null;
            _arm = enabled && Window is { Active: false };
            if (games > 0 && enabled) _assistant.StartSeries(games);
            else _assistant.SetAutomatic(enabled);
            if (_arm) _assistant.Pause(Tr("切回游戏后开始自动操作", "Return to the game to start auto play"));
        }
    }

    public void Pause(string? reason = null)
    {
        Interlocked.Increment(ref _inputEpoch);
        lock (_sync)
        {
            _arm = false;
            _mouse = null;
            _assistant.Pause(reason ?? Tr("已暂停，请手动接管", "Paused. Please take over."));
        }
    }

    public void Resume()
    {
        Interlocked.Increment(ref _inputEpoch);
        lock (_sync)
        {
            if (_assistant.Automatic && Window is { Active: false })
                _arm = true;
            else _assistant.Resume();
        }
    }

    public void Reset()
    {
        Interlocked.Increment(ref _inputEpoch);
        lock (_sync)
        {
            _arm = false;
            _mouse = null;
            _assistant.Reset();
            UpdateTable();
        }
    }

    public Position? PriorCorrection { get { lock (_sync) return _assistant.Corrections.LastOrDefault(); } }

    private void UpdateTable()
    {
        if (_latest is { Table: { } table } last) _latest = last with { Table = table with {
            Position = _assistant.Position, Suggestion = null, Ready = false, Paused = _assistant.Paused,
            Automatic = false, Alert = null, Status = _assistant.Paused ? Tr("记录已修改", "History updated") : Tr("正在核对牌局", "Checking table") } };
    }

    public void Edit(VersionKey? expected, DealStart start, Turn[] turns)
    {
        Interlocked.Increment(ref _inputEpoch);
        lock (_sync)
        {
            _arm = false;
            _mouse = null;
            if (_assistant.Position?.Version != expected) throw new InvalidOperationException(Tr("出牌记录已更新，请取消并重新更正。", "History changed. Cancel and edit again."));
            _assistant.Correct(start, turns);
            UpdateTable();
            if (_preferences.LogEnabled) Preferences.Log("correction", new
            {
                initial = start.Hand.ToString(), bottom = start.Bottom.ToString(), start.Landlord,
                events = turns.Select(t => new { t.Seat, cards = t.Cards.ToString() })
            });
        }
    }

    public void Seek(TimeSpan at)
    {
        if (!IsReplay) return;
        Interlocked.Exchange(ref _seek, Math.Max(0, at.Ticks));
        _hold = false;
    }
    public void Hold(bool hold) => _hold = hold;

    private async Task Run()
    {
        try
        {
            if (Window == null) await Replay(_stop.Token);
            else await Live(Window, _stop.Token);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Pause();
            var error = (IsReplay ? Tr("无法读取录像", "Cannot read replay") : Tr("窗口采集中断", "Capture interrupted")) + " / " + ex.Message;
            _latest = new(null, null, default, default, default, "", error, true);
            if (_preferences.LogEnabled) Preferences.Log("error", new { type = ex.GetType().Name, ex.HResult, reason = !IsReplay && ex is IOException ? ex.Message : null });
        }
        finally
        {
            lock (_sync) _assistant.Dispose();
        }
    }

    private IWindowCapture Open(GameWindow window)
    {
        if (_preferences.UseScreen) return new ScreenCapture(window);
        try { return new WindowCapture(window); }
        catch (Exception ex)
        {
            if (_preferences.LogEnabled) Preferences.Log("fallback", ex.HResult);
            return new ScreenCapture(window);
        }
    }

    private async Task Live(GameWindow window, CancellationToken token)
    {
        using var source = Open(window);
        var timer = Stopwatch.StartNew();
        var last = TimeSpan.Zero;
        var geometry = default(WindowGeometry);
        var privilege = window.InputPrivilegeMismatch;
        var lastPreview = TimeSpan.FromSeconds(-1);
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var tick = timer.Elapsed;
            if (!GameWindow.Exists(window.Handle)) throw new IOException(Tr("目标窗口已关闭。", "The game window closed."));
            if (!window.Active && Automatic && !ArmPending && !Paused) Pause(Tr("游戏失焦，已暂停", "Game lost focus. Paused."));
            using var shot = await source.ReadAsync();
            if (shot == null || shot.Timestamp <= last)
            {
                if (timer.Elapsed - lastPreview > TimeSpan.FromSeconds(1.1))
                {
                    if (Automatic && !Paused && !ArmPending) Pause(Tr("未收到新的游戏画面", "No new game frames"));
                    _latest = new(null,null,default,tick,default,source.Name,
                        window.Active ? Tr("未收到新帧，请检查窗口模式或更换采集方式", "No new frames. Check window mode or change capture settings.") : Tr("等待游戏窗口回到前台", "Waiting for game focus"));
                }
                await Task.Delay(25, token);
                continue;
            }
            last = shot.Timestamp;
            lastPreview = tick;
            if (geometry != shot.Geometry)
            {
                if (geometry.IsValid) Pause(Tr("窗口位置或缩放改变，请核对后恢复", "Window position or scale changed. Check before resuming."));
                geometry = shot.Geometry;
            }
            var epoch = Volatile.Read(ref _inputEpoch);
            var config = _preferences;
            var frame = _recognizer.Read(shot.Image, ++_sequence, tick, config.Layout, config.Sound.ReadLabels, config.Emotes.Enabled);
            bool Fresh() => Stopwatch.GetElapsedTime(0) - shot.Timestamp < TimeSpan.FromMilliseconds(350);
            bool Active() => epoch == Volatile.Read(ref _inputEpoch) && !_disposed && window.Active && Fresh() && config == _preferences && !token.IsCancellationRequested;
            string? Send(ClickIntent intent)
            {
                if (privilege) return Tr("系统权限不同，无法发送输入", "Privilege mismatch. Cannot send input.");
                _mouse ??= new MouseOutput(window, geometry);
                var error = _mouse.Click(intent, Active);
                if (_preferences.LogEnabled) Preferences.Log("input", new
                {
                    frame.Frame, kind = intent.Kind.ToString(), intent.Rank, intent.Attempt, _mouse.Parked,
                    entry = frame.Entry.ToString(), frame.Seconds, point = intent.Point, error,
                    emote = intent.Emote?.ToString(), page = frame.Emotes?.Page.ToString()
                });
                return error;
            }

            AssistantState state;
            lock (_sync)
            {
                if (_disposed || config != _preferences || epoch != Volatile.Read(ref _inputEpoch)) continue;
                if (_arm && Active())
                {
                    _arm = false;
                    _assistant.Resume();
                }
                state = _assistant.Observe(frame, config.AI, Active(), Send, emotes:config.Emotes);
                if (!_assistant.TrackingPointer) _mouse = null;
            }
            QueueSound(state, config.Sound.Enabled && window.Active);
            Log(state);
            _latest = new(state, Preview ? Thumbnail(shot.Image) : null, geometry, tick, default, source.Name,
                !Fresh() ? Tr("画面延迟过高", "Capture lag too high") : privilege ? Tr("窗口权限不同，当前只可提示", "Privilege mismatch. Hints only.") : null);
            var rest = TimeSpan.FromMilliseconds(78) - (timer.Elapsed - tick);
            if (rest > TimeSpan.Zero) await Task.Delay(rest, token);
        }
    }

    private async Task Replay(CancellationToken token)
    {
        using var reader = new VideoReader(_path!);
        var interval = TimeSpan.FromSeconds(1.0 / 12);
        var next = TimeSpan.Zero;
        var goal = TimeSpan.Zero;
        var timer = Stopwatch.StartNew();
        var lastPublished = TimeSpan.Zero;
        var eof = false;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            long seek = Interlocked.Exchange(ref _seek, -1);
            if (seek >= 0)
            {
                _rebuilding = true;
                DiscardSounds();
                _sounds = new();
                goal = TimeSpan.FromTicks(seek);
                if (goal < next || eof)
                {
                    reader.Seek(TimeSpan.Zero);
                    next = TimeSpan.Zero;
                    Reset();
                }
                eof = false;
            }
            if (_hold || eof) { await Task.Delay(40,token); continue; }
            var begin = timer.Elapsed;
            using var image = reader.Read(next, token);
            if (image == null)
            {
                eof = true;
                _hold = true;
                _latest = _latest is { } last ? last with { Ended = true, Message = Tr("回放结束", "Replay ended") } :
                    new(null,null,default,default,reader.Duration,Tr("录像回放", "Replay"),Tr("未读到视频帧", "No video frames found"),true);
                continue;
            }
            bool seeking = next < goal;
            var config = _preferences;
            var frame = _recognizer.Read(image, ++_sequence, reader.Time, config.Layout,
                config.Sound.ReadLabels && config.Sound.Replay);
            AssistantState state;
            lock (_sync)
            {
                if (_disposed) return;
                state = _assistant.Observe(frame, config.AI, false, null, seeking);
            }
            QueueSound(state, !seeking && !_rebuilding && config.Sound.Enabled && config.Sound.Replay);
            _rebuilding = seeking;
            Log(state);
            next += interval;
            if (seeking && timer.Elapsed - lastPublished < TimeSpan.FromMilliseconds(160)) continue;
            _latest = new(state, Thumbnail(image), default, reader.Time, reader.Duration, Tr("录像回放", "Replay"),
                seeking ? (English ? $"Rebuilding history  {reader.Time:mm\\:ss} / {goal:mm\\:ss}" : $"正在重建记录  {reader.Time:mm\\:ss} / {goal:mm\\:ss}") : null);
            lastPublished = timer.Elapsed;
            var remain = interval / Speed - (timer.Elapsed - begin);
            if (!seeking && remain > TimeSpan.Zero) await Task.Delay(remain, token);
        }
    }

    private void QueueSound(AssistantState state, bool audible)
    {
        if (_sounds.Observe(state.Frame,state.Position) is { } cue && audible)
            _pending.Enqueue(cue);
    }

    private void Log(AssistantState state)
    {
        if (!_preferences.LogEnabled) return;
        if (state.BidDecision is { } decision)
        {
            var bid = decision.Auction;
            Preferences.Log("bidDecision",new
            {
                state.Frame.Frame, state.Frame.Seconds, decision.Engine,
                stage = bid.Rebid ? "rebid" : "initial", hand = bid.Hand.ToString(),
                bid.Left, bid.Right, decision.ModelPrior, decision.LegalBids, decision.Logits, decision.ModelBid,
                action = decision.Take ? "Bid" : "Decline"
            });
        }
        var p = state.Position;
        if (p != null && p.Version != _logged)
        {
            _logged = p.Version;
            var turn = p.History.LastOrDefault();
            Preferences.Log("position", new
            {
                replay = IsReplay, p.Version, p.Landlord, p.Full, p.Counts, p.Won, p.Active,
                hand = p.Hand.ToString(), bottom = p.Start.Bottom.ToString(), turn?.Number,
                turn?.Seat, cards = turn?.Cards.ToString(), time = state.Frame.Time.TotalSeconds, turn?.Source,
                rows = turn == null ? null : state.Frame.At(turn.Seat).CandidateRows
            });
        }
        if (state.Suggestion is { } s && _recommended != s.Version)
        {
            _recommended = s.Version;
            Preferences.Log("decision", new { s.Version, cards = s.Move.Cards.ToString(), ms = s.Elapsed.TotalMilliseconds, delayMs = state.DelayMs });
        }
        var f = state.Frame;
        bool changed = _wasPaused != state.Paused || _autoMode != state.Automatic || _lastRun != state.Series;
        var page = f.Emotes is { Page: not EmotePage.Closed } menu ? menu.Page : (EmotePage?)null;
        if (changed || !IsReplay && (_entry != f.Entry || _lastStage != f.Stage || _lastPage != page))
        {
            _lastPage = page;
            _entry = f.Entry;
            _lastStage = f.Stage;
            _wasPaused = state.Paused;
            _autoMode = state.Automatic;
            _lastRun = state.Series;
            Preferences.Log("state",new { replay = IsReplay, f.Frame, stage = f.Stage.ToString(), entry = f.Entry.ToString(),
                state.Automatic, state.Paused, state.Series, state.Status, page = page?.ToString(),
                f.Clock, f.Seconds, f.PlayVisible });
        }
        if (state.Alert != _lastAlert || changed || state.Alert != null && f.Time - _lastProblem > TimeSpan.FromSeconds(2))
        {
            _lastAlert = state.Alert;
            _lastProblem = f.Time;
            if (state.Alert != null) Preferences.Log(state.Paused ? "pause" : "observation", new
            {
                replay = IsReplay, f.Frame, state.Alert, state.Status, f.Clock, f.Seconds, f.Counts, hand = f.Hand?.ToString(),
                selected = f.Selected.ToString(), desk = f.Desks.Select(d=>d.ToString()),
                candidateRows = f.Desks.Select(d=>d.CandidateRows), f.PlayVisible, f.PlayLit,
                pass = f.Pass.ToString(), expected = p?.Counts, p?.Active, target = p?.ToBeat.ToString()
            });
        }
    }

    private static BitmapSource Thumbnail(Mat frame)
    {
        int width = Math.Min(960,frame.Width);
        using var small = frame.Resize(new Size(width, Math.Max(1, width * frame.Height / frame.Width)));
        var bitmap = BitmapSource.Create(small.Width, small.Height, 96, 96, PixelFormats.Bgr24, null,
            small.Data, checked((int)(small.Step() * small.Height)), (int)small.Step());
        bitmap.Freeze();
        return bitmap;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stop.Cancel();
        lock (_sync) _assistant.Pause();
        _ = _worker.ContinueWith(_ => _stop.Dispose(), TaskScheduler.Default);
    }
}
