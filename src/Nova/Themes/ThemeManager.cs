using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Nova.Themes;

public sealed record AccentOption(string Key, string Name, Color Base, Color Hi, Color Deep, Color OnAccent)
{
    public SolidColorBrush Swatch => new(Base);
    public LinearGradientBrush SwatchGradient => new(Hi, Deep, 45);
}

/// <summary>Vurgu rengini çalışma anında değiştirir (DynamicResource fırçaları).</summary>
public static class ThemeManager
{
    public static readonly IReadOnlyList<AccentOption> Accents = new[]
    {
        new AccentOption("gold", "Altın", C("#D6B67A"), C("#F0D6A0"), C("#A8864A"), C("#141008")),
        new AccentOption("silver", "Gümüş", C("#C9CED6"), C("#F1F3F7"), C("#8E96A3"), C("#0E1014")),
        new AccentOption("amethyst", "Ametist", C("#B49CF0"), C("#DCD0FF"), C("#7F63C9"), C("#120C22")),
        new AccentOption("rose", "Gül", C("#EFA3B5"), C("#FFD3DD"), C("#C26F86"), C("#22090F")),
        new AccentOption("ice", "Buz", C("#8FD3F4"), C("#CDEFFF"), C("#4C9CC4"), C("#06141C")),
        new AccentOption("jade", "Yeşim", C("#8FE0B5"), C("#CFF7E0"), C("#4FA97A"), C("#06170E")),
    };

    public static AccentOption Find(string? key) =>
        Accents.FirstOrDefault(a => a.Key == key) ?? Accents[0];

    public static void Apply(string? key)
    {
        var a = Find(key);
        var r = Application.Current.Resources;
        r["AccentColor"] = a.Base;
        r["AccentHiColor"] = a.Hi;
        r["AccentDeepColor"] = a.Deep;
        r["AccentBrush"] = Freeze(new SolidColorBrush(a.Base));
        r["AccentHiBrush"] = Freeze(new SolidColorBrush(a.Hi));
        r["AccentSoftBrush"] = Freeze(new SolidColorBrush(WithAlpha(a.Base, 0x24)));
        r["AccentFaintBrush"] = Freeze(new SolidColorBrush(WithAlpha(a.Base, 0x14)));
        r["AccentBorderBrush"] = Freeze(new SolidColorBrush(WithAlpha(a.Base, 0x6A)));
        r["OnAccentBrush"] = Freeze(new SolidColorBrush(a.OnAccent));
        var gradient = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        gradient.GradientStops.Add(new GradientStop(a.Hi, 0));
        gradient.GradientStops.Add(new GradientStop(a.Base, 0.5));
        gradient.GradientStops.Add(new GradientStop(a.Deep, 1));
        r["AccentGradientBrush"] = Freeze(gradient);
        var glow = new RadialGradientBrush { GradientOrigin = new Point(0.5, 0.5) };
        glow.GradientStops.Add(new GradientStop(WithAlpha(a.Base, 0x55), 0));
        glow.GradientStops.Add(new GradientStop(WithAlpha(a.Base, 0x18), 0.45));
        glow.GradientStops.Add(new GradientStop(WithAlpha(a.Base, 0x00), 1));
        r["AccentGlowBrush"] = Freeze(glow);
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);
    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
}
