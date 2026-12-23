// SPDX-License-Identifier: AGPL-3.0-only
using System.IO;
using System.Windows.Media;
using Endfield.CardGame.Cloud;
using Endfield.CardGame.Core;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame;

internal enum MusicTrack { Tense, Win, Lose }

internal sealed record SoundOptions
{
    public bool Enabled { get; init; }
    public bool UseBoard { get; init; } = true;
    public bool Chat { get; init; }
    public double ChatChance { get; init; } = .20;
    public string Folder { get; init; } = "";
    public string MusicFile { get; init; } = "";
    public string WinMusicFile { get; init; } = "";
    public string LoseMusicFile { get; init; } = "";
    public bool Music { get; init; } = true;
    public bool Replay { get; init; } = true;
    public bool Bids { get; init; } = true;
    public bool Calls { get; init; } = true;
    public bool Reminders { get; init; } = true;
    public bool Effects { get; init; } = true;
    public double VoiceVolume { get; init; } = .85;
    public double EffectVolume { get; init; } = .65;
    public double MusicVolume { get; init; } = .24;
    public int Self { get; init; } = 1;
    public int Left { get; init; } = 2;
    public int Right { get; init; } = 1;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ReadLabels => Enabled && (Bids || Effects);
    public int Speaker(Seat seat) => seat switch { Seat.Left => Left, Seat.Right => Right, _ => Self };
}

// All MediaPlayer calls run on the WPF dispatcher, separate from recognition and input.
internal sealed class TableAudio : IDisposable
{
    internal static readonly string MusicFolder = Path.Combine(AppContext.BaseDirectory,"Music");
    private static readonly SoundPack IncludedMusic = SoundPack.Read(MusicFolder);

    internal sealed class Channel(Action<string> report, Action<Channel>? finished = null)
    {
        private MediaPlayer? _player;
        public bool Playing => _player != null;
        private bool _paused;

        public void Play(double volume, bool loop, params string?[] clips)
        {
            Stop();
            var queue = new Queue<string>(clips.OfType<string>().Where(SoundPack.IsAudio));
            void Next()
            {
                if (!queue.TryDequeue(out var path))
                {
                    finished?.Invoke(this);
                    return;
                }
                var player = _player = new MediaPlayer();
                void Done(bool failed)
                {
                    if (_player != player) return;
                    Stop();
                    if (failed) report(Tr("无法播放 ", "Cannot play ") + Path.GetFileName(path) + Tr("，请检查文件或换用 WAV / MP3。", ". Check the file or try WAV or MP3."));
                    Next();
                }
                player.MediaFailed += (_,_) => Done(true);
                player.MediaEnded += (_,_) =>
                {
                    if (_player != player) return;
                    if (!loop || !player.NaturalDuration.HasTimeSpan || player.NaturalDuration.TimeSpan <= TimeSpan.Zero)
                    { Done(false); return; }
                    player.Position = TimeSpan.Zero;
                    if (!_paused) player.Play();
                };
                try
                {
                    player.Volume = Math.Clamp(volume,0,1);
                    player.Open(new Uri(path,UriKind.Absolute));
                    player.Play();
                }
                catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException
                    or NotSupportedException or System.Runtime.InteropServices.COMException or FormatException)
                { Done(true); }
            }
            Next();
        }

        public void Pause(bool pause)
        {
            if (_player == null || _paused == pause) return;
            _paused = pause;
            if (pause) _player.Pause(); else _player.Play();
        }

        public void Stop()
        {
            var player = _player;
            _player = null;
            _paused = false;
            player?.Close();
        }
    }

    private readonly HashSet<Channel> _voices = [];
    private readonly Action<string> _report;
    private readonly Channel _effect, _music;
    private SoundOptions _options = new();
    private SoundPack _pack = new();
    private bool _running;
    private long _nextChat;
    private MusicTrack? _playing;
    private Guid? _settledGame;
    private readonly Dictionary<MusicTrack,string?> _tracks = new();

    public TableAudio(Action<string> report)
    {
        _report = report;
        _effect = new(report);
        _music = new(report);
    }

    public void Configure(SoundOptions options, SoundPack pack)
    {
        Stop();
        _options = options;
        _pack = pack;
        _tracks[MusicTrack.Tense] = SelectMusic(MusicTrack.Tense,options.MusicFile,pack);
        _tracks[MusicTrack.Win] = SelectMusic(MusicTrack.Win,options.WinMusicFile,pack);
        _tracks[MusicTrack.Lose] = SelectMusic(MusicTrack.Lose,options.LoseMusicFile,pack);
    }

    public static string? SelectMusic(MusicTrack track, string file, SoundPack pack)
    {
        if (SoundPack.IsAudio(file) && File.Exists(file)) return file;
        if (pack.Pick("Music."+track) is { } music) return music;
        if (track == MusicTrack.Tense && pack.Pick("Music.BGM") is { } background) return background;
        return IncludedMusic.Pick("Music."+track);
    }

    private void UpdateMusic(Position? position, Stage stage)
    {
        if (!_options.Music) return;
        // History keeps the finished deal even in the lobby. Only announce its result once.
        if (position?.Won is bool won)
        {
            if (_settledGame != position.Version.Id)
            {
                _settledGame = position.Version.Id;
                if (stage != Stage.Lobby)
                {
                    var result = won ? MusicTrack.Win : MusicTrack.Lose;
                    _playing = result;
                    _music.Play(_options.MusicVolume,false,_tracks[result]);
                    return;
                }
            }
            if (stage != Stage.Lobby || _music.Playing) return;
        }
        if (_playing == MusicTrack.Tense) return;
        _playing = MusicTrack.Tense;
        _music.Play(_options.MusicVolume,true,_tracks[MusicTrack.Tense]);
    }

    public void Update(Session session, bool suspended)
    {
        var screen = session.Latest;
        bool active = !suspended && _options.Enabled && screen is { Ended:false, Table:not null } &&
            (session.IsReplay ? _options.Replay && !session.Holding && !session.Rebuilding :
             session.Window?.Active == true);
        if (!active)
        {
            session.DiscardSounds();
            if (_running)
            {
                StopVoices();
                _effect.Stop();
                _music.Pause(true);
                _running = false;
            }
            return;
        }
        if (!_running)
        {
            _running = true;
            _music.Pause(false);
        }
        UpdateMusic(screen!.Table!.Position,screen.Table.Frame.Stage);
        while (session.TakeSound() is { } cue) PlayCue(cue);
    }

    private void PlayCue(TableSound cue)
    {
        int speaker = _options.Speaker(cue.Seat);
        var call = (cue.Bidding ? _options.Bids : _options.Calls) ? _pack.Voice(cue.Voice,speaker) : null;
        var reminder = _options.Reminders ? _pack.Voice(cue.Reminder,speaker) : null;
        string? chat = null;
        // Keep each turn's call and follow-up in order, independently of later turns.
        if (_options.Chat && cue is { Effect:"Play", Reminder:null, Result:null } &&
            Environment.TickCount64 >= _nextChat && Random.Shared.NextDouble() < _options.ChatChance)
        {
            chat = _pack.Voice("Chat",speaker);
            if (chat != null) _nextChat = Environment.TickCount64 + 12000;
        }
        if (call != null || reminder != null || chat != null)
        {
            var voice = new Channel(_report, completed => _voices.Remove(completed));
            _voices.Add(voice);
            voice.Play(_options.VoiceVolume,false,call,reminder,chat);
        }

        if (!_options.Effects) return;
        var effect = cue.Effect == null ? null : _pack.Pick("Effects."+cue.Effect);
        if (cue.Effect == "Rocket") effect ??= _pack.Pick("Effects.Bomb");
        if (cue.Effect is "Rocket" or "Bomb" or "Plane") effect ??= _pack.Pick("Effects.Play");
        var spring = cue.Spring ? _pack.Pick("Effects.Spring") : null;
        bool hasMusic = cue.Result != null && _options.Music &&
            _tracks[cue.Result == "Win" ? MusicTrack.Win : MusicTrack.Lose] != null;
        var result = cue.Result == null || hasMusic ? null : _pack.Pick("Effects."+cue.Result);
        if (effect != null || spring != null || result != null)
            _effect.Play(_options.EffectVolume,false,effect,spring,result);
    }

    private void StopVoices()
    {
        foreach (var voice in _voices) voice.Stop();
        _voices.Clear();
    }

    public void Stop()
    {
        _music.Stop();
        _effect.Stop();
        StopVoices();
        _running = false;
        _playing = null;
        _settledGame = null;
        _nextChat = 0;
    }

    public void Dispose() => Stop();
}
