using Avalonia.Controls;
using Avalonia.Interactivity;

namespace YtDm.App;

/// <summary>
/// Модальный диалог с сообщением (в Avalonia нет встроенного MessageBox).
/// Используется для ошибок и предупреждений.
/// </summary>
public partial class MessageDialog : Window
{
    public MessageDialog(string message)
    {
        InitializeComponent();
        MessageText.Text = message;
    }

    private void OnOkClick(object? sender, RoutedEventArgs e) => Close();
}