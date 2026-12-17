using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Vayron_Desktop.ViewModels;

namespace Vayron_Desktop;

public sealed partial class OptimizationsPage : Page
{
    public OptimizationViewModel PageViewModel { get; } = new();
    public OptimizationsPage() { InitializeComponent(); Loaded += (_, _) => PageViewModel.RefreshStatuses(); }

    private async void OnApplySelected(object sender, RoutedEventArgs e)
    {
        if (PageViewModel.SelectedCount == 0) return;
        var answer = await new ContentDialog
        {
            Title = "Appliquer les réglages sélectionnés ?",
            Content = $"{PageViewModel.SelectedCount} modification(s) seront appliquées aux paramètres de ton compte Windows. VAYRON enregistre d’abord l’état actuel, vérifie chaque écriture et tente d’annuler le lot si une action échoue. Certains changements peuvent nécessiter de relancer le jeu.",
            PrimaryButtonText = "Créer les sauvegardes et appliquer",
            CloseButtonText = "Annuler",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot,
        }.ShowAsync();
        if (answer == ContentDialogResult.Primary) PageViewModel.ApplySelected();
    }

    private async void OnUndo(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id }) return;
        var card = PageViewModel.Find(id);
        if (card is null) return;
        var answer = await new ContentDialog
        {
            Title = "Annuler ce réglage ?",
            Content = $"VAYRON va restaurer les valeurs sauvegardées pour « {card.Name} ». Si une autre application a modifié ces valeurs depuis, l’annulation sera refusée.",
            PrimaryButtonText = "Restaurer les valeurs précédentes",
            CloseButtonText = "Annuler",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot,
        }.ShowAsync();
        if (answer == ContentDialogResult.Primary) PageViewModel.Undo(card);
    }
}
