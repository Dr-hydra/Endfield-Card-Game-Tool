// SPDX-License-Identifier: AGPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Endfield.CardGame;

public partial class App : Application
{
    public static bool Animate { get; set; } = SystemParameters.ClientAreaAnimation;

    private ResourceDictionary? _language;

    internal void SetLanguage(bool english)
    {
        var language = new ResourceDictionary
        {
            Source = new Uri($"/Endfield.CardGame;component/Languages/{(english ? "en" : "zh")}.xaml", UriKind.Relative)
        };
        UiText.English = english;
        var dictionaries = Resources.MergedDictionaries;
        if (_language == null) dictionaries.Add(language);
        else dictionaries[dictionaries.IndexOf(_language)] = language;
        _language = language;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        MainWindow = new MainWindow(e.Args);
        MainWindow.Show();
    }
}

public sealed class CutBorder : Border
{
    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        var (w, h) = (ActualWidth, ActualHeight);
        var cut = Math.Min(9, Math.Min(w, h) / 4);
        var clip = new StreamGeometry();
        using (var pen = clip.Open())
        {
            pen.BeginFigure(new Point(), true, true);
            pen.PolyLineTo([new(w,0), new(w,h-cut), new(w-cut,h), new(0,h)], true, true);
        }
        clip.Freeze();
        Clip = clip;
    }

    protected override void OnMouseEnter(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (App.Animate) BeginAnimation(OpacityProperty, new DoubleAnimation(.73, 1, TimeSpan.FromMilliseconds(120)) { FillBehavior = FillBehavior.Stop });
    }
}
