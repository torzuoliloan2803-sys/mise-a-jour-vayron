using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Vayron_Desktop.ViewModels;

namespace Vayron_Desktop;

public sealed partial class DiagnosticsPage : Page
{
    public DiagnosticsViewModel PageViewModel { get; } = new();
    public DiagnosticsPage() { InitializeComponent(); Loaded += async (_, _) => await PageViewModel.RefreshAsync(); }
    private async void OnRefresh(object sender, RoutedEventArgs e) => await PageViewModel.RefreshAsync();
    private void OnExport(object sender, RoutedEventArgs e) => PageViewModel.ExportBiosReport();

    private async void OnFirmwareSettings(object sender, RoutedEventArgs e)
    {
        var answer = await new ContentDialog
        {
            Title = "Redémarrer vers le BIOS / UEFI ?",
            Content = "Le PC va redémarrer immédiatement et tenter d'ouvrir l'interface firmware. Sauvegarde tous tes fichiers et ferme tes applications. VAYRON ne changera aucun réglage à ta place. Si Windows ou le firmware ne prend pas en charge cette demande, utilise la touche d'accès UEFI indiquée par le fabricant.",
            PrimaryButtonText = "Sauvegarder et redémarrer",
            CloseButtonText = "Annuler",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot
        }.ShowAsync();
        if (answer == ContentDialogResult.Primary) PageViewModel.OpenFirmwareSettings();
    }

    private async void OnMemoryDiagnostic(object sender, RoutedEventArgs e)
    {
        var result = await ConfirmAsync("Ouvrir le diagnostic de mémoire Windows ?", "mdsched.exe va afficher l’outil Windows. Si tu choisis un test au redémarrage, ferme tes applications et sauvegarde ton travail. VAYRON ne lance pas et ne planifie pas le redémarrage lui-même.");
        if (result) PageViewModel.OpenMemoryDiagnostic();
    }

    private async void OnSystemProtection(object sender, RoutedEventArgs e)
    {
        var result = await ConfirmAsync("Ouvrir la Protection du système ?", "VAYRON va ouvrir la fenêtre Windows où tu pourras vérifier si la protection est activée et créer un point de restauration. Le point ne sera pas créé automatiquement.");
        if (result) PageViewModel.OpenSystemProtection();
    }

    private async Task<bool> ConfirmAsync(string title, string message)
    {
        var answer = await new ContentDialog { Title = title, Content = message, PrimaryButtonText = "Ouvrir l’outil Windows", CloseButtonText = "Annuler", DefaultButton = ContentDialogButton.Close, XamlRoot = Content.XamlRoot }.ShowAsync();
        return answer == ContentDialogResult.Primary;
    }
}