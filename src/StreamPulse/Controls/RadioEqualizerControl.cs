using System.Windows;
using System.Windows.Controls;
using StreamPulse.Controls;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Image = System.Windows.Controls.Image;
using LinearGradientBrush = System.Windows.Media.LinearGradientBrush;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;
using UserControl = System.Windows.Controls.UserControl;
using System.Windows.Threading;

namespace StreamPulse.Controls;

public class RadioEqualizerControl : Border
{
    private readonly List<Rectangle> _bars = new();
    private readonly DispatcherTimer _timer;
    private readonly Random _rng = new();
    private bool _isAnimating;

    public RadioEqualizerControl()
    {
        Background = Brushes.Transparent;
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Height = 76
        };

        int barCount = 22;
        for (int i = 0; i < barCount; i++)
        {
            var rect = new Rectangle
            {
                Width = 6,
                Height = 10,
                RadiusX = 3,
                RadiusY = 3,
                Margin = new Thickness(2.5, 0, 2.5, 0),
                VerticalAlignment = VerticalAlignment.Bottom,
                Fill = new LinearGradientBrush(
                    Color.FromRgb(56, 189, 248),
                    Color.FromRgb(129, 140, 248),
                    new Point(0, 0),
                    new Point(0, 1))
            };
            _bars.Add(rect);
            panel.Children.Add(rect);
        }

        Child = panel;

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(90)
        };
        _timer.Tick += OnTick;
    }

    public void SetPlaying(bool playing)
    {
        _isAnimating = playing;
        if (playing)
        {
            if (!_timer.IsEnabled) _timer.Start();
        }
        else
        {
            _timer.Stop();
            foreach (var bar in _bars)
                bar.Height = 8;
        }
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (!_isAnimating) return;

        for (int i = 0; i < _bars.Count; i++)
        {
            // Center bars bounce higher for realistic audio spectrum aesthetic
            double centerWeight = 1.0 - Math.Abs((i - _bars.Count / 2.0) / (_bars.Count / 2.0)) * 0.45;
            double target = (12 + _rng.NextDouble() * 62) * centerWeight;
            double current = _bars[i].Height;
            _bars[i].Height = Math.Max(6, current * 0.35 + target * 0.65);
        }
    }
}
