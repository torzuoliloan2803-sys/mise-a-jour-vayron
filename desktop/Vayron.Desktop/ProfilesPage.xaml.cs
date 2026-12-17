using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using Vayron_Desktop.ViewModels;

namespace Vayron_Desktop;

public sealed partial class ProfilesPage : Page
{
    public ProfilesViewModel PageViewModel { get; } = new();
    public ProfilesPage() { InitializeComponent(); Loaded += async (_, _) => await PageViewModel.LoadAsync(); }
    private void OnCreate(object sender, RoutedEventArgs e) => PageViewModel.Create();
    private void OnSave(object sender, RoutedEventArgs e) => PageViewModel.Save();

    private async void OnDuplicate(object sender, RoutedEventArgs e)
    {
        if (PageViewModel.SelectedProfile is null) return;
        var input = new TextBox { PlaceholderText = "Nom du nouveau profil", MaxLength = 48, Text = $"Copie de {PageViewModel.SelectedProfile.Name}" };
        var dialog = new ContentDialog { Title = "Dupliquer le profil", Content = input, PrimaryButtonText = "Créer la copie", CloseButtonText = "Annuler", DefaultButton = ContentDialogButton.Primary, XamlRoot = Content.XamlRoot };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) PageViewModel.Duplicate(input.Text);
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        var profile = PageViewModel.SelectedProfile;
        if (profile is null || profile.IsBuiltIn) return;
        var dialog = new ContentDialog { Title = "Supprimer le profil ?", Content = $"Le profil local « {profile.Name} » sera supprimé. Les réglages Windows déjà appliqués ne seront pas modifiés.", PrimaryButtonText = "Supprimer le profil", CloseButtonText = "Annuler", DefaultButton = ContentDialogButton.Close, XamlRoot = Content.XamlRoot };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) PageViewModel.DeleteSelected();
    }

    private async void OnApply(object sender, RoutedEventArgs e)
    {
        var profile = PageViewModel.SelectedProfile;
        if (profile is null) return;
        var actions = profile.OptimizationIds.Count == 0 ? "Aucun tweak Windows" : string.Join("\n• ", profile.OptimizationIds);
        var power = PageViewModel.SelectedPowerPlan?.Name ?? "Aucun plan d’alimentation";
        var dialog = new ContentDialog { Title = $"Appliquer « {profile.Name} » ?", Content = $"Actions incluses :\n• {actions}\nPlan Windows : {power}\n\nChaque réglage sauvegarde son état avant écriture. Si une étape échoue, les actions déjà réalisées dans ce profil sont annulées lorsque c’est possible. Aucun gain de FPS n’est garanti.", PrimaryButtonText = "Confirmer l’application", CloseButtonText = "Annuler", DefaultButton = ContentDialogButton.Close, XamlRoot = Content.XamlRoot };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) PageViewModel.ApplySelected();
    }

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker(); picker.FileTypeFilter.Add(".json"); WinRT.Interop.InitializeWithWindow.Initialize(picker, App.WindowHandle);
        var file = await picker.PickSingleFileAsync(); if (file is not null) PageViewModel.Import(file.Path);
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        if (PageViewModel.SelectedProfile is null) return;
        var picker = new FileSavePicker(); picker.FileTypeChoices.Add("Profil VAYRON (JSON)", [".json"]); picker.SuggestedFileName = $"VAYRON-{string.Join("-", PageViewModel.SelectedProfile.Name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries))}";
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.WindowHandle);
        var file = await picker.PickSaveFileAsync(); if (file is not null) PageViewModel.Export(file.Path);
    }
}
