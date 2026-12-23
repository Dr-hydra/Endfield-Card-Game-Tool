// SPDX-License-Identifier: AGPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Endfield.CardGame.Vision;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame;

public partial class CalibrationPanel : UserControl
{
    private Layout _layout = new();
    private Point? _anchor;
    private readonly Area[] _areas = Layout.Zones.Keys.ToArray();
    private Area Current => _areas[Math.Max(0, AreaList.SelectedIndex)];
    private MainWindow Host => (MainWindow)Window.GetWindow(this);

    public CalibrationPanel()
    {
        InitializeComponent();
        RefreshLanguage();
    }

    internal void RefreshLanguage()
    {
        Feedback.SetResourceReference(TextBlock.TextProperty, "Ui.CalibrationHint");
        int selected = Math.Max(0, AreaList.SelectedIndex);
        AreaList.ItemsSource = _areas.Select(area => English ? area switch
        {
            Area.Frame => "Full table",
            Area.Bottom => "Three bonus cards at the top",
            Area.LeftInfo => "Left role and card count",
            Area.RightInfo => "Right role and card count",
            Area.SelfInfo => "Your role and card count",
            Area.Left => "Left play and timer",
            Area.Right => "Right play and timer",
            Area.Self => "Your play and timer",
            Area.Hand => "Your hand",
            Area.Pass => "Pass button (bottom left)",
            Area.Play => "Play button (bottom right)",
            _ => Layout.Zones[area].Name
        } : Layout.Zones[area].Name).ToArray();
        AreaList.SelectedIndex = selected;
    }

    internal void Load(Layout layout)
    {
        _layout = layout with { Overrides = new(layout.Overrides) };
        UpdateFrame(Host.Current?.Latest?.Picture);
    }

    internal void Offer(BitmapSource? picture)
    {
        if (SourcePicture.Source == null && picture != null) UpdateFrame(picture);
    }

    private void Capture(object sender, RoutedEventArgs e) => UpdateFrame(Host.Current?.Latest?.Picture);
    private void UpdateFrame(BitmapSource? picture)
    {
        SourcePicture.Source = picture;
        Stage.Visibility = picture == null ? Visibility.Collapsed : Visibility.Visible;
        Empty.Visibility = picture == null ? Visibility.Visible : Visibility.Collapsed;
        if (picture != null) Stage.Height = Stage.Width * picture.PixelHeight / picture.PixelWidth;
        Paint();
    }

    private void Paint(Region? draft = null)
    {
        Boxes.Children.Clear();
        void Add(Area key, Region box)
        {
            bool active = key == Current;
            var shape = new Rectangle
            {
                Width = box.Width * Stage.Width, Height = box.Height * Stage.Height, IsHitTestVisible = false,
                Stroke = active ? (Brush)FindResource("Accent") : Brushes.White, StrokeThickness = active ? 3 : 1.25,
                Fill = active ? new SolidColorBrush(Color.FromArgb(38,255,242,0)) : null,
                Opacity = active ? 1 : .75
            };
            Canvas.SetLeft(shape,box.X * Stage.Width);
            Canvas.SetTop(shape,box.Y * Stage.Height);
            Boxes.Children.Add(shape);
        }
        if (AllAreas.IsChecked == true)
            foreach (var key in _areas) if (key != Current) Add(key, _layout.Get(key));
        var r = draft ?? _layout.Get(Current);
        Add(Current,r);
        Coords.Text = $"{r.X:P1}    {r.Y:P1}    /    {r.Width:P1}    {r.Height:P1}".Replace(" %","%");
    }

    private void SelectArea(object sender, RoutedEventArgs e) => Paint();
    private void ResetArea(object sender, RoutedEventArgs e) { _layout.Overrides.Remove(Current); Paint(); }
    private void ResetAll(object sender, RoutedEventArgs e) { _layout = new(); Paint(); }
    private void Save(object sender, RoutedEventArgs e)
    {
        Feedback.Text = Host.Apply(Host.Config with { Layout = _layout with { Overrides = new(_layout.Overrides) } });
    }

    private void StartDraw(object sender, MouseButtonEventArgs e)
    {
        _anchor = e.GetPosition(Boxes);
        Boxes.CaptureMouse();
    }

    private Region Draft(Point from, Point to)
    {
        var x = Math.Clamp(to.X,0,Stage.Width);
        var y = Math.Clamp(to.Y,0,Stage.Height);
        return new(Math.Min(from.X,x)/Stage.Width, Math.Min(from.Y,y)/Stage.Height,
            Math.Abs(from.X-x)/Stage.Width, Math.Abs(from.Y-y)/Stage.Height);
    }

    private void Draw(object sender, MouseEventArgs e)
    {
        if (_anchor.HasValue && Boxes.IsMouseCaptured) Paint(Draft(_anchor.Value, e.GetPosition(Boxes)));
    }

    private void FinishDraw(object sender, MouseButtonEventArgs e)
    {
        if (_anchor is not { } start) return;
        _anchor = null;
        Boxes.ReleaseMouseCapture();
        var box = Draft(start, e.GetPosition(Boxes));
        if (box.Valid && box.Width * Stage.Width > 3 && box.Height * Stage.Height > 3)
        {
            _layout.Overrides[Current] = box;
            Feedback.Text = Tr("已调整，保存后对新画面生效。", "Region updated. Save to apply to new frames.");
        }
        Paint();
    }
}
