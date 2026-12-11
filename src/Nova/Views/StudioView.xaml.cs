using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Nova.ViewModels;

namespace Nova.Views;

public partial class StudioView : UserControl
{
    private TextBox? _lastText;

    public StudioView() => InitializeComponent();

    private void OnEditorFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is TextBox box) _lastText = box;
    }

    /// <summary>Değişken çipine tıklanınca, son odaklanan metin kutusunda imlecin olduğu yere ekler.</summary>
    private void OnPlaceholderClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string token }) return;
        var box = _lastText;
        if (box == null || !box.IsVisible)
        {
            if (DataContext is MainViewModel vm) vm.ShowToast($"{token} için önce bir metin alanına tıkla");
            return;
        }

        var caret = box.CaretIndex;
        var text = box.Text ?? "";
        var insert = token;
        if (caret > 0 && caret <= text.Length && text[caret - 1] != ' ') insert = " " + insert;
        if (box.MaxLength > 0 && text.Length + insert.Length > box.MaxLength) return;

        box.Text = text.Insert(caret, insert);
        box.CaretIndex = caret + insert.Length;
        box.Focus();
    }

    /// <summary>Developer Portal'a yüklenmiş görsellerden seçim menüsü.</summary>
    private void OnAssetPickerClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string slot } button || DataContext is not MainViewModel vm) return;
        var profile = vm.SelectedProfile;
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };

        if (profile.Assets.Count == 0)
        {
            menu.Items.Add(new MenuItem
            {
                Header = profile.AppFound
                    ? "Yüklü görsel yok — Portal > Rich Presence > Art Assets"
                    : "Önce geçerli bir Uygulama Kimliği gir",
                IsEnabled = false,
            });
        }
        else
        {
            foreach (var asset in profile.Assets.OrderBy(a => a.Name))
            {
                var item = new MenuItem { Header = asset.Name };
                item.Click += (_, _) =>
                {
                    if (slot == "large") profile.LargeImage = asset.Name;
                    else profile.SmallImage = asset.Name;
                };
                menu.Items.Add(item);
            }
        }

        menu.IsOpen = true;
    }
}
