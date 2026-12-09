using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace SoundClip.App.Behaviors;

/// <summary>
/// Adds inertial smoothing to a ScrollViewer's mouse-wheel scrolling without changing the
/// scroll range, direction or step size. Wheel deltas only accumulate a target offset; a
/// ~60 fps timer moves the real offset towards it with exponential easing.
/// </summary>
public static class SmoothScrollBehavior
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled",
        typeof(bool),
        typeof(SmoothScrollBehavior),
        new PropertyMetadata(false, OnIsEnabledChanged));

    private static readonly ConditionalWeakTable<ScrollViewer, SmoothScrollState> States = new();

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer viewer) return;

        if (e.NewValue is true)
        {
            States.GetValue(viewer, key => new SmoothScrollState(key)).Attach();
        }
        else if (States.TryGetValue(viewer, out var state))
        {
            state.Detach();
        }
    }

    private sealed class SmoothScrollState
    {
        // WPF's standard ScrollViewer line delta is 16 DIP; the default wheel notch is
        // SystemParameters.WheelScrollLines lines (3 on a standard Windows installation),
        // so one notch keeps moving the same ~48 px as before.
        private const double PixelsPerLine = 16.0;
        private const double SnapThreshold = 0.5;
        private const double EaseFactor = 0.22;
        private const double FrameMilliseconds = 15.0;

        private readonly ScrollViewer _viewer;
        private DispatcherTimer? _timer;
        private double _targetOffset;
        private bool _attached;

        public SmoothScrollState(ScrollViewer viewer) => _viewer = viewer;

        public void Attach()
        {
            if (_attached) return;
            _attached = true;
            _targetOffset = _viewer.VerticalOffset;
            _viewer.PreviewMouseWheel += OnPreviewMouseWheel;
            _viewer.PreviewMouseDown += OnPreviewMouseDown;
            _viewer.PreviewKeyDown += OnPreviewKeyDown;
            _viewer.PreviewTouchDown += OnPreviewTouchDown;
            _viewer.Unloaded += OnUnloaded;
        }

        public void Detach()
        {
            if (!_attached) return;
            _attached = false;
            _viewer.PreviewMouseWheel -= OnPreviewMouseWheel;
            _viewer.PreviewMouseDown -= OnPreviewMouseDown;
            _viewer.PreviewKeyDown -= OnPreviewKeyDown;
            _viewer.PreviewTouchDown -= OnPreviewTouchDown;
            _viewer.Unloaded -= OnUnloaded;
            StopAnimation();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e) => Detach();

        private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (e.Handled) return;
            if (_viewer.ScrollableHeight <= 0) return;

            // 120 units = one traditional wheel notch. Precision touchpads / high-resolution
            // wheels send smaller deltas, which are applied proportionally instead of rounded.
            var notches = e.Delta / 120.0;
            if (Math.Abs(notches) < 0.0001) return;

            var step = GetPixelsPerNotch();
            if (step <= 0) return;

            if (_timer is null || !_timer.IsEnabled)
                _targetOffset = _viewer.VerticalOffset;

            // Positive Delta is a wheel rotation away from the user (scroll up), so it
            // decreases the vertical offset; negative Delta scrolls down.
            _targetOffset = Clamp(_targetOffset - notches * step, 0, _viewer.ScrollableHeight);
            e.Handled = true;

            if (Math.Abs(_targetOffset - _viewer.VerticalOffset) < 0.01)
            {
                StopAnimation();
                return;
            }

            StartAnimation();
        }

        private double GetPixelsPerNotch()
        {
            var lines = SystemParameters.WheelScrollLines;
            if (lines < 0) return Math.Max(1, _viewer.ViewportHeight * 0.9); // "page" setting
            if (lines == 0) return 0; // user disabled wheel scrolling
            return Math.Max(1, lines * PixelsPerLine);
        }

        private void StartAnimation()
        {
            if (_timer is null)
            {
                _timer = new DispatcherTimer(DispatcherPriority.Render)
                {
                    Interval = TimeSpan.FromMilliseconds(FrameMilliseconds),
                };
                _timer.Tick += OnAnimationTick;
            }

            if (!_timer.IsEnabled) _timer.Start();
        }

        private void StopAnimation()
        {
            if (_timer is not null && _timer.IsEnabled) _timer.Stop();
            _targetOffset = _viewer.VerticalOffset;
        }

        private void OnAnimationTick(object? sender, EventArgs e)
        {
            var maxOffset = _viewer.ScrollableHeight;
            _targetOffset = Clamp(_targetOffset, 0, maxOffset);

            var current = _viewer.VerticalOffset;
            var difference = _targetOffset - current;

            if (Math.Abs(difference) < SnapThreshold)
            {
                if (Math.Abs(difference) > 0.001)
                    _viewer.ScrollToVerticalOffset(_targetOffset);
                StopAnimation();
                return;
            }

            // Keep the offset in sync with the scrollbar on every frame.
            _viewer.ScrollToVerticalOffset(current + difference * EaseFactor);
        }

        // Scrollbar dragging, keyboard paging and touch panning must stay native; any of
        // them cancels an in-flight animation instead of fighting it.
        private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e) => StopAnimation();

        private void OnPreviewKeyDown(object sender, KeyEventArgs e) => StopAnimation();

        private void OnPreviewTouchDown(object? sender, TouchEventArgs e) => StopAnimation();

        private static double Clamp(double value, double min, double max) =>
            value < min ? min : value > max ? max : value;
    }
}
