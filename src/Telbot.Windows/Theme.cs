using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace Telbot.Windows;

internal static class Theme
{
    public static readonly Color Background = Color.FromArgb(241, 245, 248);
    public static readonly Color TextColor = Color.FromArgb(24, 41, 55);
    public static readonly Color MutedText = Color.FromArgb(79, 99, 117);
    public static readonly Color Border = Color.FromArgb(217, 227, 235);
    public static readonly Color Accent = Color.FromArgb(0, 103, 102);
    public static readonly Color HeaderBackground = Color.FromArgb(21, 41, 57);
    public static readonly Font Title = new("Segoe UI", 22, FontStyle.Bold);
    public static readonly Font Heading = new("Segoe UI", 13, FontStyle.Bold);
    public static readonly Font Bold = new("Segoe UI", 10, FontStyle.Bold);

    public static Label CreateLabel(string text, Font? font = null, Color? color = null) => new()
    {
        Text = text, AutoSize = true, Font = font, ForeColor = color ?? TextColor, UseMnemonic = false,
    };

    public static Button CreateButton(string text, bool primary = false)
    {
        var button = new Button
        {
            Text = text, AutoSize = true, MinimumSize = new Size(0, 36), Padding = new Padding(12, 0, 12, 0),
            Font = Bold, ForeColor = primary ? Color.White : TextColor, BackColor = primary ? Accent : Color.White,
            FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
        };
        button.FlatAppearance.BorderColor = primary ? Accent : Border;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(0, 83, 82) : Background;
        return button;
    }

    public static bool Open(IWin32Window window, ProcessStartInfo process)
    {
        try
        {
            using var launched = Process.Start(process);
            return true;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(window, error.Message, "Could not open", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    public static string Summarize(string text, int limit)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var characters = new StringInfo(line);
        return characters.LengthInTextElements > limit ? characters.SubstringByTextElements(0, limit - 1) + "…" : line;
    }
}
