using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CyberManager.Shared;
using CyberManager.Shared.Dtos;

namespace CyberManager.Admin.Views;

/// <summary>Resumen del equipo y acciones rápidas sobre la sesión o el sistema.</summary>
public sealed class StationActionsDialog : FormDialog
{
    public string? Action { get; private set; }

    public StationActionsDialog(StationSummaryDto station, decimal exchangeRate,
        bool systemActions = true)
        : base(station.Name, $"Zona: {station.ZoneName ?? "sin zona"}")
    {
        AcceptButton.Content = "Cerrar";
        CancelButton.Visibility = Visibility.Collapsed;

        AddRow("Estado", Labels.StatusName(station.Status));

        if (station.SessionId is int sessionId)
        {
            AddRow("Sesión", $"#{sessionId} · {Labels.SessionTypeName(station.SessionType ?? SessionType.Postpaid)}");
            AddRow("Tiempo transcurrido", $"{station.ElapsedMinutes} min");
            AddRow(station.Overtime ? "Tiempo excedido" : "Tiempo restante",
                station.Overtime ? "Sí" : $"{Math.Max(station.RemainingMinutes, 0)} min");
            AddSeparator();
            AddRow("Total acumulado USD", $"$ {station.CurrentAmount:N2}", highlight: true);
            AddRow("Total acumulado Bs", $"Bs {station.CurrentAmount * exchangeRate:N2}");
        }
        else
        {
            AddRow("Disponibilidad", station.Status == StationStatus.Available
                ? "Listo para iniciar sesión"
                : Labels.StatusName(station.Status));
        }

        AddSeparator();
        Body.Children.Add(new TextBlock
        {
            Text = "ACCIONES RÁPIDAS",
            Style = Style("Label"),
            Margin = new Thickness(0, 2, 0, 6)
        });

        void Choose(string action)
        {
            Action = action;
            DialogResult = true;
            Close();
        }

        var quick = new UniformGrid { Columns = 2, Margin = new Thickness(0) };
        foreach (var item in StationActionCatalog.Visible(station))
        {
            var button = new Button
            {
                Content = item.Text,
                Style = Style(item.Style),
                Margin = new Thickness(4),
                Padding = new Thickness(12, 9, 12, 9)
            };
            button.Click += (_, _) => Choose(item.Action);
            quick.Children.Add(Kit.WithTip(button, item.Tip));
        }

        if (quick.Children.Count > 0)
            Body.Children.Add(quick);

        var groups = StationActionCatalog.MenuGroups(station, systemActions, Choose);
        if (groups.Length > 0)
        {
            Body.Children.Add(new TextBlock
            {
                Text = "MÁS ACCIONES",
                Style = Style("Label"),
                Margin = new Thickness(0, 10, 0, 6)
            });

            var more = Kit.CategoryMenuButton("Gestionar", "GhostButton", groups);
            more.HorizontalAlignment = HorizontalAlignment.Stretch;
            more.Margin = new Thickness(0, 0, 0, 4);
            Body.Children.Add(more);
        }
    }
}
