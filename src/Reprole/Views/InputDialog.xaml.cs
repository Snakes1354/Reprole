using System.Windows;

namespace Reprole.Views;

public partial class InputDialog : Window
{
    private readonly bool _isPassword;

    public string Value => _isPassword ? Password.Password : Input.Text;

    public InputDialog(string title, string prompt, string initial = "", bool isPassword = false)
    {
        InitializeComponent();
        _isPassword = isPassword;
        Title = title;
        Prompt.Text = prompt;
        Input.Text = initial;
        if (isPassword)
        {
            Input.Visibility = Visibility.Collapsed;
            Password.Visibility = Visibility.Visible;
        }
        Loaded += (_, _) =>
        {
            if (_isPassword) Password.Focus();
            else { Input.Focus(); Input.SelectAll(); }
        };
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;

    /// <summary>Shows the dialog and returns the text, or null if cancelled.</summary>
    public static string? Ask(Window owner, string title, string prompt, string initial = "", bool isPassword = false)
    {
        var dlg = new InputDialog(title, prompt, initial, isPassword) { Owner = owner };
        return dlg.ShowDialog() == true ? dlg.Value : null;
    }
}
