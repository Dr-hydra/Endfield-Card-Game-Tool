// SPDX-License-Identifier: AGPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using Endfield.CardGame.Cloud;
using Endfield.CardGame.Core;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame;

public partial class HistoryPanel : UserControl
{
    private Session? _session;
    private Position? _position;
    private bool _editing, _outside;

    public HistoryPanel() => InitializeComponent();

    internal void Refresh(Session? session, bool force = false)
    {
        if (_session != session)
        {
            _editing = false;
            _session = session;
            force = true;
        }
        var state = session?.Latest?.Table;
        var p = state?.Position;
        if (_editing || !force && p?.Version == _position?.Version && _outside == state?.Outside) return;
        _position = p;
        _outside = state?.Outside == true;
        RefreshLanguage();
    }

    internal void RefreshLanguage()
    {
        var p = _position;
        Rows.ItemsSource = p?.History.Reverse().Select(t => new
        {
            t.Number, Player = t.Seat.Label(), Move = t.Cards.Display(), t.Remaining,
            Timestamp = t.Time == TimeSpan.Zero ? "—" : t.Time.ToString(@"mm\:ss\.f"),
            Source = t.Source switch { Evidence.Manual => Tr("更正", "Edited"), Evidence.Rotation => Tr("轮转", "Turn"), Evidence.HandDelta => Tr("手牌差", "Hand"), _ => Tr("画面", "Screen") }
        }).ToList();
        EmptyList.Visibility = p?.History.Length > 0 ? Visibility.Hidden : Visibility.Visible;
        Outcome.Text = p switch
        {
            { Won: true } => Tr("本方胜利", "Victory"), { Won: false } => Tr("本方落败", "Defeat"), null => "",
            _ when _outside => Tr("未完成", "Unfinished"), { Full: false } => Tr("历史不完整", "Partial history"), _ => Tr("对局中", "In play")
        };
        Summary.Text = p == null ? Tr("等待正式开局", "Waiting for the game to start") :
            (English ? $"{p.History.Length} moves  ·  Warlord {p.Landlord.Label()}  ·  Bonus {p.Start.Bottom.Display()}" : $"共 {p.History.Length} 次行动　·　军阀 {p.Landlord.Label()}　·　底牌 {p.Start.Bottom.Display()}");
        if (_editing)
        {
            SetEditing(true);
            return;
        }
        Lord.SelectedIndex = (int)(p?.Landlord ?? Seat.Self);
        Initial.Text = p?.Start.Hand.Display() ?? "";
        Bottom.Text = p?.Start.Bottom.Display() ?? "";
        Events.Text = string.Join(Environment.NewLine, (p?.History ?? []).Select(t => $"{t.Seat.Label()}  {t.Cards.Display()}"));
        Events.ScrollToEnd();
        SetEditing(false);
    }

    private void SetEditing(bool enabled)
    {
        _editing = enabled;
        Initial.IsReadOnly = Bottom.IsReadOnly = Events.IsReadOnly = !enabled;
        Lord.IsEnabled = enabled;
        EditButton.IsEnabled = _session != null;
        ResetButton.IsEnabled = !enabled && _session != null;
        UndoButton.IsEnabled = !enabled && _session?.PriorCorrection != null;
        CancelButton.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        EditButton.Content = enabled ? Tr("核对并应用", "Apply edits") : Tr("开始更正", "Edit history");
        Feedback.Foreground = (System.Windows.Media.Brush)FindResource("Muted");
        Feedback.Text = enabled ? Tr("按本人 → 左侧 → 右侧轮转。点数用空格分开，过牌可写「过」。", "You → Left → Right. Separate ranks with spaces. Use SJ and BJ for jokers, Pass to skip.") :
            _position is { Full: false } ? Tr("中途加入。请补齐开局手牌和此前行动，再应用更正。", "Joined mid-game. Add your starting hand and earlier moves first.") :
            Tr("更正期间暂停自动操作。应用后会从开局重新核对每一手。", "Auto play pauses while you edit. Applying checks every move from the start.");
    }

    private void Edit(object sender, RoutedEventArgs args)
    {
        if (_session == null) return;
        if (!_editing)
        {
            _session.Pause(Tr("更正记录中", "Editing history"));
            if (_session.IsReplay) _session.Hold(true);
            SetEditing(true);
            return;
        }
        try
        {
            var seat = (Seat)Lord.SelectedIndex;
            var start = DealStart.New(seat, Cards.Parse(Initial.Text), Cards.Parse(Bottom.Text));
            var review = new Deal(start);
            foreach (var line in Events.Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var text = line;
                if (Seats.ReadPrefix(ref text) is { } name && name != seat)
                    throw new FormatException(English
                        ? $"Move {review.Current.History.Length + 1} belongs to {seat.Label()}."
                        : $"第 {review.Current.History.Length + 1} 手应由{seat.Label()}行动。");
                if (text.Length == 0) throw new FormatException(Tr("请填点数或「过」。", "Enter ranks or Pass."));
                var move = Cards.Parse(text);
                var old = _position?.History.ElementAtOrDefault(review.Current.History.Length);
                bool same = old != null && old.Seat == seat && old.Cards == move;
                try { review.Commit(seat, move, old?.Time ?? TimeSpan.Zero, same ? old!.Source : Evidence.Manual, same ? old!.Frame : 0); }
                catch (InvalidOperationException ex) { throw new FormatException(English ? $"Move {review.Current.History.Length + 1} — {ex.Message}." : $"第 {review.Current.History.Length + 1} 手，{ex.Message}。"); }
                seat = seat.Next();
            }
            _session.Edit(_position?.Version, start, review.Current.History);
            Finish(Tr("已应用，返回对局可恢复助手。", "Changes applied. Return to the game to resume."));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException) { Error(ex.Message); }
    }

    private void Undo(object sender, RoutedEventArgs args)
    {
        if (_session?.PriorCorrection is not { } previous) return;
        try
        {
            _session.Edit(_position?.Version, previous.Start, previous.History);
            Finish(Tr("已恢复更正前的牌局，助手暂停中。", "History restored. The assistant is paused."));
        }
        catch (InvalidOperationException ex) { Error(ex.Message); }
    }

    private void Finish(string text)
    {
        _editing = false;
        Refresh(_session, true);
        Feedback.Text = text;
    }

    private void Error(string text)
    {
        Feedback.Foreground = (System.Windows.Media.Brush)FindResource("Alert");
        Feedback.Text = text;
    }

    private void Cancel(object sender, RoutedEventArgs args) => Finish(Tr("已取消编辑。可返回对局恢复助手。", "Edit canceled. Return to the game to resume."));

    private void Clear(object sender, RoutedEventArgs args)
    {
        _session?.Reset();
        Finish(Tr("正在从新画面重新识别，已切换到仅提示。", "Reading the table again in hints mode."));
    }
}
