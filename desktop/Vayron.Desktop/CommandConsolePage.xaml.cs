using System.Diagnostics;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Vayron_Desktop;

public sealed partial class CommandConsolePage : Page
{
    private Process? _shell;
    private readonly StringBuilder _output = new();
    private const int OutputLimit = 48_000;

    public CommandConsolePage() => InitializeComponent();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_shell is { HasExited: false }) return;
        try
        {
            _shell = new Process
            {
                StartInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/Q /D")
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                },
                EnableRaisingEvents = true,
            };
            _shell.OutputDataReceived += OnOutput;
            _shell.ErrorDataReceived += OnOutput;
            _shell.Exited += (_, _) => AppendOutput("\r\n[cmd.exe terminé]");
            _shell.Start();
            _shell.BeginOutputReadLine();
            _shell.BeginErrorReadLine();
            AppendOutput("Invite CMD prête. Les commandes s’exécutent avec les droits de ton compte Windows.\r\n");
        }
        catch (Exception ex) { AppendOutput($"Impossible de démarrer CMD : {ex.Message}\r\n"); }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        try { if (_shell is { HasExited: false }) { _shell.StandardInput.WriteLine("exit"); _shell.StandardInput.Flush(); } }
        catch { }
        _shell?.Dispose();
        _shell = null;
    }

    private void OnOutput(object sender, DataReceivedEventArgs e)
    {
        if (e.Data is not null) AppendOutput(e.Data + "\r\n");
    }

    private void AppendOutput(string value)
    {
        App.DispatcherQueue.TryEnqueue(() =>
        {
            _output.Append(value);
            if (_output.Length > OutputLimit) _output.Remove(0, _output.Length - OutputLimit);
            OutputBox.Text = _output.ToString();
            OutputBox.SelectionStart = OutputBox.Text.Length;
            OutputBox.SelectionLength = 0;
        });
    }

    private void OnRun(object sender, RoutedEventArgs e)
    {
        var command = CommandBox.Text?.Trim();
        if (string.IsNullOrEmpty(command)) return;
        try
        {
            if (_shell is not { HasExited: false }) { AppendOutput("CMD n’est pas démarré. Quitte puis rouvre la page Console CMD.\r\n"); return; }
            AppendOutput($"\r\n> {command}\r\n");
            _shell.StandardInput.WriteLine(command);
            _shell.StandardInput.Flush();
            CommandBox.Text = "";
        }
        catch (Exception ex) { AppendOutput($"Erreur d’envoi de commande : {ex.Message}\r\n"); }
    }

    private void OnCommandKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        OnRun(sender, new RoutedEventArgs());
    }
}
