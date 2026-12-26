using System.Windows;

namespace NaturalLifeWallpaper;

public partial class Quality4KDialog : Window
{
    public Quality4KDialog() => InitializeComponent();

    private void Activate_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
