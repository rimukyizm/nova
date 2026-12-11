using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Nova.ViewModels;

namespace Nova;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private bool _sparklesBuilt;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        Root.SizeChanged += (_, _) => UpdateClip();
        Sparkles.SizeChanged += (_, _) => BuildSparkles();
        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            MaxHeight = area.Height + 24;
            MaxWidth = area.Width + 24;
            if (Height > area.Height) Height = area.Height;
            if (Width > area.Width) Width = area.Width;
        };
        StateChanged += (_, _) =>
        {
            // Çerçevesiz pencere ekranı kaplamasın: büyütme yerine normal boyuta dön.
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
        };
        vm.PropertyChanged += OnVmPropertyChanged;
        IsVisibleChanged += (_, _) => UpdateSparkleVisibility();
        Closed += (_, _) => Teardown();
    }

    /// <summary>Kapanınca tüm bağları kopar: pencere ve görsel ağacı çöp toplayıcıya bırakılır.</summary>
    private void Teardown()
    {
        _vm.PropertyChanged -= OnVmPropertyChanged;
        foreach (var child in Sparkles.Children)
            if (child is Path star) star.BeginAnimation(OpacityProperty, null);
        Sparkles.Children.Clear();
        BindingOperations.ClearAllBindings(this);
        DataContext = null;
        Content = null;
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Animations)) UpdateSparkleVisibility();
    }

    private void UpdateClip()
    {
        Root.Clip = new RectangleGeometry(new Rect(0, 0, Root.ActualWidth, Root.ActualHeight), 20, 20);
    }

    private void OnDragAreaMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        for (var node = e.OriginalSource as DependencyObject; node != null && !ReferenceEquals(node, sender);
             node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.Primitives.TextBoxBase) return;
        }

        try { DragMove(); }
        catch (InvalidOperationException) { /* fare bırakılmış */ }
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    /// <summary>Karakterin çevresinde yavaşça parıldayan Nova yıldızları.</summary>
    private void BuildSparkles()
    {
        if (_sparklesBuilt || Sparkles.ActualWidth < 200) return;
        _sparklesBuilt = true;

        var geometry = (Geometry)FindResource("NovaStarGeometry");
        var random = new Random(7);
        (double X, double Y, double Size)[] spots =
        {
            (0.58, 0.12, 14), (0.66, 0.30, 8), (0.93, 0.10, 11), (0.73, 0.06, 6), (0.88, 0.40, 7),
            (0.52, 0.46, 6), (0.97, 0.26, 5), (0.62, 0.62, 9), (0.80, 0.18, 5), (0.45, 0.20, 7),
        };

        foreach (var (x, y, size) in spots)
        {
            var star = new Path
            {
                Data = geometry,
                Stretch = Stretch.Uniform,
                Width = size,
                Height = size,
                Opacity = 0,
            };
            star.SetResourceReference(Shape.FillProperty, "AccentHiBrush");
            Canvas.SetLeft(star, Sparkles.ActualWidth * x);
            Canvas.SetTop(star, Sparkles.ActualHeight * y);
            Sparkles.Children.Add(star);

            var twinkle = new DoubleAnimation(0.05, 0.85, TimeSpan.FromSeconds(1.8 + random.NextDouble() * 2.4))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = TimeSpan.FromSeconds(random.NextDouble() * 3),
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            star.Tag = twinkle;
        }

        UpdateSparkleVisibility();
    }

    private void UpdateSparkleVisibility()
    {
        var on = _vm.Animations && IsVisible;
        Sparkles.Visibility = _vm.Animations ? Visibility.Visible : Visibility.Collapsed;
        foreach (var child in Sparkles.Children)
        {
            if (child is not Path { Tag: DoubleAnimation animation } star) continue;
            star.BeginAnimation(OpacityProperty, on ? animation : null);
        }
    }
}
