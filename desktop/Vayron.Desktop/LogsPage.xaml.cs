using Microsoft.UI.Xaml.Controls;
using Vayron.Core.Services;

namespace Vayron_Desktop;

public sealed partial class LogsPage : Page
{
    public LogsPage()
    {
        InitializeComponent();
        Entries.ItemsSource = new OptimizationService().ReadHistory();
    }
}
