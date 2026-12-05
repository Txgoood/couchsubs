// SPDX-License-Identifier: AGPL-3.0-only

using System.Windows.Controls;
using CouchSubs.Shell;

namespace CouchSubs.App.Views.Steps;

public partial class WelcomeStep : UserControl
{
    public WelcomeStep()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (DataContext is not AppController controller) return;
            GameChoice.SelectedItem = GameChoice.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(item => Equals(item.Tag, controller.Settings.Dubbing.ActiveGame));
        };
    }

    private void OnGameChoice(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is AppController controller && GameChoice.SelectedItem is ComboBoxItem { Tag: string game } &&
            controller.Settings.Dubbing.ActiveGame != game)
            controller.SelectGame(game);
    }
}
