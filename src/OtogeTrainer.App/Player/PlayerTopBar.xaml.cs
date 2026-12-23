using System.Windows;
using System.Windows.Controls;

namespace OtogeTrainer.App.Player;

public partial class PlayerTopBar : UserControl
{
    /// <summary>연습 중에는 지금 듣는 키만 또렷하게 두고 나머지는 물러난다.</summary>
    private const double DimmedOpacity = 0.45;

    public PlayerTopBar()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is PlayerViewModel old) old.PropertyChanged -= OnPlayerChanged;
            if (e.NewValue is PlayerViewModel vm) vm.PropertyChanged += OnPlayerChanged;
            Dim();
        };
    }

    private void OnPlayerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerViewModel.IsPlaying)) Dim();
    }

    private void Dim()
    {
        var opacity = DataContext is PlayerViewModel { IsPlaying: true } ? DimmedOpacity : 1;
        foreach (var part in new UIElement[] { Leading, TitleText, SettingsButton }) part.Opacity = opacity;
    }
}
