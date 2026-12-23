// SPDX-License-Identifier: AGPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Endfield.CardGame.Core;
using Endfield.CardGame.Cloud;
using Endfield.CardGame.Vision;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame;

public partial class HudView : System.Windows.Controls.UserControl
{
    private bool? _dark;
    private VersionKey? _displayed;
    private bool _unplayed, _english;
    private readonly List<Path> _arrows = [];

    public HudView() => InitializeComponent();

    internal void Refresh(TableDisplay m, bool folded, double physicalWidth)
    {
        if (m.Options.Dark != _dark)
        {
            _dark = m.Options.Dark;
            var colors = _dark == true ? new[] { "#F21A1B1E","#FAFAF8","#C1C2C6","#48FFFFFF" } :
                ["#F5F6F5EF","#16171A","#55565B","#40000000"];
            foreach (var (name,color) in new[] { "Surface","Text","Subtle","Rule" }.Zip(colors))
                Resources[name] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        }
        Opacity = m.Options.Opacity;
        var p = m.Playing;
        var stage = m.Frame?.Stage;
        TopBar.Visibility = stage is Stage.Lobby or Stage.Result ? Visibility.Collapsed : Visibility.Visible;
        TopMode.Text = m.State?.Paused == true ? Tr("已暂停", "Paused") : m.Mode;
        TopState.Text = m.Engine + "   /   " + m.Title;
        TopTimer.Text = m.Timer;
        Layout layout = m.Options.Layout;
        var frame = layout.Get(Area.Frame);
        Canvas.SetLeft(TopBar, (frame.X + .105 * frame.Width)*1600);
        Canvas.SetTop(TopBar, (frame.Y + .02 * frame.Height)*900);
        bool show = p != null && !folded && !m.Options.Compact && stage == Stage.Playing;
        bool left = show && physicalWidth >= 1150 && p!.History.Length > 0;
        bool details = physicalWidth >= 1050;
        Place(LeftPanel,layout, true, left,202);
        Place(RightPanel,layout,false,show,details ? 202 : 70);
        Ranks.Visibility = details ? Visibility.Visible : Visibility.Collapsed;
        if (p?.Version != _displayed || m.Options.ShowUnplayed != _unplayed || _english != English)
        {
            _english = English;
            _displayed = p?.Version;
            _unplayed = m.Options.ShowUnplayed;
            CountsTitle.Text = _unplayed ? Tr("全场未出", "Unplayed") : Tr("两家余牌", "Other hands");
            Total.Text = m.Total ?? "—";
            LeftStatus.Text = p == null ? "" : !p.Full ? Tr("记录不全", "Incomplete") : (English ? $"Warlord · {p.Landlord.Label()}" : $"军阀 · {p.Landlord.Label()}");
            History.ItemsSource = p?.History.Reverse().Take(4).Select(t => new
            {
                t.Number, Player = t.Seat.Label(), Passed = t.Cards.Empty, Move = t.Cards.Display(t.Cards.Count < 5 ? "  " : "")
            }).ToList();
            var counts = _unplayed ? p?.Unplayed : p?.Outside;
            Ranks.ItemsSource = Enumerable.Range(0,15).Reverse().Select(r => new
            {
                Rank = Cards.Label(r), Count = counts?[r].ToString() ?? "?", Opacity = counts?[r] == 0 ? .42 : 1d
            }).ToArray();
        }
        int visible = 0;
        if (m.Pick is { Move.Cards.Empty: false } pick && m.Frame is { } o && pick.Move.Cards.Contains(o.Selected))
        {
            var slots = TurnExecution.Map(pick.Move.Cards - o.Selected,o.Slots).Concat(o.Slots.Where(s => s.Raised)).ToArray();
            if (slots.Length == pick.Move.Cards.Count)
                foreach (var slot in slots)
                {
                    if (visible == _arrows.Count)
                    {
                        var marker = new Path
                        {
                            Data = Geometry.Parse("M0,0 H29 V9 L14.5,20 0,9 Z"),
                            Fill = (Brush)FindResource("Accent"), Stroke = (Brush)FindResource("Ink"), StrokeThickness = 2
                        };
                        Marks.Children.Add(marker);
                        _arrows.Add(marker);
                    }
                    var arrow = _arrows[visible++];
                    arrow.Visibility = Visibility.Visible;
                    Canvas.SetLeft(arrow,slot.Center.X * 1600 - 14.5);
                    Canvas.SetTop(arrow,slot.Center.Y * 900 - 26);
                }
        }
        for (int i=visible;i<_arrows.Count;i++) _arrows[i].Visibility = Visibility.Collapsed;
    }

    private static void Place(Border panel, Layout layout, bool left, bool visible, double height)
    {
        var frame = layout.Get(Area.Frame);
        var info = layout.Get(left ? Area.LeftInfo : Area.RightInfo);
        var button = layout.Get(left ? Area.Pass : Area.Play);
        var hand = layout.Get(Area.Hand);
        double low = (info.Y + info.Height)*900 + 13, high = button.Y*900 - 10;
        double width = left ? (hand.X-frame.X)*1600 : (frame.X + frame.Width - hand.X - hand.Width)*1600;
        double scale = Math.Min(1, Math.Min((high-low)/height, (width-32)/244));
        panel.Visibility = visible && scale > .6 ? Visibility.Visible : Visibility.Collapsed;
        if (panel.Visibility != Visibility.Visible) return;
        panel.Height = height;
        if (panel.RenderTransform is not ScaleTransform prior || Math.Abs(prior.ScaleX - scale) > .001)
            panel.RenderTransform = new ScaleTransform(scale, scale);
        Canvas.SetLeft(panel,left ? frame.X*1600 + 22 : (frame.X + frame.Width)*1600 - 22 - 244*scale);
        Canvas.SetTop(panel,(low + high - height*scale)/2);
    }
}
