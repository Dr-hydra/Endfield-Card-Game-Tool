// SPDX-License-Identifier: AGPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Endfield.CardGame.Core;
using Microsoft.Win32;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame;

public partial class SoundPanel : UserControl
{
    private static readonly string Cache = Preferences.SoundboardFolder;
    private MainWindow Host => (MainWindow)Window.GetWindow(this);
    private readonly TableAudio.Channel _preview;
    private CancellationTokenSource? _download;
    private string _folder = "";
    private readonly Dictionary<MusicTrack,string> _music = new();
    private MusicTrack SelectedTrack => (MusicTrack)Track.SelectedIndex;
    internal SoundPack Pack { get; private set; } = new();
    internal bool Previewing => _preview.Playing;

    public SoundPanel()
    {
        InitializeComponent();
        _preview = new(Report);
        SetChoices();
    }

    internal void RefreshLanguage()
    {
        SetChoices();
        RefreshPack();
        if (_download != null) DownloadButton.Content = Tr("取消下载", "Cancel download");
        Feedback.Text = "";
    }

    private void SetChoices()
    {
        var track = Track.SelectedIndex;
        Track.ItemsSource = new[]
        {
            Tr("主界面／大厅", "Main menu / lobby"), Tr("普通对局", "Regular play"),
            Tr("紧张局势（炸弹）", "Tense (bomb)"), Tr("余牌警告（1–2 张）", "Low cards (1–2 left)"),
            Tr("胜利", "Victory"), Tr("失败", "Defeat")
        };
        Track.SelectedIndex = track;
        foreach (var seat in new[] { Self, Left, Right })
        {
            var selected = seat.SelectedIndex;
            seat.ItemsSource = new[] { Tr("自动", "Auto"), Tr("男声", "Male"), Tr("女声", "Female"), Tr("静音", "Muted") };
            seat.SelectedIndex = selected;
        }
    }

    internal void Report(string text) => Feedback.Text = text;
    internal void StopPreview() => _preview.Stop();
    internal void Shutdown()
    {
        _download?.Cancel();
        StopPreview();
    }

    internal void Load(SoundOptions options)
    {
        Enable.IsChecked = options.Enabled;
        UseBoard.IsChecked = options.UseBoard;
        _folder = options.Folder ?? "";
        _music[MusicTrack.Lobby] = options.LobbyMusicFile ?? "";
        _music[MusicTrack.Regular] = options.RegularMusicFile ?? "";
        _music[MusicTrack.Tense] = options.MusicFile ?? "";
        _music[MusicTrack.LowCards] = options.LowCardsMusicFile ?? "";
        _music[MusicTrack.Win] = options.WinMusicFile ?? "";
        _music[MusicTrack.Lose] = options.LoseMusicFile ?? "";
        Track.SelectedIndex = 0;
        Music.IsChecked = options.Music;
        Replay.IsChecked = options.Replay;
        Bids.IsChecked = options.Bids;
        Calls.IsChecked = options.Calls;
        Reminders.IsChecked = options.Reminders;
        Effects.IsChecked = options.Effects;
        Chat.IsChecked = options.Chat;
        ChatChance.Value = options.ChatChance;
        Self.SelectedIndex = Math.Clamp(options.Self,0,3);
        Left.SelectedIndex = Math.Clamp(options.Left,0,3);
        Right.SelectedIndex = Math.Clamp(options.Right,0,3);
        Voice.Value = options.VoiceVolume;
        Fx.Value = options.EffectVolume;
        Bgm.Value = options.MusicVolume;
        RefreshPack();
    }

    private void RefreshPack()
    {
        StopPreview();
        var board = SoundPack.ReadBoard(Soundboard.BundledFolder,Cache);
        var custom = SoundPack.Read(_folder);
        PackPath.Text = _folder.Length == 0 ? Tr("自定义音效包（可选）", "Custom pack (optional)") : _folder;
        PackPath.ToolTip = _folder;
        bool complete = board.Count == Soundboard.Count;
        BoardStatus.Text = complete ? (English ? $"All {board.Count} clips available offline." : $"语音包完整，{board.Count} 个片段均可离线使用。") :
            (English ? $"{board.Count} / {Soundboard.Count} clips available. Download missing files to complete the pack." : $"已有 {board.Count} / {Soundboard.Count} 个片段，可联网补全缺失文件。");
        if (_download == null)
        {
            DownloadButton.Visibility = complete ? Visibility.Collapsed : Visibility.Visible;
            DownloadButton.Content = board.Count == 0 ? Tr("下载语音包", "Download voices") : Tr("补全语音包", "Get missing clips");
        }
        var count = custom.Count;
        if (UseBoard.IsChecked == true) custom.FillMissing(board);
        Pack = custom;
        Summary.Text = Pack.Warning ?? (English ? $"{count} custom clips, {Pack.Count} total. Custom files take priority." : $"自定义 {count} 个片段，合计可用 {Pack.Count} 个。自定义文件优先。");
        string? selected = ClipSelector.SelectedValue as string;
        ClipSelector.ItemsSource = Pack.Keys.Where(k => !k.StartsWith("Music."))
            .Select(k => KeyValuePair.Create(k,Caption(k))).OrderBy(x => x.Value).ToArray();
        ClipSelector.SelectedValue = selected ?? "Male.Single_3";
        if (ClipSelector.SelectedIndex < 0 && ClipSelector.Items.Count > 0) ClipSelector.SelectedIndex = 0;
        ShowMusic();
    }

    private static string Caption(string key)
    {
        var parts = key.Split('.');
        var group = parts[0] switch { "Male" => Tr("男声", "Male"), "Female" => Tr("女声", "Female"), "Effects" => Tr("特效", "Effects"), _ => Tr("通用", "Shared") };
        var name = parts[1].Split('_');
        string cue = name[0] switch
        {
            "Chat" => Tr("随机闲聊", "Random chat"), "Deal" => Tr("发牌", "Deal"), "Play" => Tr("出牌", "Play"), "Spring" => Tr("春天", "Spring"),
            "Win" => Tr("胜利", "Victory"), "Lose" => Tr("失败", "Defeat"), "Last1" => Tr("剩一张", "One card left"), "Last2" => Tr("剩两张", "Two cards left"),
            "Bid" => Tr("叫地主", "Bid"), "NoBid" => Tr("不叫", "Skip bid"), "Raise" => Tr("抢地主", "Raise"), "NoRaise" => Tr("不抢", "Skip raise"),
            _ when Enum.TryParse<Kind>(name[0],out var kind) => new Move(default,kind,0).Name,
            _ => name[0]
        };
        string rank = name.Length == 2 ? " " + Cards.Label(Array.IndexOf(Cards.Names,name[1])) : "";
        return $"{group}  /  {cue}{rank}";
    }

    private void TrackChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Track.SelectedIndex < 0) return;
        StopPreview();
        ShowMusic();
    }

    private void ShowMusic()
    {
        var file = _music[SelectedTrack];
        var path = TableAudio.SelectMusic(SelectedTrack,file,Pack);
        MusicPath.ToolTip = path;
        MusicPath.Text = path == null ? Tr("未选择曲目", "No track selected") : file.Length > 0 && path != file ? Tr("自选文件缺失，已回退", "Missing file. Using fallback.") :
            path == file ? Path.GetFileName(path) :
            Path.GetDirectoryName(path) == TableAudio.MusicFolder ?
                Tr("内置 · ", "Built-in · ") + Path.GetFileNameWithoutExtension(path) : Tr("音效包 · ", "Pack · ") + Path.GetFileName(path);
    }

    private async void Download(object sender, RoutedEventArgs e)
    {
        if (_download != null) { _download.Cancel(); return; }
        using var cancel = new CancellationTokenSource();
        _download = cancel;
        DownloadButton.Content = Tr("取消下载", "Cancel download");
        try
        {
            var progress = new Progress<int>(n =>
            {
                if (_download == cancel) BoardStatus.Text = (English ? $"Checking and downloading  {n} / {Soundboard.Count}" : $"正在检查与下载  {n} / {Soundboard.Count}");
            });
            int failed = await Soundboard.DownloadAsync(Cache,progress,cancel.Token);
            if (failed < Soundboard.Count) UseBoard.IsChecked = true;
            Report(failed == 0 ? Tr("语音包已就绪。勾选「启用对局声音」并保存即可使用。", "Voice pack ready. Enable audio to use it.") :
                (English ? $"{failed} downloads failed. Cached clips are available. Retry later." : $"{failed} 个片段下载失败，可稍后补全。已缓存的片段仍可使用。"));
        }
        catch (OperationCanceledException) { Report(Tr("已取消下载，保留已完成的片段。", "Download canceled. Completed clips kept.")); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Report(Tr("无法写入音效缓存，请检查本机存储空间和目录权限。", "Cannot write to the audio cache. Check disk space and permissions.")); }
        finally
        {
            _download = null;
            RefreshPack();
        }
    }

    private void BoardChanged(object sender, RoutedEventArgs e) => RefreshPack();

    private void ChoosePack(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Tr("选择自定义音效包目录", "Choose a custom sound pack folder") };
        if (dialog.ShowDialog(Host) != true) return;
        _folder = dialog.FolderName;
        RefreshPack();
    }

    private void ClearPack(object sender, RoutedEventArgs e)
    {
        _folder = "";
        RefreshPack();
    }

    private void ChooseMusic(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = (English ? $"Choose music for {Track.SelectedItem}" : $"选择{Track.SelectedItem}音乐"), Filter = Tr("音频文件|*.mp3;*.wav;*.m4a;*.wma", "Audio files|*.mp3;*.wav;*.m4a;*.wma") };
        if (dialog.ShowDialog(Host) != true) return;
        StopPreview();
        _music[SelectedTrack] = dialog.FileName;
        Music.IsChecked = true;
        ShowMusic();
    }

    private void ClearMusic(object sender, RoutedEventArgs e)
    {
        StopPreview();
        _music[SelectedTrack] = "";
        ShowMusic();
    }

    private void TestClip(object sender, RoutedEventArgs e)
    {
        if (ClipSelector.SelectedValue is not string key || Pack.Pick(key) is not { } path)
        { Report(Tr("请先下载语音包或选择自定义目录。", "Download the voice pack or choose a custom folder first.")); return; }
        Report(Tr("试听  /  ", "Preview  /  ") + Caption(key));
        _preview.Play(key.StartsWith("Effects.") ? Fx.Value : Voice.Value,false,path);
    }

    private void TestMusic(object sender, RoutedEventArgs e)
    {
        if (TableAudio.SelectMusic(SelectedTrack,_music[SelectedTrack],Pack) is not { } path)
        { Report(Tr("请选择音乐文件。", "Choose a music file.")); return; }
        Report(Tr("试听  /  ", "Preview  /  ") + Path.GetFileName(path));
        _preview.Play(TableAudio.MusicPlaybackVolume(Bgm.Value,path),false,path);
    }

    private void StopClick(object sender, RoutedEventArgs e)
    {
        StopPreview();
        Report(Tr("已停止试听。", "Preview stopped."));
    }

    private void Guide(object sender, RoutedEventArgs e) => MessageBox.Show(Host,
        English ? """
        Choose a folder with any of these files to replace individual sounds.

        Male\Pair_3.mp3, Female\Triple_K.wav, Male\SJ.mp3
        Female\TripleSingle.mp3, Male\Pairs.wav, Voice\Rocket.mp3
        Female\Pass#1.mp3, Female\Pass#2.mp3, Male\Chat#1.wav
        Effects\Play.wav, Effects\Bomb.mp3
        Music\Lobby.mp3, Music\Regular.mp3, Music\Tense.mp3
        Music\LowCards.mp3, Music\Win.mp3, Music\Lose.mp3

        Use # suffixes for random voice and effect variants. Music uses the first track.
        Files stay in place. Save the sound settings again to refresh them.

        You can also specify relative paths in pack.json
        { "Female.Chat": ["a.mp3", "b.mp3"], "Male.Pair_3": ["pair.wav"] }
        """ : """
        选择包含以下文件的目录，可只替换部分声音。

        男声\对3.mp3、女声\三个K.wav、男声\小王.mp3
        女声\三带一.mp3、男声\连对.wav、通用\王炸.mp3
        女声\过牌#1.mp3、女声\过牌#2.mp3、男声\闲聊#1.wav
        特效\出牌.wav、特效\炸弹.mp3
        主菜单界面.mp3、常规对局背景音乐.mp3、紧张对局.mp3
        一张牌_两张牌警告音乐.mp3、胜利音乐.mp3、失败音乐.mp3

        语音、特效加 # 后缀可随机选播。音乐固定使用第一首。文件保留在原目录，修改后重新保存设置即可刷新。

        也可在目录下的 pack.json 中指定相对路径，例如
        { "Female.Chat": ["a.mp3", "b.mp3"], "Male.Pair_3": ["pair.wav"] }
        """,Tr("自定义音效包", "Custom sound packs"),MessageBoxButton.OK,MessageBoxImage.Information);

    private void Reload(object sender, RoutedEventArgs e)
    {
        Load(Host.Config.Sound);
        Report(Tr("已还原为当前设置。", "Saved settings restored."));
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        RefreshPack();
        var options = new SoundOptions
        {
            Enabled = Enable.IsChecked == true, UseBoard = UseBoard.IsChecked == true,
            Folder = _folder, MusicFile = _music[MusicTrack.Tense], Music = Music.IsChecked == true,
            LobbyMusicFile = _music[MusicTrack.Lobby], RegularMusicFile = _music[MusicTrack.Regular],
            LowCardsMusicFile = _music[MusicTrack.LowCards],
            WinMusicFile = _music[MusicTrack.Win], LoseMusicFile = _music[MusicTrack.Lose],
            Replay = Replay.IsChecked == true, Bids = Bids.IsChecked == true, Calls = Calls.IsChecked == true,
            Reminders = Reminders.IsChecked == true, Effects = Effects.IsChecked == true,
            Chat = Chat.IsChecked == true, ChatChance = ChatChance.Value,
            Self = Self.SelectedIndex, Left = Left.SelectedIndex, Right = Right.SelectedIndex,
            VoiceVolume = Voice.Value, EffectVolume = Fx.Value, MusicVolume = Bgm.Value
        };
        var message = Host.Apply(Host.Config with { Sound = options }, sounds:Pack);
        if (!ReferenceEquals(Host.Config.Sound,options))
        {
            Enable.IsChecked = Host.Config.Sound.Enabled;
            Report(message);
            return;
        }
        Report(!options.Enabled ? Tr("已保存，对局声音已关闭。", "Saved. Game audio is off.") :
            !Pack.Keys.Any(k => k.StartsWith("Male.") || k.StartsWith("Female.") || k.StartsWith("Voice."))
                ? Tr("已开启声音。暂无报牌语音，请下载语音包或选择自定义目录。", "Audio is on. For move announcements, download the voice pack or choose a custom folder.")
                : Tr("已保存，对局声音已开启。切回游戏即可播放。", "Saved. Return to the game to hear audio."));
    }
}
