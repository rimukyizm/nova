using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Nova.ViewModels;

/// <summary>Ayarlar ekranındaki arka plan seçeneği.</summary>
public sealed partial class BackgroundOption : ObservableObject
{
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private ImageSource? _thumb;

    public BackgroundOption(string key, string name, string? resource, bool isCutout, Thickness cutoutMargin)
    {
        Key = key;
        Name = name;
        Resource = resource;
        IsCutout = isCutout;
        CutoutMargin = cutoutMargin;
    }

    public string Key { get; }
    public string Name { get; }

    /// <summary>Paket içi yol (Assets/Backgrounds/...) — özel görsel için null.</summary>
    public string? Resource { get; }

    /// <summary>Dekupe (şeffaf zeminli) karakter mi, yoksa tam ekran görsel mi.</summary>
    public bool IsCutout { get; }

    public Thickness CutoutMargin { get; }
    public bool IsCustom => Key == "custom";
}
