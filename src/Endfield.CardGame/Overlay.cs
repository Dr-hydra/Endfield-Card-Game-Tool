// SPDX-License-Identifier: AGPL-3.0-only
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using Endfield.CardGame.Core;
using Endfield.CardGame.Vision;
using Rectangle = System.Drawing.Rectangle;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame;

internal sealed class Overlay(MainWindow host) : IDisposable
{
    private Surface? _ui, _data;
    private ScreenState? _last;
    private Preferences? _options;
    private bool _folded;
    private Vector _offset;

    public void Hide()
    {
        _ui?.Hide();
        _data?.Hide();
        _last = null;
    }

    public void Render(Session session, ScreenState screen, Preferences options)
    {
        if (session.Window is not { Active: true } win || screen.Geometry != win.Geometry())
        {
            Hide();
            return;
        }
        // Window capture may fall back to desktop pixels even when UseScreen is off.
        bool record = options.RecordOverlay && screen.Source == "窗口采集";
        if (_data != null && _data.Recordable != record)
        {
            Dispose();
            _data = _ui = null;
            _last = null;
        }
        _data ??= new Surface(new HudView(), true, record);
        _ui ??= new Surface(new DockView(host,this), false, record);
        if (screen.Source == "可见区域" && (!_data.Excluded || !_ui.Excluded))
        {
            if (!session.Paused) session.Pause(Tr("无法在截屏中排除助手，请改用窗口采集", "Cannot hide the overlay from screenshots. Switch to window capture."));
            Hide();
            return;
        }
        var dock = (DockView)_ui.Window.Content;
        var hud = (HudView)_data.Window.Content;
        if (screen == _last && options == _options && _folded == dock.Folded && _offset == default) return;
        _last = screen;
        _options = options;
        _folded = dock.Folded;
        var area = screen.Geometry.Client;
        var m = new TableDisplay(screen.Table,options);
        bool compact = _folded || area.Width < 1024;
        hud.Refresh(m, _folded,area.Width);
        string? notice = options.RecordOverlay && !record && m.State?.Alert == null ? Tr("可见区域截屏中，悬浮层不入镜", "Screen capture hides the overlay from recordings") : null;
        dock.Refresh(m,session,screen.Message ?? notice,compact);
        _data.Place(area, options.Topmost);
        _ui.Place(BarBounds(area,options,compact,_offset),options.Topmost);
    }

    internal static Rectangle BarBounds(Rectangle area, Preferences config, bool compact, Vector offset = default)
    {
        var layout = config.Layout;
        var game = layout.Get(Area.Frame);
        var left = layout.Get(Area.Pass);
        var right = layout.Get(Area.Play);
        var hand = layout.Get(Area.SelfInfo);
        // Leave the native emote and lightbulb to either side of the central strip.
        var minX = left.X + left.Width + .067 * game.Width;
        var maxX = right.X - .067 * game.Width;
        var room = (maxX - minX)*area.Width;
        var desired = (compact ? 279d : 556) * game.Width * area.Width/1600;
        var width = Math.Clamp(Math.Min(room,desired),Math.Min(210,area.Width),area.Width);
        var height = Math.Min(area.Height,Math.Max(32,width * 72 / (compact ? 279d : 556)));
        double x = config.BarX * area.Width;
        double y = config.BarY * area.Height;
        if (config is { BarX: .5, BarY: .913 })
        {
            if (room >= width) x = (minX + maxX)*area.Width/2;
            y = Math.Max((hand.Y + hand.Height) * area.Height + height/2 + 4,
                (game.Y + game.Height * config.BarY)*area.Height);
        }
        x = Math.Clamp(x + offset.X,width/2,area.Width-width/2);
        y = Math.Clamp(y + offset.Y,height/2,area.Height-height/2);
        return new(area.Left+(int)Math.Round(x-width/2),area.Top+(int)Math.Round(y-height/2),
            (int)Math.Round(width),(int)Math.Round(height));
    }

    public void Move(Vector delta)
    {
        _offset += delta;
        if (_last?.Geometry.Client is { } area && _options != null)
            _ui?.Place(BarBounds(area,_options,_folded || area.Width < 1024,_offset), _options.Topmost);
    }

    public void CommitMove()
    {
        if (_last?.Geometry.Client is { } area && _options != null && _offset != default)
        {
            var bounds = BarBounds(area,_options,_folded || area.Width < 1024,_offset);
            host.Apply(_options with
            {
                BarX = (bounds.X - area.Left + bounds.Width/2d)/area.Width,
                BarY = (bounds.Y - area.Top + bounds.Height/2d)/area.Height
            });
        }
        _offset = default;
    }

    public void Dispose()
    {
        _ui?.Window.Close();
        _data?.Window.Close();
    }

    private sealed class Surface
    {
        public Window Window { get; }
        public bool Excluded { get; }
        public bool Recordable { get; }
        private readonly nint _hwnd;
        private readonly bool _passThrough;
        private Rectangle _bounds;
        private bool _top;

        public Surface(FrameworkElement content, bool passThrough, bool recordable)
        {
            Window = new Window
            {
                Content = content, WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false,
                Focusable = false, IsHitTestVisible = !passThrough, ResizeMode = ResizeMode.NoResize,
                Background = System.Windows.Media.Brushes.Transparent, AllowsTransparency = true,
                WindowStartupLocation = WindowStartupLocation.Manual, Width = 1, Height = 1
            };
            Window.SetResourceReference(Window.TitleProperty, passThrough ? "Ui.OverlayData" : "Ui.OverlayControls");
            _passThrough = passThrough;
            _hwnd = new WindowInteropHelper(Window).EnsureHandle();
            const int ExStyle = -20, NoActivate = 0x08000000, ToolWindow = 0x80, Transparent = 0x20;
            var styles = (int)GetWindowLongPtrW(_hwnd,ExStyle);
            SetWindowLongPtrW(_hwnd,ExStyle,styles | NoActivate | ToolWindow | (passThrough ? Transparent : 0));
            HwndSource.FromHwnd(_hwnd)?.AddHook(Filter);
            Recordable = recordable;
            Excluded = !recordable && GameWindow.ExcludeOverlay(_hwnd);
        }

        private nint Filter(nint handle, int message, nint wp, nint lp, ref bool handled)
        {
            if (message == 0x0021) { handled = true; return 3; } // WM_MOUSEACTIVATE, MA_NOACTIVATE
            if (message == 0x0084 && _passThrough) { handled = true; return -1; } // HTTRANSPARENT
            if (message == 0x02E0) _bounds = default; // WM_DPICHANGED
            return 0;
        }

        public void Place(Rectangle area,bool top)
        {
            if (Window.IsVisible && _bounds == area && _top == top) return;
            _top = top;
            _bounds = area;
            Window.Topmost = top;
            if (!Window.IsVisible)
            {
                Window.Show();
                if (App.Animate && _passThrough)
                    Window.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0,Window.Opacity,
                        TimeSpan.FromMilliseconds(180)) { FillBehavior = FillBehavior.Stop });
            }
            SetWindowPos(_hwnd,top ? -1 : 0, area.X, area.Y, area.Width, area.Height, 0x10 | 0x200);
        }

        public void Hide()
        {
            if (Window.IsVisible) Window.Hide();
        }
        [DllImport("user32", ExactSpelling=true)] private static extern nint GetWindowLongPtrW(nint hwnd, int index);
        [DllImport("user32", ExactSpelling=true)] private static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);
        [DllImport("user32")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    }
}
