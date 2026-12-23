// SPDX-License-Identifier: AGPL-3.0-only
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame.Core;

// Per-session opt-in. A series starting at the result screen has not played that round.
public sealed record SeriesProgress(int Finished, int Total)
{
    public bool Complete => Finished >= Total;
    public string Label => English
        ? Complete ? $"{Finished} done" : $"Game {Finished + 1}/{Total}"
        : Complete ? $"已完成 {Finished} 局" : $"连打 {Finished + 1}/{Total}";
}

internal sealed class MatchRun(int count)
{
    private Entry _sent;
    private TimeSpan _sentAt, _appeared;
    private int _attempt;
    public bool WaitingForChoice => _sent == Entry.ChooseMode && _last?.Entry == _sent;
    public void Sent(Observation frame, ClickIntent intent)
    {
        _sent = frame.Entry;
        _sentAt = frame.Time;
        _attempt = intent.Attempt;
    }
    private Observation? _last;
    private int _stable;
    private bool _playing, _settled;
    public SeriesProgress Progress { get; private set; } = new(0,count);
    public string? Warning { get; private set; }
    public void Resume()
    {
        if (Warning != null) _sent = Entry.None;
        Warning = null;
        _stable = 0;
        _last = null;
    }

    public ClickIntent? Next(Observation frame, Position? position, bool authorized)
    {
        if (Progress.Complete || _last != null && frame.Frame <= _last.Frame) return null;
        bool same = _last != null && _last.Entry == frame.Entry && _last.Stage == frame.Stage &&
            frame.Time > _last.Time && (frame.Time - _last.Time).TotalSeconds < .6;
        if (!same) _appeared = frame.Time;
        _stable = same ? _stable+1 : 1;
        _last = frame;
        if (frame.Stage == Stage.Bidding && _stable >= 2)
        {
            _sent = Entry.None;
            _settled = false;
        }
        if (frame.Stage == Stage.Playing && frame.Landlord != null && _stable >= 2)
        {
            _sent = Entry.None;
            if (position?.Finished != true) _settled = false;
            if (!_settled) _playing = true;
        }
        if (_playing && (position?.Finished == true || frame.Entry == Entry.Again && _stable >= 3))
        {
            _playing = false;
            _settled = true;
            Progress = Progress with { Finished = Progress.Finished + 1 };
        }
        if (Progress.Complete || !authorized || _stable < 3 || frame.Entry is Entry.None or Entry.Matching) return null;
        if (_playing)
        {
            // Returning to the activity without a settlement leaves a gap in this series.
            Warning = Tr("本局未见结算，已暂停。恢复后继续剩余局数", "No result detected. Resume to play the remaining games.");
            _playing = false;
            return null;
        }
        // Menu transitions can show a selectable-looking card before the
        // game starts accepting input. Use video time, not a frame count alone.
        var dwell = frame.Entry switch { Entry.ChooseMode => 340, Entry.Home => 320, _ => 145 };
        if ((frame.Time - _appeared).TotalMilliseconds < dwell) return null;
        if (_sent == frame.Entry)
        {
            double elapsed = (frame.Time - _sentAt).TotalMilliseconds;
            if (_sent == Entry.ChooseMode)
            {
                if (elapsed < (_attempt switch { 1 => 520, 2 => 680, _ => 850 })) return null;
                if (_attempt < 3)
                    return ClickIntent.Prompt(CommandKind.ChooseCards,frame.EntryPoint,_attempt+1);
                Warning = Tr("三次选择环带斗牌后仍在四人模式，请确认页面后恢复", "Still in four-player mode after three tries. Check the screen before resuming.");
            }
            else if (elapsed > 2400) Warning = Tr("页面未切换，请检查匹配状态后恢复", "Screen unchanged. Check matchmaking before resuming.");
            return null;
        }
        var kind = frame.Entry switch
        {
            Entry.Home => CommandKind.OpenModes, Entry.ChooseMode => CommandKind.ChooseCards,
            Entry.Match => CommandKind.Match, Entry.Again => CommandKind.Again,
            _ => throw new InvalidOperationException()
        };
        return new(kind,frame.EntryPoint);
    }
}
