using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ScreenTimeTracker.Helpers;

internal static class ChronaPalette
{
    private static readonly uint[] Colors = [0xFF7761DC, 0xFF169DAB, 0xFFE26F8C, 0xFF3387D9, 0xFFE09B46, 0xFF43A77B];
    internal static SolidColorBrush Brush(uint color) => new(Color.FromArgb((byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color));
    internal static SolidColorBrush ForApp(string name)
    {
        uint hash = 2166136261;
        foreach (char ch in name.ToUpperInvariant()) hash = unchecked((hash ^ ch) * 16777619);
        return Brush(Colors[hash % (uint)Colors.Length]);
    }
}
