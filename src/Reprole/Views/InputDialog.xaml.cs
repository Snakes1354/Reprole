using System.Windows;

namespace Reprole.Views;

public partial class InputDialog : Window
{
    public string Value => Input.Text;

    public InputDialog(string title, string prompt, string initial = "")
    {
        InitializeComponent();
        Title = title;
        Prompt.Text = prompt;
        Input.Text = initial;
        Loaded += (_, _) => { Input.Focus(); Input.SelectAll(); };
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
