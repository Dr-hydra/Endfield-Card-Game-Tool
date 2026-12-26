// SPDX-License-Identifier: AGPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Endfield.CardGame.Cloud;
using Endfield.CardGame.Core;
using NAudio.CoreAudioApi;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame;

public partial class SettingsPanel : UserControl
{
    private MainWindow Host => (MainWindow)Window.GetWindow(this);
    private bool _resetBar;
    private CancellationTokenSource? _test;

    public SettingsPanel() => InitializeComponent();

    internal void Load(Preferences p)
    {
        var ai = p.AI;
        Source.SelectedIndex = ai.Cloud ? 1 : 0;
        Endpoint.Text = ai.Remote.Endpoint;
        Model.Text = ai.Remote.Model;
        Protocol.SelectedIndex = (int)ai.Remote.Protocol;
        Timeout.Text = ai.Remote.TimeoutMs.ToString();
        Reserve.Text = ai.ReserveSeconds.ToString("0.##");
        DelayMin.Text = ai.MinDelayMs.ToString();
        DelayMax.Text = ai.MaxDelayMs.ToString();
        Greet.IsChecked = p.Emotes.Greet;
        Urge.IsChecked = p.Emotes.Urge;
        React.IsChecked = p.Emotes.React;
        WaitTime.Value = p.Emotes.WaitSeconds;
        ReactionRate.Value = p.Emotes.ReactionPercent;
        Interval.Value = p.Emotes.IntervalSeconds;
        Secret.Password = KeyStore.Read(ai.Remote) ?? "";
        OpacityLevel.Value = p.Opacity;
        Theme.SelectedIndex = p.Dark ? 0 : 1;
        Top.IsChecked = p.Topmost;
        Motion.IsChecked = p.Motion;
        Compact.IsChecked = p.Compact;
        Unplayed.IsChecked = p.ShowUnplayed;
        Screen.IsChecked = p.UseScreen;
        RecordOverlay.IsChecked = p.RecordOverlay;
        Logs.IsChecked = p.LogEnabled;
        _resetBar = false;
    }

    private void Reload(object sender, RoutedEventArgs e)
    {
        Load(Host.Config);
        Feedback.Text = Tr("已还原为当前设置。", "Saved settings restored.");
    }

    private void SourceChanged(object sender, SelectionChangedEventArgs e) => UpdateSource();

    private void MuteGame(object sender, RoutedEventArgs e) => SetGameMute(true);
    private void UnmuteGame(object sender, RoutedEventArgs e) => SetGameMute(false);

    private void SetGameMute(bool muted)
    {
        var ids = new HashSet<uint>();
        foreach (var game in Process.GetProcessesByName("Endfield"))
        {
            using (game) ids.Add((uint)game.Id);
        }
        if (ids.Count == 0)
        {
            Feedback.Text = Tr("未找到正在运行的 Endfield 游戏。", "Endfield is not running.");
            return;
        }

        int changed = 0;
        bool failed = false;
        try
        {
            using var devices = new MMDeviceEnumerator();
            foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                {
                    try
                    {
                        var sessions = device.AudioSessionManager.Sessions;
                        for (int i = 0; i < sessions.Count; i++)
                        {
                            using var session = sessions[i];
                            if (!ids.Contains(session.GetProcessID)) continue;
                            session.SimpleAudioVolume.Mute = muted;
                            changed++;
                        }
                    }
                    catch (COMException) { failed = true; }
                }
            }
        }
        catch (COMException) { failed = true; }

        Feedback.Text = failed ? Tr("部分游戏音频会话无法访问，请重试。", "Some audio sessions could not be accessed. Try again.") :
            changed == 0 ? Tr("未找到游戏音频会话，请先让游戏播放声音。", "No game audio session found. Play sound in the game first.") :
            muted ? Tr("已静音游戏。", "Game muted.") : Tr("已解除游戏静音。", "Game unmuted.");
    }

    internal void RefreshLanguage()
    {
        UpdateSource();
        TestButton.Content = _test == null ? Tr("测试云端接口", "Test API") : Tr("取消测试", "Cancel test");
        Feedback.SetResourceReference(TextBlock.TextProperty, "Ui.SettingsHint");
    }

    private void UpdateSource()
    {
        bool cloud = Source.SelectedIndex == 1;
        SourceHelp.Text = cloud ? Tr("仅发送本人手牌、公开牌局和合法动作。超时或响应无效时暂停，交由你接管。", "Only your hand, public game data and legal moves are sent. A timeout or invalid reply pauses play for you to take over.") :
            Tr("离线运行，使用安装包内的模型。", "Uses the bundled model offline.");
        RemotePanel.Visibility = TestRow.Visibility = cloud ? Visibility.Visible : Visibility.Collapsed;
        Timeout.IsEnabled = cloud;
    }

    private void AddressChanged(object sender, TextChangedEventArgs e)
    {
        _test?.Cancel();
        Secret.Password = KeyStore.Read(new CloudOptions(Endpoint.Text, "", CloudProtocol.Responses)) ?? "";
    }

    private void ResetBar(object sender, RoutedEventArgs e)
    {
        _resetBar = true;
        Feedback.Text = Tr("保存后操作条会返回手牌下方。", "Save to move the toolbar back below your hand.");
    }

    private void ClearKey(object sender, RoutedEventArgs e)
    {
        Secret.Clear();
        Feedback.Text = Tr("保存后将删除此地址对应的密钥。", "Save to remove the key for this endpoint.");
    }

    private DecisionOptions ReadAI()
    {
        bool cloud = Source.SelectedIndex == 1;
        if (!double.TryParse(Reserve.Text, out var seconds) || !double.IsFinite(seconds) || seconds < 0)
            throw new FormatException(Tr("安全余量应为非负秒数。", "Enter a nonnegative time buffer in seconds."));
        if (!int.TryParse(DelayMin.Text,out var min) || !int.TryParse(DelayMax.Text,out var max) || min < 0 || max < min)
            throw new FormatException(Tr("延迟范围请填非负整数毫秒，下限不能大于上限。", "Enter whole milliseconds from 0 up. The minimum cannot exceed the maximum."));
        var settings = Host.Config.AI with { Cloud = cloud, ReserveSeconds = seconds, MinDelayMs = min, MaxDelayMs = max };
        if (!cloud) return settings;
        if (!int.TryParse(Timeout.Text, out var timeout) || timeout <= 0)
            throw new FormatException(Tr("云端超时应为正整数毫秒。", "Enter a positive whole number of milliseconds for the timeout."));
        if (!Uri.TryCreate(Endpoint.Text.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw new FormatException(Tr("请填写 HTTP 或 HTTPS 服务地址，勿在地址内放入凭据或查询参数。", "Enter an HTTP or HTTPS endpoint without credentials or query parameters."));
        if (Model.Text.Trim().Length == 0) throw new FormatException(Tr("请填写模型名称。", "Enter a model name."));
        return settings with { Remote = new(Endpoint.Text.Trim(), Model.Text.Trim(), (CloudProtocol)Protocol.SelectedIndex, timeout) };
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        try
        {
            var p = Host.Config;
            var ai = ReadAI();
            bool keyChanged = ai.Cloud && Secret.Password != (KeyStore.Read(ai.Remote) ?? "");
            if (keyChanged) KeyStore.Store(ai.Remote, Secret.Password);
            var next = p with
            {
                AI = ai, Dark = Theme.SelectedIndex == 0, Opacity = OpacityLevel.Value,
                Topmost = Top.IsChecked == true, Compact = Compact.IsChecked == true, Motion = Motion.IsChecked == true,
                ShowUnplayed = Unplayed.IsChecked == true, UseScreen = Screen.IsChecked == true, LogEnabled = Logs.IsChecked == true,
                RecordOverlay = RecordOverlay.IsChecked == true,
                Emotes = new(Greet.IsChecked == true, Urge.IsChecked == true, React.IsChecked == true,
                    (int)WaitTime.Value, (int)ReactionRate.Value, (int)Interval.Value),
                BarX = _resetBar ? .5 : p.BarX, BarY = _resetBar ? .913 : p.BarY
            };
            Feedback.Text = Host.Apply(next, keyChanged);
            _resetBar = false;
        }
        catch (Exception ex) when (ex is FormatException or IOException) { Feedback.Text = ex.Message; }
    }

    private async void Test(object sender, RoutedEventArgs e)
    {
        if (_test != null) { _test.Cancel(); return; }
        using var cancel = new CancellationTokenSource();
        try
        {
            var remote = ReadAI().Remote;
            _test = cancel;
            TestButton.Content = Tr("取消测试", "Cancel test");
            Feedback.Text = Tr("正在验证严格结构化输出…", "Checking structured output…");
            var start = Stopwatch.GetTimestamp();
            await Host.Engine.TestAsync(remote, Secret.Password, cancel.Token);
            Feedback.Text = English ? $"Valid move ID received in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms." : $"接口返回了合法的动作编号，完整响应耗时 {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} 毫秒。";
        }
        catch (HttpRequestException ex) { Feedback.Text = ex.StatusCode is { } code ? (English ? $"Service returned HTTP {(int)code}. Check the key or model." : $"服务返回 HTTP {(int)code}，请检查密钥或模型。") : Tr("无法连接服务，请检查网络和地址。", "Cannot connect. Check your network and endpoint."); }
        catch (OperationCanceledException) { Feedback.Text = Tr("测试已取消。", "Test canceled."); }
        catch (Exception ex)
        {
            Feedback.Text = ex is InvalidDataException or TimeoutException or FormatException or InvalidOperationException
                ? ex.Message : Tr("测试未完成，请检查接口兼容性。", "Test failed. Check API compatibility.");
        }
        finally { _test = null; TestButton.Content = Tr("测试云端接口", "Test API"); }
    }
}
