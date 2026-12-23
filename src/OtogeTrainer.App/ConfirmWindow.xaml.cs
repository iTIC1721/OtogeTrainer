using System.Windows;

namespace OtogeTrainer.App;

/// <summary>되묻는 창. 버튼에는 "확인" 대신 실제로 할 일을 적는다.</summary>
public partial class ConfirmWindow : Window
{
    /// <param name="message">첫 문단(빈 줄 앞)이 제목, 나머지가 설명이 된다.</param>
    public ConfirmWindow(string message, string okText)
    {
        InitializeComponent();
        WindowTheme.UseDark(this);

        var parts = message.Split("\n\n", 2);
        Question.Text = parts[0];
        Detail.Text = parts.Length > 1 ? parts[1] : "";
        Detail.Visibility = parts.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        OkButton.Content = okText;
    }

    public static bool Ask(Window owner, string message, string okText)
        => new ConfirmWindow(message, okText) { Owner = owner }.ShowDialog() == true;

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
