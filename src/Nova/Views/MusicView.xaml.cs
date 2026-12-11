using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Nova.ViewModels;

namespace Nova.Views;

public partial class MusicView : UserControl
{
    private TextBox? _lastText;

    public MusicView() => InitializeComponent();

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
            if (Application.Current?.MainWindow?.DataContext is MainViewModel vm) vm.ShowToast($"{token} için önce bir metin alanına tıkla");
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
}
