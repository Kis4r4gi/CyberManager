using System.Windows;
using CyberManager.Shared;
using CyberManager.Shared.Dtos;

namespace CyberManager.Admin.Views;

/// <summary>
/// Catálogo único de acciones de una estación. Se usa tanto en los botones
/// rápidos de la tarjeta del tablero como en el menú «Gestionar» y en el
/// resumen de la estación, para que no falte ninguna acción.
/// </summary>
public static class StationActionCatalog
{
    public sealed record ActionItem(string Text, string Action, bool Danger = false);

    public sealed record QuickAction(string Text, string Action, string Style, string Tip);

    public sealed record Category(string Name, ActionItem[] Items);

    /// <summary>Acciones que permanecen siempre visibles para acceso inmediato.</summary>
    public static IReadOnlyList<QuickAction> Visible(StationSummaryDto station)
    {
        // «Venta» está disponible en todo momento: sin sesión abre el punto de
        // venta para elegir cliente o vender a «Cliente ocasional»; con sesión
        // activa carga la sesión para agregar productos aunque no tenga cliente.
        var sale = new QuickAction("Agregar productos", "addsale", "PrimaryButton",
            "Abre el punto de venta para seleccionar el cliente o vender a un cliente ocasional.");

        if (station.SessionId is null)
        {
            return station.Status == StationStatus.Maintenance
                ? new[] { sale }
                : new[]
                {
                    new QuickAction("Iniciar sesión", "start", "PrimaryButton",
                        "Inicia una sesión en el equipo."),
                    sale
                };
        }

        return new[]
        {
            sale,
            new QuickAction("Cobrar y cerrar", "stop", "SuccessButton",
                "Cobra el total acumulado y cierra la sesión.")
        };
    }

    /// <summary>Todas las acciones disponibles, agrupadas por categorías.</summary>
    public static IReadOnlyList<Category> Categories(StationSummaryDto station, bool systemActions)
    {
        var groups = new List<Category>();

        var session = new List<ActionItem>();
        if (station.SessionId is null)
        {
            if (station.Status != StationStatus.Maintenance)
                session.Add(new ActionItem("Iniciar sesión", "start"));
        }
        else
        {
            session.Add(new ActionItem("Cobrar y cerrar", "stop"));
            session.Add(new ActionItem("Extender tiempo", "extend"));
            session.Add(new ActionItem(
                station.Status == StationStatus.Paused ? "Reanudar tiempo" : "Pausar tiempo", "pause"));
            session.Add(new ActionItem("Transferir a otro PC", "transfer"));
            session.Add(new ActionItem("Agregar productos / servicios", "addsale"));
        }

        if (session.Count > 0)
            groups.Add(new Category("Sesión y venta", session.ToArray()));

        if (systemActions)
        {
            groups.Add(new Category("Pantalla y actualización", new[]
            {
                new ActionItem("Ver pantalla remota", "screen"),
                new ActionItem("Actualizar cliente", "updateclient")
            }));

            var equipment = new List<ActionItem>();
            if (station.Status == StationStatus.Offline)
                equipment.Add(new ActionItem("Encender equipo (WoL)", "wake"));
            equipment.Add(new ActionItem(
                station.Status == StationStatus.Maintenance
                    ? "Quitar mantenimiento" : "Poner en mantenimiento", "maintenance"));
            equipment.Add(new ActionItem("Bloquear equipo", "lock"));
            equipment.Add(new ActionItem("Enviar mensaje", "message"));
            groups.Add(new Category("Equipo", equipment.ToArray()));

            groups.Add(new Category("Entrada y visualización", new[]
            {
                new ActionItem("Control de volumen", "volume"),
                new ActionItem("Silenciar", "mute"),
                new ActionItem("Activar sonido", "unmute"),
                new ActionItem("Apagar monitor", "monitoroff"),
                new ActionItem("Encender monitor", "monitoron"),
                new ActionItem("Bloquear teclado y mouse", "lockinput"),
                new ActionItem("Desbloquear entrada", "unlockinput"),
                new ActionItem("Cerrar programa", "killprocess")
            }));

            groups.Add(new Category("Apagado y reinicio", new[]
            {
                new ActionItem("Apagar equipo", "shutdown", true),
                new ActionItem("Reiniciar equipo", "restart", true),
                new ActionItem("Cerrar sesión Windows", "logoff", true)
            }));
        }

        return groups;
    }

    /// <summary>
    /// Construye los grupos del menú desplegable excluyendo las acciones que ya
    /// están visibles como botones rápidos, para ahorrar espacio sin perder ninguna.
    /// </summary>
    public static (string Category, (string Text, Action Click, bool Danger)[] Items)[] MenuGroups(
        StationSummaryDto station, bool systemActions, Action<string> choose)
    {
        var visible = Visible(station).Select(v => v.Action).ToHashSet(StringComparer.Ordinal);

        return Categories(station, systemActions)
            .Select(group => (
                Category: group.Name,
                Items: group.Items
                    .Where(item => !visible.Contains(item.Action))
                    .Select(item => (item.Text, (Action)(() => choose(item.Action)), item.Danger))
                    .ToArray()))
            .Where(group => group.Items.Length > 0)
            .ToArray();
    }
}
