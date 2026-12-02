using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CyberManager.Shared;
using CyberManager.Shared.Dtos;

namespace CyberManager.Admin;

/// <summary>
/// Ventana de avance que se muestra mientras el servidor descarga, verifica e
/// instala la nueva versión. No se puede cerrar hasta que el proceso termina.
/// </summary>
public sealed class UpdateProgressDialog : Window
{
    private readonly TextBlock _detail;
    private readonly ProgressBar _bar;
    private readonly Button _close;
    private bool _finished;

    public UpdateProgressDialog(Window owner, string currentVersion, string targetVersion)
    {
        var work = SystemParameters.WorkArea;

        Title = L.T("Actualización del servidor");
        Width = Math.Min(520, Math.Max(380, work.Width - 80));
        SizeToContent = SizeToContent.Height;
        MaxHeight = Math.Max(320, work.Height - 80);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Owner = owner;
        Background = (Brush)Application.Current.FindResource("BgBrush");

        var card = new Border
        {
            Style = (Style)Application.Current.FindResource("Card"),
            Margin = new Thickness(18)
        };

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = L.T("Actualizando el servidor"),
            Style = (Style)Application.Current.FindResource("H2")
        });

        stack.Children.Add(new TextBlock
        {
            Text = $"{L.T("Versión instalada:")} {currentVersion}  →  {L.T("Nueva versión:")} {targetVersion}",
            Style = (Style)Application.Current.FindResource("Muted"),
            Margin = new Thickness(0, 6, 0, 12),
            TextWrapping = TextWrapping.Wrap
        });

        _detail = new TextBlock
        {
            Text = L.T("Preparando la actualización..."),
            Foreground = (Brush)Application.Current.FindResource("TextBrush"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        stack.Children.Add(_detail);

        _bar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Height = 10,
            Foreground = (Brush)Application.Current.FindResource("AccentBrush"),
            Background = (Brush)Application.Current.FindResource("GridLineBrush"),
            BorderThickness = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 14)
        };
        stack.Children.Add(_bar);

        stack.Children.Add(new TextBlock
        {
            Text = L.T("La base de datos, la caja y las sesiones se conservan. Las estaciones se reconectarán automáticamente cuando el servidor vuelva a estar en línea."),
            Style = (Style)Application.Current.FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Margin = new Thickness(0, 0, 0, 12)
        });

        _close = new Button
        {
            Content = L.T("Cerrar"),
            Style = (Style)Application.Current.FindResource("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Right,
            Visibility = Visibility.Collapsed
        };
        _close.Click += (_, _) =>
        {
            _finished = true;
            Close();
        };
        stack.Children.Add(_close);

        Closing += (_, e) =>
        {
            if (!_finished) e.Cancel = true;
        };

        card.Child = stack;
        Content = card;
    }

    /// <summary>Refleja el estado que informa el servidor.</summary>
    public void Apply(ServerUpdateStatusDto status)
    {
        _bar.Value = Math.Clamp(status.Progress, 0, 100);
        if (!string.IsNullOrWhiteSpace(status.Message)) _detail.Text = status.Message;
    }

    /// <summary>Muestra un avance genérico cuando la API todavía no responde.</summary>
    public void SetMessage(string message)
    {
        _detail.Text = message;
        _bar.Value = Math.Max(_bar.Value, 90);
    }

    public void Complete(string version)
    {
        _finished = true;
        _bar.Value = 100;
        _detail.Foreground = (Brush)Application.Current.FindResource("SuccessBrush");
        _detail.Text = $"{L.T("Servidor actualizado a la versión")} {version}. " +
                       L.T("La consola se reconectará automáticamente.");
        _close.Visibility = Visibility.Visible;
    }

    public void Fail(string message, string? logFile = null)
    {
        _finished = true;
        _detail.Foreground = (Brush)Application.Current.FindResource("DangerBrush");
        _detail.Text = logFile is null
            ? message
            : $"{message}{Environment.NewLine}{L.T("Registro:")} {logFile}";
        _close.Visibility = Visibility.Visible;
    }
}
