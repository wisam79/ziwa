using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Ziwa.App.Services;

/// <summary>
/// يحفظ موضع النافذة وحجمها بين الجلسات، ويتجاهل المواضع التي لم تعد ظاهرة
/// بعد تغيير عدد الشاشات أو دقتها.
/// </summary>
public static class WindowPlacementPersistence
{
    public static void Apply(Window window, WindowPlacementPreferences? placement)
    {
        if (placement is null)
        {
            return;
        }

        try
        {
            if (double.IsFinite(placement.Width) && placement.Width >= window.MinWidth &&
                double.IsFinite(placement.Height) && placement.Height >= window.MinHeight)
            {
                window.Width = placement.Width;
                window.Height = placement.Height;
            }

            if (IsTopLeftVisible(window, placement))
            {
                window.Position = new PixelPoint(placement.X, placement.Y);
            }

            if (placement.IsMaximized)
            {
                window.WindowState = WindowState.Maximized;
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            // استعادة الموضع تحسين بصري؛ لا تمنع فتح النافذة إن رفضها النظام.
        }
    }

    public static void Track(Window window, IUserPreferencesService preferences)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(preferences);

        PixelPoint lastNormalPosition = window.Position;
        double lastNormalWidth = NormalizeDimension(window.Width, window.Bounds.Width);
        double lastNormalHeight = NormalizeDimension(window.Height, window.Bounds.Height);

        void CaptureNormalBounds()
        {
            if (window.WindowState != WindowState.Normal)
            {
                return;
            }

            lastNormalPosition = window.Position;
            lastNormalWidth = NormalizeDimension(window.ClientSize.Width, NormalizeDimension(window.Bounds.Width, NormalizeDimension(window.Width, lastNormalWidth)));
            lastNormalHeight = NormalizeDimension(window.ClientSize.Height, NormalizeDimension(window.Bounds.Height, NormalizeDimension(window.Height, lastNormalHeight)));
        }

        window.Opened += (_, _) => CaptureNormalBounds();
        window.PositionChanged += (_, _) => CaptureNormalBounds();
        window.SizeChanged += (_, _) => CaptureNormalBounds();
        window.Closed += (_, _) =>
        {
            preferences.Update(current => current with
            {
                Window = new WindowPlacementPreferences(
                    lastNormalPosition.X,
                    lastNormalPosition.Y,
                    lastNormalWidth,
                    lastNormalHeight,
                    window.WindowState == WindowState.Maximized),
            });
        };
    }

    private static double NormalizeDimension(double value, double fallback) =>
        double.IsFinite(value) && value > 0 ? value : fallback;

    private static bool IsTopLeftVisible(Window window, WindowPlacementPreferences placement)
    {
        try
        {
            if (window.Screens.All.Count == 0)
            {
                return true;
            }

            foreach (Screen screen in window.Screens.All)
            {
                PixelRect bounds = screen.Bounds;
                if (placement.X >= bounds.X - 32 &&
                    placement.X < bounds.X + bounds.Width &&
                    placement.Y >= bounds.Y - 32 &&
                    placement.Y < bounds.Y + bounds.Height)
                {
                    return true;
                }
            }
        }
        catch (InvalidOperationException)
        {
            return true;
        }

        return false;
    }
}
