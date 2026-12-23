// SPDX-License-Identifier: AGPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Endfield.CardGame.Core;
using Microsoft.Win32;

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
        Track.ItemsSource = new[] { "紧张对局", "胜利", "失败" };
        foreach (var seat in new[] { Self, Left, Right })
            seat.ItemsSource = new[] { "自动", "男声", "女声", "静音" };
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
        _music[MusicTrack.Tense] = options.MusicFile ?? "";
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
        PackPath.Text = _folder.Length == 0 ? "自定义音效包（可选）" : _folder;
        PackPath.ToolTip = _folder;
        bool complete = board.Count == Soundboard.Count;
        BoardStatus.Text = complete ? $"语音包完整，{board.Count} 个片段均可离线使用。" :
            $"已有 {board.Count} / {Soundboard.Count} 个片段，可联网补全缺失文件。";
        if (_download == null)
        {
            DownloadButton.Visibility = complete ? Visibility.Collapsed : Visibility.Visible;
            DownloadButton.Content = board.Count == 0 ? "下载语音包" : "补全语音包";
        }
        var count = custom.Count;
        if (UseBoard.IsChecked == true) custom.FillMissing(board);
        Pack = custom;
        Summary.Text = Pack.Warning ?? $"自定义 {count} 个片段，合计可用 {Pack.Count} 个。自定义文件优先。";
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
        var group = parts[0] switch { "Male" => "男声", "Female" => "女声", "Effects" => "特效", _ => "通用" };
        var name = parts[1].Split('_');
        string cue = name[0] switch
        {
            "Chat" => "随机闲聊", "Deal" => "发牌", "Play" => "出牌", "Spring" => "春天",
            "Win" => "胜利", "Lose" => "失败", "Last1" => "剩一张", "Last2" => "剩两张",
            "Bid" => "叫地主", "NoBid" => "不叫", "Raise" => "抢地主", "NoRaise" => "不抢",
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
        MusicPath.Text = path == null ? "未选择曲目" : file.Length > 0 && path != file ? "自选文件缺失，已回退" :
            path == file ? Path.GetFileName(path) :
            Path.GetDirectoryName(path) == TableAudio.MusicFolder ?
                "内置 · " + Path.GetFileNameWithoutExtension(path) : "音效包 · " + Path.GetFileName(path);
    }

    private async void Download(object sender, RoutedEventArgs e)
    {
        if (_download != null) { _download.Cancel(); return; }
        using var cancel = new CancellationTokenSource();
        _download = cancel;
        DownloadButton.Content = "取消下载";
        try
        {
            var progress = new Progress<int>(n =>
            {
                if (_download == cancel) BoardStatus.Text = $"正在检查与下载  {n} / {Soundboard.Count}";
            });
            int failed = await Soundboard.DownloadAsync(Cache,progress,cancel.Token);
            if (failed < Soundboard.Count) UseBoard.IsChecked = true;
            Report(failed == 0 ? "语音包已就绪。勾选「启用对局声音」并保存即可使用。" :
                $"{failed} 个片段下载失败，可稍后补全。已缓存的片段仍可使用。");
        }
        catch (OperationCanceledException) { Report("已取消下载，保留已完成的片段。"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Report("无法写入音效缓存，请检查本机存储空间和目录权限。"); }
        finally
        {
            _download = null;
            RefreshPack();
        }
    }

    private void BoardChanged(object sender, RoutedEventArgs e) => RefreshPack();

    private void ChoosePack(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "选择自定义音效包目录" };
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
        var dialog = new OpenFileDialog { Title = $"选择{Track.SelectedItem}音乐", Filter = "音频文件|*.mp3;*.wav;*.m4a;*.wma" };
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
        { Report("请先下载语音包或选择自定义目录。"); return; }
        Report("试听  /  " + Caption(key));
        _preview.Play(key.StartsWith("Effects.") ? Fx.Value : Voice.Value,false,path);
    }

    private void TestMusic(object sender, RoutedEventArgs e)
    {
        if (TableAudio.SelectMusic(SelectedTrack,_music[SelectedTrack],Pack) is not { } path)
        { Report("请选择音乐文件。"); return; }
        Report("试听  /  " + Path.GetFileName(path));
        _preview.Play(Bgm.Value,false,path);
    }

    private void StopClick(object sender, RoutedEventArgs e)
    {
        StopPreview();
        Report("已停止试听。");
    }

    private void Guide(object sender, RoutedEventArgs e) => MessageBox.Show(Host,
        """
        选择包含以下文件的目录，可只替换部分声音。

        男声\对3.mp3、女声\三个K.wav、男声\小王.mp3
        女声\三带一.mp3、男声\连对.wav、通用\王炸.mp3
        女声\过牌#1.mp3、女声\过牌#2.mp3、男声\闲聊#1.wav
        特效\出牌.wav、特效\炸弹.mp3
        紧张对局.mp3、胜利音乐.mp3、失败音乐.mp3

        语音、特效加 # 后缀可随机选播。音乐固定使用第一首。文件保留在原目录，修改后重新保存设置即可刷新。

        也可在目录下的 pack.json 中指定相对路径，例如
        { "Female.Chat": ["a.mp3", "b.mp3"], "Male.Pair_3": ["pair.wav"] }
        ""","自定义音效包",MessageBoxButton.OK,MessageBoxImage.Information);

    private void Reload(object sender, RoutedEventArgs e)
    {
        Load(Host.Config.Sound);
        Report("已还原为当前设置。");
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        RefreshPack();
        var options = new SoundOptions
        {
            Enabled = Enable.IsChecked == true, UseBoard = UseBoard.IsChecked == true,
            Folder = _folder, MusicFile = _music[MusicTrack.Tense], Music = Music.IsChecked == true,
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
        Report(!options.Enabled ? "已保存，对局声音已关闭。" :
            !Pack.Keys.Any(k => k.StartsWith("Male.") || k.StartsWith("Female.") || k.StartsWith("Voice."))
                ? "已开启声音。暂无报牌语音，请下载语音包或选择自定义目录。"
                : "已保存，对局声音已开启。切回游戏即可播放。");
    }
}
