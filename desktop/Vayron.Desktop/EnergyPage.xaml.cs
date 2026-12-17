using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Vayron_Desktop.ViewModels;

namespace Vayron_Desktop;

public sealed partial class EnergyPage : Page
{
    public PowerPlanViewModel PageViewModel { get; } = new();

    public EnergyPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await PageViewModel.RefreshAsync();
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await PageViewModel.RefreshAsync();

    private async void OnApply(object sender, RoutedEventArgs e)
    {
        var target = PageViewModel.SelectedPlan;
        if (target is null) return;
        var current = PageViewModel.ActivePlan?.Name ?? "inconnu";
        var approved = await ConfirmAsync(
            "Changer le plan d’alimentation Windows ?",
            $"VAYRON va remplacer le plan actif « {current} » par « {target.Name} ». Cela peut modifier la consommation et le comportement de veille. Le plan précédent sera conservé pour permettre un retour arrière. Aucun gain de FPS n’est garanti.");
        if (approved) await PageViewModel.ApplySelectedAsync();
    }

    private async void OnCreateVayronPlan(object sender, RoutedEventArgs e)
    {
        var approved = await ConfirmAsync(
            "Créer le plan VAYRON Performance ?",
            "Windows va créer une copie personnalisée de son plan de performance et l’activer. Sur secteur, VAYRON règle le CPU au minimum de 5 % au repos et au maximum de 100 % en charge ; le mode boost agressif et l’économie PCIe sont désactivés lorsque Windows prend ces réglages en charge. La consommation peut augmenter. La batterie et les autres plans ne sont pas supprimés. Le plan actif précédent peut être restauré dans cette page ; aucun gain de FPS n’est garanti.");
        if (approved) await PageViewModel.CreateAndActivateVayronPlanAsync();
    }

    private async void OnUndo(object sender, RoutedEventArgs e)
    {
        var approved = await ConfirmAsync(
            "Restaurer le plan précédent ?",
            "VAYRON va réactiver le plan qui était actif avant le dernier changement effectué dans cette page.");
        if (approved) await PageViewModel.UndoAsync();
    }

    private async Task<bool> ConfirmAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            PrimaryButtonText = "Continuer",
            CloseButtonText = "Annuler",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }
}
