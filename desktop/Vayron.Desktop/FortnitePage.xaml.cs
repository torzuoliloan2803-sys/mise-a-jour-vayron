using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using Vayron.Core.Models;
using Vayron_Desktop.ViewModels;

namespace Vayron_Desktop;

public sealed partial class FortnitePage : Page
{
    public FortniteViewModel PageViewModel { get; } = new();

    public FortnitePage()
    {
        InitializeComponent();
        Loaded += (_, _) => PageViewModel.Refresh();
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => Run(PageViewModel.Refresh);
    private void OnBackupSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        PageViewModel.SelectBackup(BackupPicker.SelectedItem as FortniteBackup);
    }

    private async void OnBackup(object sender, RoutedEventArgs e) => await RunAsync(PageViewModel.CreateBackup);

    private async void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = Path.GetDirectoryName(PageViewModel.ConfigPath);
            if (string.IsNullOrWhiteSpace(folder)) return;
            if (!Directory.Exists(folder))
            {
                await ShowErrorAsync("Le dossier de configuration Fortnite n’existe pas encore sur ce PC.");
                return;
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { await ShowErrorAsync(ex.Message); }
    }

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".ini");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.WindowHandle);
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;
        var approved = await ConfirmAsync("Appliquer ce GameConfig dans Fortnite ?",
            "VAYRON vérifiera le fichier INI choisi et que Fortnite est fermé. Le GameUserSettings.ini actuel sera sauvegardé et vérifié avant son remplacement direct.");
        if (approved) await RunAsync(() => PageViewModel.Import(file.Path));
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker { SuggestedFileName = "GameUserSettings" };
        picker.FileTypeChoices.Add("Configuration INI", [".ini"]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.WindowHandle);
        var file = await picker.PickSaveFileAsync();
        if (file is not null) await RunAsync(() => PageViewModel.Export(file.Path));
    }

    private async void OnRestore(object sender, RoutedEventArgs e)
    {
        if (PageViewModel.SelectedBackup is null) return;
        var approved = await ConfirmAsync("Restaurer cette sauvegarde ?",
            "Fortnite doit être fermé. Une copie de sécurité du fichier actif sera créée avant la restauration.");
        if (approved) await RunAsync(PageViewModel.RestoreSelected);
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

    private async Task RunAsync(Action action)
    {
        try { action(); }
        catch (Exception ex) { await ShowErrorAsync(ex.Message); }
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) { _ = ShowErrorAsync(ex.Message); }
    }

    private async Task ShowErrorAsync(string message)
    {
        var dialog = new ContentDialog
        {
            Title = "Action non effectuée",
            Content = message,
            CloseButtonText = "Fermer",
            XamlRoot = Content.XamlRoot,
        };
        await dialog.ShowAsync();
    }
}
