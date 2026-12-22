using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ScreenTimeTracker.Helpers;

internal static class ChronaPalette
{
    internal static uint Accent(bool dark) => dark ? 0xFF0A84FF : 0xFF007AFF;
    internal static SolidColorBrush Brush(uint color) => new(Color.FromArgb((byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color));
}
