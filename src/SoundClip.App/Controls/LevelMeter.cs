using System;
using System.Windows;
using System.Windows.Media;

namespace SoundClip.App.Controls;

/// <summary>
/// Small segmented level meter used for playback and recording levels. Deliberately
/// simple: it only draws rounded bars and is driven by a 100 ms UI timer.
/// </summary>
public sealed class LevelMeter : FrameworkElement
{
    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(double), typeof(LevelMeter),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SegmentCountProperty = DependencyProperty.Register(
        nameof(SegmentCount), typeof(int), typeof(LevelMeter),
        new FrameworkPropertyMetadata(26, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ActiveBrushProperty = DependencyProperty.Register(
        nameof(ActiveBrush), typeof(Brush), typeof(LevelMeter),
        new FrameworkPropertyMetadata(Brushes.DeepSkyBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty InactiveBrushProperty = DependencyProperty.Register(
        nameof(InactiveBrush), typeof(Brush), typeof(LevelMeter),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x2A, 0x31, 0x3B)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HotBrushProperty = DependencyProperty.Register(
        nameof(HotBrush), typeof(Brush), typeof(LevelMeter),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0xF2, 0xB8, 0x4B)), FrameworkPropertyMetadataOptions.AffectsRender));

    public double Level
    {
        get => (double)GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    public int SegmentCount
    {
        get => (int)GetValue(SegmentCountProperty);
        set => SetValue(SegmentCountProperty, value);
    }

    public Brush ActiveBrush
    {
        get => (Brush)GetValue(ActiveBrushProperty);
        set => SetValue(ActiveBrushProperty, value);
    }

    public Brush InactiveBrush
    {
        get => (Brush)GetValue(InactiveBrushProperty);
        set => SetValue(InactiveBrushProperty, value);
    }

    public Brush HotBrush
    {
        get => (Brush)GetValue(HotBrushProperty);
        set => SetValue(HotBrushProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 1 || height <= 0) return;

        var count = Math.Max(4, SegmentCount);
        var gap = 2.0;
        var segmentWidth = (width - gap * (count - 1)) / count;
        if (segmentWidth <= 0.5) return;

        var level = Math.Clamp(Level, 0, 1);
        var activeCount = (int)Math.Round(level * count);
        var radius = Math.Min(1.5, height / 2);

        for (var index = 0; index < count; index++)
        {
            var x = index * (segmentWidth + gap);
            var brush = index < activeCount
                ? (level > 0.88 && index > count * 0.8 ? HotBrush : ActiveBrush)
                : InactiveBrush;
            drawingContext.DrawRoundedRectangle(brush, null, new Rect(x, 0, segmentWidth, height), radius, radius);
        }
    }
}
