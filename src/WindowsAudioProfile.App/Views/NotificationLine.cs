using System.Windows.Media;

namespace WindowsAudioProfile.App.Views;

/// <summary>One row in the activation notification: a status glyph + "Label: detail" text.</summary>
public sealed class NotificationLine
{
    public required string Label { get; init; }
    public required string Detail { get; init; }
    public required bool Success { get; init; }

    /// <summary>Tick for success, cross for failure.</summary>
    public string Glyph => Success ? "✓" : "✗";

    /// <summary>Green for success, red for failure.</summary>
    public Brush GlyphBrush => Success
        ? new SolidColorBrush(Color.FromRgb(0x3F, 0xB9, 0x50))
        : new SolidColorBrush(Color.FromRgb(0xE5, 0x5A, 0x5A));
}
