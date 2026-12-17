using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Vayron.Core.Services;

namespace Vayron_Desktop;

public sealed partial class AllInOnePage : Page
{
    private readonly OptimizationService _service = new();
    public AllInOnePage() => InitializeComponent();

    private async void OnApply(object sender, RoutedEventArgs e)
    {
        var answer = await new ContentDialog
        {
            Title = "Appliquer le profil Tout-en-un ?",
            Content = "VAYRON va modifier uniquement les réglages de ton compte Windows classés à faible risque. Les valeurs précédentes seront sauvegardées. Tu pourras annuler chaque action depuis Optimisations.",
            PrimaryButtonText = "Appliquer et vérifier", CloseButtonText = "Annuler", DefaultButton = ContentDialogButton.Close, XamlRoot = Content.XamlRoot,
        }.ShowAsync();
        if (answer != ContentDialogResult.Primary) return;
        try
        {
            var result = await Task.Run(_service.ApplyLowRiskActions);
            StatusText.Text = result.Id == "all-in-one" ? result.Detail : "Réglages à faible risque appliqués et vérifiés. Consulte Optimisations pour le détail ou l’annulation.";
        }
        catch (Exception ex) { StatusText.Text = $"Application interrompue ; vérifie les états dans Optimisations. {ex.Message}"; }
    }
}
