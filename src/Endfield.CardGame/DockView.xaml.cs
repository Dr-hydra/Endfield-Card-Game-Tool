// SPDX-License-Identifier: AGPL-3.0-only
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Endfield.CardGame.Core;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame;

public partial class DockView : System.Windows.Controls.UserControl
{
    private readonly MainWindow? _host;
    private readonly Overlay? _parent;
    private Point? _anchor;
    private bool _paused;

    public DockView() => InitializeComponent();

    internal DockView(MainWindow host, Overlay parent) : this()
    {
        _host = host;
        _parent = parent;
    }
    internal bool Folded { get; private set; }

    internal void Refresh(TableDisplay m, Session session, string? alert, bool compact)
    {
        bool paused = session.Paused;
        Opacity = m.Options.Opacity;
        Highlight.Visibility = Hint.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        Recommendation.Text = m.Pick != null ? m.Proposal : paused ? Tr("暂停", "Pause") :
            m.Frame?.Clock is { } actor ? actor.Label() : m.Frame?.Stage == Stage.Result ? Tr("结算", "Results") : Tr("等待", "Waiting");
        string engine = m.Options.AI.Cloud ? "C L O U D" : "L O C A L";
        Source.Text = $"{engine}    /    " + (paused ? Tr("手动接管", "Manual") :
            m.Pick?.Move.Name ?? (m.Frame?.Seconds is { } t ? $"{t} s" : m.Mode));
        var why = alert ?? m.State?.Alert ?? (m.State?.Series?.Complete == true && m.Frame?.Stage == Stage.Result ?
            m.State.Series.Label : m.Pick != null && m.Playing != null ? m.Pick.Explanation(m.Playing) :
            m.Playing?.Leader != null ? (English ? $"To beat   {m.Target}" : $"待压   {m.Target}") : m.Title);
        Reason.Text = why;
        Hint.ToolTip = why;
        Mode.Content = session.Automatic ? session.Series?.Label ?? Tr("本局自动", "Auto") : Tr("仅提示", "Hints");
        Mode.FontSize = Mode.Content.ToString()!.Length > 8 ? 11 : 15;
        Mode.ToolTip = session.Series is { Complete:false } ? Tr("停止连打并切回仅提示", "Stop the series and return to hints") : Tr("切换仅提示或本局自动", "Switch between hints and auto play for this game");
        Mode.Background = session.Automatic ? (Brush)FindResource("Accent") : Brushes.DimGray;
        Mode.Foreground = session.Automatic ? (Brush)FindResource("Ink") : Brushes.White;
        PauseText.Text = paused ? Tr("恢复", "Resume") : Tr("暂停", "Pause");
        if (_paused != paused)
        {
            _paused = paused;
            PauseSymbol.Data = Geometry.Parse(paused ? "M0,0 L13,8 0,16Z" : "M0,0 H5 V15 H0 Z M9,0 H14 V15 H9 Z");
        }
    }

    private void TogglePause(object sender, RoutedEventArgs e) => _host?.TogglePause(sender,e);
    private void ToggleAuto(object sender, RoutedEventArgs e) => _host?.ToggleAuto(sender,e);
    private void OpenPanel(object sender, RoutedEventArgs e) => _host?.GoTo(0);
    private void ToggleFold(object sender, RoutedEventArgs e)
    {
        Folded = !Folded;
        Fold.Content = Folded ? "\uE76C" : "\uE76B";
    }
    private void StartMove(object sender, MouseButtonEventArgs e)
    {
        if (_host?.Current is { Automatic: true }) _host?.Current.Pause(Tr("正在移动操作条，自动暂停", "Paused while moving the toolbar"));
        _anchor = PointToScreen(e.GetPosition(this));
        ((UIElement)sender).CaptureMouse();
    }
    private void MoveBar(object sender, MouseEventArgs e)
    {
        if (_anchor is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
        Point current = PointToScreen(e.GetPosition(this));
        _parent?.Move(current - start);
        _anchor = current;
    }
    private void EndMove(object sender, MouseButtonEventArgs e) => ((UIElement)sender).ReleaseMouseCapture();
    private void LostGrip(object sender, MouseEventArgs e)
    {
        if (_anchor.HasValue) _parent?.CommitMove();
        _anchor = null;
    }
}
