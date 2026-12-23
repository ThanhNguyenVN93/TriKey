using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using TriKey.Core;

namespace TriKey.App.Themes;

public static class ThemeManager
{
    private static ResourceDictionary? _current;

    public static bool IsWindowsDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int v)
                return v == 0;
        }
        catch
        {
            // Fallback to dark if registry is inaccessible.
        }
        return true;
    }

    public static void Apply(AppThemeMode mode)
    {
        bool dark = mode switch
        {
            AppThemeMode.Light => false,
            AppThemeMode.Dark => true,
            _ => IsWindowsDarkMode()
        };
        Apply(dark);
    }

    public static void Apply(bool dark)
    {
        var dictionary = new ResourceDictionary();
        void Add(string key, string darkColor, string lightColor)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? darkColor : lightColor));
            brush.Freeze();
            dictionary[key] = brush;
        }

        Add("BackgroundBrush", "#121316", "#F5F6F8");
        Add("SurfaceBrush", "#1E2025", "#FFFFFF");
        Add("ElevatedBrush", "#252830", "#FFFFFF");
        Add("BorderLineBrush", "#333742", "#D7DAE0");
        Add("AccentBrush", "#FF5722", "#FF5722");
        Add("SecondaryAccentBrush", "#4DABF7", "#1C7ED6");
        Add("TextBrush", "#F1F3F5", "#1A1B1E");
        Add("SubTextBrush", "#9AA0A6", "#5F6368");

        var merged = Application.Current.Resources.MergedDictionaries;
        if (_current is not null) merged.Remove(_current);
        merged.Add(_current = dictionary);
    }
}
