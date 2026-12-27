// #<UNRV>
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace QuantumHub.VrChatPanel;

/// <summary>
/// Плавная прокрутка списка колесом. Сам WPF листает список целыми строками и рывком, а анимировать положение прокрутки
/// напрямую не даёт, поэтому оно продублировано своим свойством.
/// </summary>
internal static class SmoothScroll
{
    /// <summary>Сколько точек проходит один щелчок колеса.</summary>
    private const double Step = 48;
    private static readonly Duration Time = TimeSpan.FromMilliseconds(260);

    private static readonly DependencyProperty OffsetProperty = DependencyProperty.RegisterAttached("Offset", typeof(double), typeof(SmoothScroll),
        new PropertyMetadata(0d, (target, e) => ((ScrollViewer)target).ScrollToVerticalOffset((double)e.NewValue)));

    /// <summary>Включает плавную прокрутку.</summary>
    /// <param name="list">Список.</param>
    public static void Enable(ListBox list)
    {
        // По точкам, а не по строкам.
        ScrollViewer.SetCanContentScroll(list, false);

        var target = 0d;
        var moving = false;
        list.PreviewMouseWheel += (_, e) =>
        {
            if (Find(list) is not { } viewer) return;
            e.Handled = true;

            // Щелчки складываются, пока прокрутка идёт. После неё отсчёт с настоящего места: список могли сдвинуть и полосой.
            var from = moving ? target : viewer.VerticalOffset;
            target = Math.Clamp(from - e.Delta / (double)Mouse.MouseWheelDeltaForOneLine * Step, 0, viewer.ScrollableHeight);
            var move = new DoubleAnimation(viewer.VerticalOffset, target, Time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            var end = target;
            move.Completed += (_, _) =>
            {
                if (end == target) moving = false;
            };
            moving = true;
            viewer.BeginAnimation(OffsetProperty, move);
        };
    }

    private static ScrollViewer? Find(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as ScrollViewer ?? Find(child)) is { } found) return found;
        }

        return null;
    }
}
