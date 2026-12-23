// SPDX-License-Identifier: AGPL-3.0-only
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Endfield.CardGame.Cloud;
using Endfield.CardGame.Core;
using Endfield.CardGame.Vision;
using Microsoft.Win32;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame;

public partial class MainWindow : Window
{
    private readonly HttpClient _http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly DispatcherTimer _pulse;
    private readonly Overlay _overlay;
    private readonly TableAudio _audio;
    private ScreenState? _last;
    private bool _seeking;
    private bool _started;
    private string? _video;
    internal Session? Current { get; private set; }
    internal Preferences Config { get; private set; } = Preferences.Read();
    internal Decisions Engine { get; }

    public MainWindow(string[] args)
    {
        ((App)Application.Current).SetLanguage(Config.UseEnglish);
        InitializeComponent();
        LanguageButton.Content = Tr("English", "中文");
        FooterVersion.Text = "AGPLv3    /    " + AboutPanel.VersionText;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        MinWidth = Math.Min(MinWidth, Width);
        MinHeight = Math.Min(MinHeight, Height);
        Engine = new(Path.Combine(AppContext.BaseDirectory, "Models"), _http, KeyStore.Read);
        _overlay = new(this);
        _audio = new(Sounds.Report);
        _pulse = new(TimeSpan.FromMilliseconds(60), DispatcherPriority.Normal, Tick, Dispatcher);
        StateChanged += (_,_) => MaxButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        Loaded += (_,_) =>
        {
            if (_started) return;
            _started = true;
            GameCount.Text = Config.Games.ToString();
            Settings.Load(Config);
            Sounds.Load(Config.Sound);
            _audio.Configure(Config.Sound,Sounds.Pack);
            App.Animate = Config.Motion && SystemParameters.ClientAreaAnimation;
            ReloadTargets();
            ShowState();
            if (args is ["--replay", var path, ..] && File.Exists(path))
            {
                Begin(null, path);
                if (args.Length > 2 && double.TryParse(args[2], out var seconds) && seconds is > 0 and < 86400)
                    Current?.Seek(TimeSpan.FromSeconds(seconds));
            }
            else if (args is ["--connect"] && Targets.SelectedItem is GameWindow { Preferred: true } game) Begin(game, null);
            _pulse.Start();
        };
    }

    private void SwitchLanguage(object sender, RoutedEventArgs e)
    {
        // A language change must not interrupt an active turn or apply unsaved edits.
        var next = Config with { UseEnglish = !Config.UseEnglish };
        try { next.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, Tr("无法写入本地设置文件。", "Could not save local settings."), Title);
            return;
        }
        Config = next;
        RefreshLanguage();
    }

    private void RefreshLanguage()
    {
        ((App)Application.Current).SetLanguage(Config.UseEnglish);
        LanguageButton.Content = Tr("English", "中文");
        Settings.RefreshLanguage();
        Sounds.RefreshLanguage();
        Calibration.RefreshLanguage();
        History.RefreshLanguage();
        About.Feedback.SetResourceReference(TextBlock.TextProperty, "Ui.OptionalSupport");
        TargetChanged(this, null);
        ShowState();
    }

    private void ReloadTargets()
    {
        var previous = Targets.SelectedItem as GameWindow;
        var windows = GameWindow.Enumerate();
        Targets.ItemsSource = windows;
        Targets.SelectedItem = windows.FirstOrDefault(w => w.Handle == previous?.Handle)
            ?? windows.FirstOrDefault(w => w.Preferred);
        TargetChanged(this, null);
    }

    private void TargetChanged(object sender, SelectionChangedEventArgs? e)
    {
        if (!_started) return;
        var target = Targets.SelectedItem as GameWindow;
        ConnectButton.IsEnabled = target != null;
        if (Current != null) return;
        SeriesButton.IsEnabled = target != null;
        SourceTitle.Text = target == null ? Tr("请选择游戏窗口", "Select a window") : target.Preferred ? Tr("已找到 Endfield", "Endfield found") : target.Title;
        SourceDetail.Text = target == null ? Tr("游戏启动后刷新窗口列表，或直接打开录像。", "Refresh after launch.") :
            Tr("连接后切回游戏即可看到悬浮层。支持窗口化和无边框全屏。", "Connect for the overlay.");
    }

    private void RefreshList(object sender, RoutedEventArgs e) => ReloadTargets();
    private void Connect(object sender, RoutedEventArgs e)
    {
        if (Targets.SelectedItem is GameWindow game) Begin(game, null);
    }

    private void Begin(GameWindow? target, string? path)
    {
        _audio.Stop();
        Current?.Dispose();
        _overlay.Hide();
        _last = null;
        _video = path;
        if (!Config.AI.Cloud) _ = Engine.WarmUpAsync();
        Current = new(Engine, Config, target, path) { Speed = 1 << Math.Max(0, Speed.SelectedIndex) };
        ShowState();
        if (target != null) SourceTitle.Text = target.Title;
    }

    private void OpenMovie(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = Tr("打开本地录像", "Open a local replay"), Filter = Tr("视频文件|*.mp4;*.m4v;*.mov;*.mkv;*.wmv;*.avi;*.webm|所有文件|*.*", "Video files|*.mp4;*.m4v;*.mov;*.mkv;*.wmv;*.avi;*.webm|All files|*.*") };
        if (picker.ShowDialog(this) == true) Begin(null, picker.FileName);
    }

    private void Disconnect(object sender, RoutedEventArgs e)
    {
        _audio.Stop();
        Current?.Dispose();
        Current = null;
        _last = null;
        _video = null;
        _overlay.Hide();
        ShowState();
        TargetChanged(this,null);
    }

    private void TabChanged(object sender, RoutedEventArgs e)
    {
        if (!_started || e.OriginalSource is not RadioButton { Tag: string tag }) return;
        int selected = int.Parse(tag);
        if (selected != 4) Sounds.StopPreview();
        for (int i = 0; i < Pages.Children.Count; i++)
            Pages.Children[i].Visibility = selected == i ? Visibility.Visible : Visibility.Collapsed;
        if (selected == 1) History.Refresh(Current,true);
        if (selected == 2) Calibration.Load(Config.Layout);
        ShowState();
    }

    private void ShowHistory(object sender, RoutedEventArgs e) => HistoryTab.IsChecked = true;

    internal string Apply(Preferences next, bool credentialChanged = false, SoundPack? sounds = null)
    {
        var before = Config;
        try { next.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Tr("无法写入本地设置文件。", "Could not save local settings."); }
        Config = next;
        if (sounds != null) _audio.Configure(next.Sound,sounds);
        if (before.AI.Cloud && !next.AI.Cloud && Current != null) _ = Engine.WarmUpAsync();
        App.Animate = Config.Motion && SystemParameters.ClientAreaAnimation;
        if (before.UseScreen != next.UseScreen && Current?.Window is { } target)
            Begin(target,null);
        else if (Current != null)
        {
            if (credentialChanged) Current.AutomaticMode(false);
            Current.SetOptions(next);
        }
        ShowState();
        return Tr("已保存并应用。", "Saved and applied.");
    }

    internal void GoTo(int tab)
    {
        if (Current is { Automatic: true, Paused: false }) Current.Pause(Tr("已打开控制台，自动暂停", "Auto play paused while the console is open"));
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
        new[] { HomeTab,HistoryTab,CalTab,PrefTab,SoundTab,AboutTab }[tab].IsChecked = true;
    }

    private void ToggleSeries(object sender, RoutedEventArgs e)
    {
        if (Current?.Series is { Complete: false })
        {
            Current.AutomaticMode(false);
            ShowState();
            return;
        }
        if (!int.TryParse(GameCount.Text, out int games) || games <= 0)
        {
            GameCount.SelectAll();
            GameCount.Focus();
            MessageBox.Show(this,Tr("请填入要完成的局数，例如 3。", "Enter the number of games to play, for example 3."),Tr("连打局数", "Series length"),MessageBoxButton.OK,MessageBoxImage.Information);
            return;
        }
        if (Current == null && Targets.SelectedItem is GameWindow game) Begin(game,null);
        if (Current is not { IsReplay: false } session || session.Latest?.Ended == true) return;
        if (games != Config.Games) Apply(Config with { Games=games });
        session.AutomaticMode(true,games);
        ShowState();
    }

    internal void ToggleAuto(object? sender, RoutedEventArgs? e)
    {
        if (Current is not { IsReplay: false } session) return;
        session.AutomaticMode(!session.Automatic);
        ShowState();
    }

    internal void TogglePause(object? sender, RoutedEventArgs? e)
    {
        if (Current is not { } session) return;
        if (session.Paused && !session.ArmPending) session.Resume();
        else session.Pause();
        ShowState();
    }

    private void PlayOrPause(object sender, RoutedEventArgs e)
    {
        if (Current is not { IsReplay: true } session) return;
        if (session.Latest?.Ended is true) session.Seek(TimeSpan.Zero);
        else session.Hold(!session.Holding);
        ShowState();
    }

    private void SpeedChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Current != null) Current.Speed = 1 << Math.Max(0, Speed.SelectedIndex);
    }

    private void SeekStart(object sender, MouseButtonEventArgs e) => _seeking = true;
    private void SeekFinish(object sender, MouseButtonEventArgs e)
    {
        _seeking = false;
        Current?.Seek(TimeSpan.FromSeconds(Timeline.Value));
    }
    private void SeekKey(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right or Key.Home or Key.End or Key.Up or Key.Down)
            Current?.Seek(TimeSpan.FromSeconds(Timeline.Value));
    }

    private void ShowSeekTime(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_seeking) Timecode.Text = $"{TimeSpan.FromSeconds(e.NewValue):mm\\:ss} / {TimeSpan.FromSeconds(Timeline.Maximum):mm\\:ss}";
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (!_started || Current is not { } session) return;
        _audio.Update(session,_seeking || Sounds.Previewing);
        session.Preview = WindowState != WindowState.Minimized && (HomeTab.IsChecked == true || CalTab.IsChecked == true);
        var latest = session.Latest;
        if (!ReferenceEquals(_last, latest))
        {
            _last = latest;
            ShowState();
        }
        if (session.Window is { Active: true } && latest is { Geometry.IsValid: true, Ended: false })
            _overlay.Render(session,latest,Config);
        else _overlay.Hide();
    }

    private void TogglePreview(object sender, RoutedEventArgs e) => ShowState();

    private static string SourceName(string source) => source switch
    {
        "窗口采集" => Tr(source, "Window capture"),
        "可见区域" => Tr(source, "Screen capture"),
        _ => source
    };

    private void ShowState()
    {
        SoundStatus.Text = !Config.Sound.Enabled ? Tr("对局声音已关", "Sound off") :
            Current is { IsReplay:true } && !Config.Sound.Replay ? Tr("回放声音已关", "Replay muted") : Tr("对局声音已开", "Sound on");
        var session = Current;
        var shot = session?.Latest;
        var table = shot?.Table;
        bool hasSource = session != null;
        bool replay = session?.IsReplay == true;
        bool paused = session?.Paused == true;
        var m = new TableDisplay(table, Config);
        if (HistoryTab.IsChecked == true) History.Refresh(session);
        if (CalTab.IsChecked == true) Calibration.Offer(shot?.Picture);
        if (shot?.Picture != null || !hasSource || shot?.Ended == true) Picture.Source = shot?.Picture;
        Standby.Visibility = !hasSource ? Visibility.Visible : Visibility.Collapsed;
        Badge.Visibility = hasSource ? Visibility.Visible : Visibility.Collapsed;
        BadgeText.Text = !hasSource ? "" : shot?.Message ?? (shot == null ? Tr("正在连接…", "Connecting…") : $"{SourceName(shot.Source)}   /   {m.Title}   {m.Timer}");
        bool preview = replay && PreviewOverlay.IsChecked == true && shot is { Picture: not null, Table.Frame.Stage: Stage.Playing };
        if (shot?.Picture != null) PreviewFrame.Height = 1600d * shot.Picture.PixelHeight / shot.Picture.PixelWidth;
        OverlayPreview.Visibility = preview ? Visibility.Visible : Visibility.Collapsed;
        if (preview && HomeTab.IsChecked == true)
        {
            var bounds = Overlay.BarBounds(new(0,0,1600,(int)PreviewFrame.Height),Config,false);
            PreviewDisplay.Refresh(m,false,1600);
            PreviewBar.Refresh(m,session!,shot!.Message,false);
            PreviewBar.Width = bounds.Width;
            PreviewBar.Height = bounds.Height;
            Canvas.SetLeft(PreviewBar,bounds.X);
            Canvas.SetTop(PreviewBar,bounds.Y);
            Badge.Visibility = shot.Message == null ? Visibility.Collapsed : Visibility.Visible;
        }
        EngineLabel.Text = m.Engine + (m.Pick is { } pick ? $"  ·  {pick.Elapsed.TotalMilliseconds:F0} ms" : "");
        Plan.Text = shot?.Ended == true && table == null ? Tr("已中断", "Interrupted") : paused ? Tr("已暂停", "Paused") : m.Proposal;
        Plan.Foreground = (Brush)FindResource(m.Pick != null ? "Accent" : "Panel");
        Explanation.Text = shot?.Message != null && table == null ? shot.Message : m.Why;
        foreach (var (seat,side,count) in new[] { (Seat.Self,SelfSide,SelfCount), (Seat.Left,LeftSide,LeftCount), (Seat.Right,RightSide,RightCount) })
        {
            side.Text = m.Role(seat);
            count.Text = m.Count(seat);
        }
        Hand.Text = m.Hand;
        Bottom.Text = m.Bottom;
        TargetPlay.Text = m.Target;
        DisconnectButton.IsEnabled = hasSource;
        ConnectButton.Content = session?.Window == null ? Tr("连接游戏", "Connect") : Tr("重新连接", "Reconnect");
        var series = session?.Series;
        bool running = series is { Complete: false };
        GameCount.IsEnabled = !running;
        SeriesButton.Content = running ? Tr("停止连打", "Stop series") : Tr("开始连打", "Start series");
        SeriesButton.IsEnabled = !replay && shot?.Ended != true && (hasSource || Targets.SelectedItem != null);
        AutoButton.IsEnabled = hasSource && !replay && shot?.Ended != true;
        AutoButton.Content = session?.Automatic == true ? Tr("切回仅提示", "Hints only") : Tr("开启本局自动", "Auto play");
        PauseButton.IsEnabled = hasSource && shot?.Ended != true;
        PauseButton.Content = paused && session?.ArmPending != true ? Tr("恢复助手", "Resume") : Tr("暂停助手", "Pause");
        ModeInfo.Text = replay ? Tr("录像只读，暂停助手会停止决策，录像仍可播放。", "Replay is read-only. Pausing the assistant keeps the video playing.") :
            session?.ArmPending == true ? (running ? (English ? $"Return to start auto play and matchmaking ({series!.Label})." : $"切回游戏后{series!.Label}，自动匹配、叫抢和出牌。") : Tr("切回游戏后自动叫抢和出牌。", "Return to the game for automatic bidding and play.")) :
            series?.Complete == true ? (English ? $"Finished all {series.Total} games." : $"已完成 {series.Total} 局，连打已停止。") :
            paused ? table?.Alert ?? Tr("已暂停，可以接管。", "Paused. Take over when ready.") :
            running ? (English ? $"{series!.Finished} / {series.Total} complete. The next game starts automatically." : $"已完成 {series!.Finished} / {series.Total} 局，结算后自动续局。") :
            session?.Automatic == true ? Tr("本局自动叫抢和出牌，暂停可随时接管。", "Auto play bids and plays for you. Pause to take over.") :
            Tr("本局自动含叫抢。连打还会自动匹配和续局。", "Auto play includes bidding. Series also starts the next game.");
        SourceControls.Visibility = replay ? Visibility.Collapsed : Visibility.Visible;
        ReplayControls.Visibility = !replay ? Visibility.Collapsed : Visibility.Visible;
        if (replay)
        {
            PlayPause.Content = shot?.Ended == true ? Tr("重播", "Replay") : session!.Holding ? Tr("播放", "Play") : Tr("暂停", "Pause");
            if (shot != null && !_seeking)
            {
                Timeline.Maximum = Math.Max(.01, shot.Duration.TotalSeconds);
                Timeline.Value = shot.At.TotalSeconds;
                Timecode.Text = $"{shot.At:mm\\:ss} / {shot.Duration:mm\\:ss}";
            }
        }
        else if (hasSource)
        {
            if (series != null)
                SourceDetail.Text = English
                    ? $"{series.Finished} / {series.Total} complete  ·  {(series.Complete ? "Stopped" : "Includes this game")}"
                    : $"已完成 {series.Finished} / {series.Total} 局　·　{(series.Complete ? "已停止" : "含当前局")}";
            else if (shot is { Message: null, Geometry: { IsValid: true } g })
                SourceDetail.Text = $"{g.Client.Width} × {g.Client.Height}  /  {g.Dpi} DPI   ·   {SourceName(shot.Source)}"
                    + Tr("　切回游戏显示悬浮层", "   Return to the game for the overlay");
            else SourceDetail.Text = shot?.Message ?? Tr("等待窗口画面", "Waiting for game video");
        }
        var error = table?.Alert ?? shot?.Message;
        var source = replay ? Path.GetFileName(_video) : session?.Window?.Title;
        Status.Text = (hasSource ? $"{source}　/　{(error ?? m.Title)}" : Tr("尚未连接", "Disconnected")) +
            (GameWindow.AssistantElevated == true ? Tr("　·　管理员", "  ·  Administrator") : Tr("　·　普通权限", "  ·  Standard user"));
        Signal.Fill = (Brush)FindResource(error != null ? "Alert" : hasSource ? "Ink" : "Faint");
    }

    private void CloseApp(object sender, RoutedEventArgs e) => Close();
    private void MinimizeApp(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeApp(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Normal ? WindowState.Maximized : WindowState.Normal;

    protected override void OnClosing(CancelEventArgs e)
    {
        _pulse.Stop();
        Sounds.Shutdown();
        _audio.Dispose();
        Current?.Dispose();
        _overlay.Dispose();
        _http.Dispose();
        Engine.Dispose();
        base.OnClosing(e);
    }
}
