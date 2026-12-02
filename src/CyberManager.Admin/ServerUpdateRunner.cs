using System.Windows;
using CyberManager.Desktop.Api;
using CyberManager.Shared;
using CyberManager.Shared.Dtos;

namespace CyberManager.Admin;

/// <summary>
/// Inicia la actualización del servidor y acompaña al usuario hasta que la nueva
/// versión vuelve a responder. El servidor se reinicia solo; la consola sigue abierta.
/// </summary>
public static class ServerUpdateRunner
{
    private const string StateFailed = "failed";
    private const string StateCompleted = "completed";
    private const string StateRestarting = "restarting";

    public static async Task RunAsync(Window owner, UpdateInfoDto info)
    {
        if (string.IsNullOrWhiteSpace(info.LatestVersion)) return;

        var target = NormalizeVersion(info.LatestVersion);
        var dialog = new UpdateProgressDialog(owner, info.CurrentVersion, info.LatestVersion);
        dialog.Show();

        try
        {
            var status = await App.Api.StartServerUpdateAsync(info.LatestVersion);
            dialog.Apply(status);
        }
        catch (Exception ex)
        {
            // Un 400 significa que el servidor rechazó la actualización (por ejemplo,
            // porque dejó de ser la última publicada). Se muestra el motivo.
            dialog.Fail(ex.Message);
            return;
        }

        var deadline = DateTime.UtcNow.AddMinutes(15);
        var leftServer = false;
        DateTime? oldVersionSince = null;

        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(900);

            ServerUpdateStatusDto? status = null;
            var reachable = true;
            try
            {
                status = await App.Api.ServerUpdateStatusAsync();
            }
            catch
            {
                // Durante el reinicio la API deja de responder.
                reachable = false;
            }

            if (!reachable)
            {
                leftServer = true;
                dialog.SetMessage(L.T("El servidor se está reiniciando..."));
                continue;
            }

            if (status is not null)
            {
                dialog.Apply(status);

                if (status.State == StateFailed)
                {
                    dialog.Fail(status.Error ?? status.Message, status.LogFile);
                    return;
                }

                if (status.State == StateCompleted)
                {
                    dialog.Complete(target);
                    return;
                }

                if (status.State == StateRestarting) leftServer = true;
            }

            if (!leftServer) continue;

            // El servidor ya volvió a responder: la salud pública confirma la versión.
            var health = await TryHealthAsync();
            if (health is not null)
            {
                if (VersionsMatch(health.Version, target))
                {
                    dialog.Complete(target);
                    return;
                }

                // Responde, pero con la versión anterior: el actualizador está a
                // punto de reiniciarlo o restauró el respaldo. Se le da un margen.
                oldVersionSince ??= DateTime.UtcNow;
                if (DateTime.UtcNow - oldVersionSince > TimeSpan.FromSeconds(45))
                {
                    dialog.Fail(L.T("El servidor volvió a estar en línea, pero con la versión anterior. Revise el registro de actualización."));
                    return;
                }

                dialog.SetMessage(L.T("El servidor se está reiniciando..."));
            }
            else
            {
                dialog.SetMessage(L.T("El servidor se está reiniciando..."));
            }
        }

        dialog.Fail(L.T("El servidor no respondió con la nueva versión. Abra la consola de nuevo o revise el registro de actualización."));
    }

    private static async Task<ServerHealthDto?> TryHealthAsync()
    {
        try
        {
            return await App.Api.HealthAsync();
        }
        catch
        {
            return null;
        }
    }

    private static bool VersionsMatch(string? actual, string expected)
        => string.Equals(NormalizeVersion(actual ?? string.Empty), expected,
            StringComparison.OrdinalIgnoreCase);

    private static string NormalizeVersion(string value)
    {
        var text = (value ?? string.Empty).Trim();
        var plus = text.IndexOf('+');
        if (plus >= 0) text = text[..plus];
        return text.TrimStart('v', 'V');
    }
}
