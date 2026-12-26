// SPDX-License-Identifier: AGPL-3.0-only
using System.IO;
using System.Windows.Media;
using Endfield.CardGame.Cloud;
using Endfield.CardGame.Core;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame;

internal enum MusicTrack { Lobby, Regular, Tense, LowCards, Win, Lose }

internal sealed record SoundOptions
{
    public bool Enabled { get; init; }
    public bool UseBoard { get; init; } = true;
    public bool Chat { get; init; }
    public double ChatChance { get; init; } = .20;
    public string Folder { get; init; } = "";
    public string LobbyMusicFile { get; init; } = "";
    public string RegularMusicFile { get; init; } = "";
    public string MusicFile { get; init; } = "";
    public string LowCardsMusicFile { get; init; } = "";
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
    private bool _awaitingResult;
    private TimeSpan? _lastLobbySeen;
    private bool _matching;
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
        _tracks[MusicTrack.Lobby] = SelectMusic(MusicTrack.Lobby,options.LobbyMusicFile,pack);
        _tracks[MusicTrack.Regular] = SelectMusic(MusicTrack.Regular,options.RegularMusicFile,pack);
        _tracks[MusicTrack.Tense] = SelectMusic(MusicTrack.Tense,options.MusicFile,pack);
        _tracks[MusicTrack.LowCards] = SelectMusic(MusicTrack.LowCards,options.LowCardsMusicFile,pack);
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

    internal static double MusicPlaybackVolume(double volume, string? file)
    {
        // Raise the default listening level while keeping mute and maximum at the slider endpoints.
        double playbackVolume = Math.Pow(Math.Clamp(volume,0,1),.75);
        if (file == null || !string.Equals(Path.GetDirectoryName(file),MusicFolder,StringComparison.OrdinalIgnoreCase))
            return playbackVolume;
        // Match the bundled tracks to Regular.mp3 (-22.54 LUFS integrated).
        double attenuationDb = Path.GetFileName(file).ToLowerInvariant() switch
        {
            "lobby.mp3" => 15.32,
            "lowcards.mp3" => 8.30,
            "m004.mp3" => 4.51,
            "m006.mp3" => 1.65,
            "m007.mp3" => 6.74,
            _ => 0
        };
        return playbackVolume * Math.Pow(10,-attenuationDb / 20);
    }

    private void PlayMusic(MusicTrack track, bool loop = true)
    {
        if (loop && _playing == track) return;
        _playing = track;
        var file = _tracks[track];
        _music.Play(MusicPlaybackVolume(_options.MusicVolume,file),loop,file);
    }

    private void UpdateMusic(Position? position, Stage stage, Entry entry)
    {
        if (!_options.Music) return;
        if (stage == Stage.Lobby ||
            stage == Stage.Covered && position == null && _playing is (null or MusicTrack.Lobby))
        {
            if ((_playing is MusicTrack.Win or MusicTrack.Lose) && _music.Playing) return;
            if (IsEventLobby(entry))
            {
                _awaitingResult = false;
                _matching = entry == Entry.Matching;
                PlayMusic(MusicTrack.Lobby);
            }
            else
            {
                _music.Stop();
                _playing = null;
            }
            return;
        }
        if (stage is Stage.Dealing or Stage.Bidding)
        {
            _awaitingResult = false;
            _matching = false;
            PlayMusic(MusicTrack.Regular);
            return;
        }
        if (position?.Won is bool won)
        {
            _awaitingResult = false;
            if (_settledGame == position.Version.Id) return;
            _settledGame = position.Version.Id;
            PlayMusic(won ? MusicTrack.Win : MusicTrack.Lose,false);
            return;
        }
        _awaitingResult |= stage == Stage.Result;
        if (_awaitingResult)
        {
            if (_playing is not (MusicTrack.Win or MusicTrack.Lose))
            {
                _music.Stop();
                _playing = null;
            }
            return;
        }
        PlayMusic(InGameTrack(position));
    }

    private static bool IsEventLobby(Entry entry) =>
        entry is Entry.Home or Entry.ChooseMode or Entry.Match or Entry.Matching;

    private static MusicTrack InGameTrack(Position? position)
    {
        if (position == null) return MusicTrack.Regular;
        var counts = position.Counts;
        if (counts.Self is 1 or 2 || counts.Left is 1 or 2 || counts.Right is 1 or 2)
            return MusicTrack.LowCards;
        return position.History.Any(turn => turn.Cards.Count is 2 or 4 &&
            Rules.Parse(turn.Cards).Any(move => move.Kind is Kind.Bomb or Kind.Rocket))
            ? MusicTrack.Tense : MusicTrack.Regular;
    }

    public void Update(Session session, bool suspended)
    {
        var screen = session.Latest;
        var table = screen?.Table;
        var stage = table?.Frame.Stage ?? Stage.Lobby;
        // A masked frame can look like an empty lobby before the game UI returns.
        if (stage == Stage.Lobby && table?.Frame.Entry == Entry.None && table.Position is { Finished:false })
            stage = Stage.Covered;
        bool sourceActive = !suspended && _options.Enabled && screen is { Ended:false } &&
            (session.IsReplay ? _options.Replay && !session.Holding && !session.Rebuilding :
             session.Window?.Active == true);
        bool tableActive = sourceActive && table != null;
        if (!tableActive)
        {
            session.DiscardSounds();
            if (_running)
            {
                StopVoices();
                _effect.Stop();
            }
        }
        _running = tableActive;
        var frame = table?.Frame;
        bool lobbyTransition = sourceActive && _playing == MusicTrack.Lobby &&
            (frame == null || frame.Entry == Entry.None && stage is (Stage.Lobby or Stage.Covered)) &&
            (_matching || _lastLobbySeen is { } seen && screen!.At >= seen &&
             screen.At - seen <= TimeSpan.FromSeconds(8));
        if (tableActive && frame != null)
        {
            if (stage == Stage.Lobby && IsEventLobby(frame.Entry))
                _lastLobbySeen = screen!.At;
            if (!lobbyTransition)
                UpdateMusic(table?.Position,stage,frame.Entry);
            while (session.TakeSound() is { } cue) PlayCue(cue);
        }
        _music.Pause(!tableActive && !lobbyTransition);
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
        _awaitingResult = false;
        _lastLobbySeen = null;
        _matching = false;
        _nextChat = 0;
    }

    public void Dispose() => Stop();
}
