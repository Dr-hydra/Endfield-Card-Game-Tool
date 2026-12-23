// SPDX-License-Identifier: AGPL-3.0-only
namespace Endfield.CardGame.Core;

// Per-session opt-in. A series starting at the result screen has not played that round.
public sealed record SeriesProgress(int Finished, int Total)
{
    public bool Complete => Finished >= Total;
    public string Label => Complete ? $"已完成 {Finished} 局" : $"连打 {Finished+1}/{Total}";
}

internal sealed class MatchRun(int count)
{
    private Entry _sent;
    private TimeSpan _sentAt;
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
            Warning = "本局未见结算，已暂停。恢复后继续剩余局数";
            _playing = false;
            return null;
        }
        if (_sent == frame.Entry)
        {
            if (frame.Time - _sentAt > TimeSpan.FromSeconds(5)) Warning = "页面未切换，请检查匹配状态后恢复";
            return null;
        }
        var kind = frame.Entry switch
        {
            Entry.Home => CommandKind.OpenModes, Entry.ChooseMode => CommandKind.ChooseCards,
            Entry.Match => CommandKind.Match, Entry.Again => CommandKind.Again,
            _ => throw new InvalidOperationException()
        };
        _sent = frame.Entry;
        _sentAt = frame.Time;
        return new(kind,frame.EntryPoint);
    }
}
