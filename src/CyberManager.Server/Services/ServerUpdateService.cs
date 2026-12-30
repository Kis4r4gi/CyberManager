using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using CyberManager.Shared;
using CyberManager.Shared.Dtos;

namespace CyberManager.Server.Services;

/// <summary>
/// Descarga el paquete de actualización publicado en GitHub, verifica su SHA-256,
/// lo extrae y entrega el relevo a <c>actualizar-servidor.ps1</c>, que reemplaza los
/// binarios y reinicia el servidor sin tocar la base, la configuración ni los respaldos.
/// </summary>
public sealed class ServerUpdateService
{
    public const string StateIdle = "idle";
    public const string StateDownloading = "downloading";
    public const string StateVerifying = "verifying";
    public const string StateExtracting = "extracting";
    public const string StateRestarting = "restarting";
    public const string StateCompleted = "completed";
    public const string StateFailed = "failed";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IHttpClientFactory _http;
    private readonly UpdateService _updates;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ServerUpdateService> _log;
    private readonly string _root;
    private readonly string _appDir;
    private readonly string _serverDir;
    private readonly object _gate = new();

    private ServerUpdateStatusDto _status = new(
        StateIdle, 0, "No hay una actualización en curso.", null, null, DateTime.UtcNow);
    private bool _running;
    private string? _version;
    private DateTime _resultWrittenUtc = DateTime.MinValue;

    public ServerUpdateService(
        IHttpClientFactory http,
        UpdateService updates,
        IHostApplicationLifetime lifetime,
        IConfiguration configuration,
        ILogger<ServerUpdateService> log)
    {
        _http = http;
        _updates = updates;
        _lifetime = lifetime;
        _configuration = configuration;
        _log = log;

        _serverDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
        _appDir = Directory.GetParent(_serverDir)?.FullName ?? _serverDir;
        _root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "CyberManager", "Updates");

        LoadLastResult();
    }

    /// <summary>Carpeta donde se guardan las descargas y el resultado de la última actualización.</summary>
    public string UpdatesFolder => _root;

    public ServerUpdateStatusDto GetStatus()
    {
        // El actualizador escribe el resultado cuando el nuevo servidor ya responde,
        // es decir, después de que este proceso leyó el archivo al iniciar. Se
        // vuelve a leer mientras no haya una actualización en curso.
        if (!_running) ReloadResultIfChanged();

        lock (_gate) return _status;
    }

    /// <summary>
    /// Inicia la descarga e instalación en segundo plano. Devuelve de inmediato el
    /// estado inicial; la consola consulta el avance con <see cref="GetStatus"/>.
    /// </summary>
    public ServerUpdateStatusDto StartManual(string sourceZip)
    {
        if (string.IsNullOrWhiteSpace(sourceZip) || !File.Exists(sourceZip))
            throw new InvalidOperationException("No se encontró el archivo ZIP seleccionado.");

        lock (_gate)
        {
            if (_running)
                throw new InvalidOperationException("Ya hay una actualización del servidor en curso.");

            _running = true;
            _version = null;
            _status = new ServerUpdateStatusDto(
                StateExtracting, 1, "Validando el paquete ZIP seleccionado...", null, null,
                DateTime.UtcNow);
        }

        _ = Task.Run(() => RunManualAsync(sourceZip));
        return GetStatus();
    }

    public ServerUpdateStatusDto Start(string version)
    {
        var normalized = UpdateService.ParseVersion(version)?.ToString(3)
                         ?? throw new InvalidOperationException("La versión indicada no es válida.");

        lock (_gate)
        {
            if (_running)
                throw new InvalidOperationException("Ya hay una actualización del servidor en curso.");

            _running = true;
            _version = normalized;
            _status = new ServerUpdateStatusDto(
                StateDownloading, 0, "Preparando la actualización...", normalized, null,
                DateTime.UtcNow);
        }

        _ = Task.Run(() => RunAsync(normalized));
        return GetStatus();
    }

    private void RunManualAsync(string sourceZip)
    {
        string? zipPath = null;
        string? stageDir = null;

        try
        {
            Directory.CreateDirectory(_root);

            if (!File.Exists(Path.Combine(_appDir, "Server", "CyberManager.Server.exe")) ||
                !Directory.Exists(Path.Combine(_appDir, "scripts")))
                throw new InvalidOperationException(
                    "Esta instalación no tiene la estructura esperada (carpetas Server y scripts).");

            var safeZipName = "manual-" + SafeName(Path.GetFileNameWithoutExtension(sourceZip)) + ".zip";
            zipPath = Path.Combine(_root, safeZipName);
            File.Copy(sourceZip, zipPath, overwrite: true);

            stageDir = Path.Combine(_root, "manual-stage-" + Guid.NewGuid().ToString("N"));
            if (Directory.Exists(stageDir)) Directory.Delete(stageDir, recursive: true);

            Report(StateVerifying, 15, "Verificando el archivo ZIP seleccionado...");
            ZipFile.ExtractToDirectory(zipPath, stageDir, overwriteFiles: true);

            var packageInfo = ReadPackageInfo(stageDir);
            if (packageInfo is null)
                throw new InvalidDataException("El paquete no contiene update.json válido.");

            var normalized = UpdateService.ParseVersion(packageInfo.Version)?.ToString(3)
                             ?? throw new InvalidDataException("update.json contiene una versión inválida.");

            var stagedServer = Path.Combine(stageDir, "Server", "CyberManager.Server.exe");
            var stagedScript = Path.Combine(stageDir, "Scripts", "actualizar-servidor.ps1");
            if (!File.Exists(stagedServer) || !File.Exists(stagedScript))
                throw new InvalidDataException(
                    "El paquete no contiene Server/CyberManager.Server.exe o Scripts/actualizar-servidor.ps1.");

            lock (_gate)
            {
                _version = normalized;
                _status = new ServerUpdateStatusDto(
                    StateExtracting, 97, "El paquete válido está listo para instalar.", normalized,
                    null, DateTime.UtcNow);
            }

            Report(StateRestarting, 100, "El servidor se reiniciará con la versión " + normalized + "...");
            var port = _configuration.GetValue<int?>("Server:Port") ?? 5080;
            LaunchUpdater(stagedScript, stageDir, zipPath, normalized, port);

            _log.LogInformation("Actualización manual {Version} preparada desde {Zip}", normalized, sourceZip);

            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
                _lifetime.StopApplication();
            });
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "No se pudo preparar una actualización manual");
            Fail(ex.Message);
        }
    }

    private async Task RunAsync(string version)
    {
        string? zipPath = null;
        string? stageDir = null;

        try
        {
            Directory.CreateDirectory(_root);

            if (!File.Exists(Path.Combine(_appDir, "Server", "CyberManager.Server.exe")) ||
                !Directory.Exists(Path.Combine(_appDir, "scripts")))
                throw new InvalidOperationException(
                    "Esta instalación no tiene la estructura esperada (carpetas Server y scripts). " +
                    "Use el instalador para actualizarla.");

            Report(StateDownloading, 0, "Consultando la versión publicada en GitHub...");
            var snapshot = await _updates.GetSnapshotAsync(force: true, CancellationToken.None);
            var release = snapshot.Release;
            if (release is null)
                throw new InvalidOperationException("GitHub no informó una versión publicada.");

            if (!string.Equals(release.Version, version, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"La versión {version} ya no es la última publicada ({release.Version}).");

            var asset = UpdateService.FindUpdateAsset(release);
            if (asset is null)
                throw new InvalidOperationException(
                    $"La versión {version} no incluye un paquete de actualización para " +
                    $"la arquitectura {UpdateService.CurrentArchitecture ?? "desconocida"}.");

            if (!UpdateService.HasVerifiableDigest(asset))
                throw new InvalidOperationException(
                    "El paquete publicado no incluye el SHA-256 necesario para verificar la descarga.");

            if (!Uri.TryCreate(asset.Url, UriKind.Absolute, out var downloadUri) ||
                downloadUri.Scheme != Uri.UriSchemeHttps ||
                !IsGithubHost(downloadUri.Host))
                throw new InvalidOperationException("La dirección del paquete no pertenece a GitHub.");

            var fileName = Path.GetFileName(asset.Name);
            if (string.IsNullOrWhiteSpace(fileName))
                throw new InvalidOperationException("El nombre del paquete publicado no es válido.");

            zipPath = Path.Combine(_root, fileName);
            stageDir = Path.Combine(_root, $"stage-{SafeName(version)}");

            if (File.Exists(zipPath)) File.Delete(zipPath);
            if (Directory.Exists(stageDir)) Directory.Delete(stageDir, recursive: true);

            Report(StateDownloading, 1,
                $"Descargando la actualización {version} ({FormatSize(asset.Size)})...");

            await DownloadAsync(asset.Url, zipPath, asset.Size, CancellationToken.None);

            Report(StateVerifying, 95, "Verificando la integridad del archivo...");
            var actualHash = await ComputeSha256Async(zipPath);
            var expectedHash = asset.Digest!["sha256:".Length..].Trim();
            if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(
                    "El archivo descargado no coincide con el SHA-256 publicado en GitHub.");

            Report(StateExtracting, 97, "Preparando los archivos de la nueva versión...");
            ZipFile.ExtractToDirectory(zipPath, stageDir, overwriteFiles: true);

            var packageInfo = ReadPackageInfo(stageDir);
            if (packageInfo is null ||
                !string.Equals(packageInfo.Version, version, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("El paquete descargado no corresponde a la versión solicitada.");

            var stagedServer = Path.Combine(stageDir, "Server", "CyberManager.Server.exe");
            var stagedScript = Path.Combine(stageDir, "Scripts", "actualizar-servidor.ps1");
            if (!File.Exists(stagedServer) || !File.Exists(stagedScript))
                throw new InvalidDataException(
                    "El paquete no contiene el servidor o el script de actualización.");

            var port = _configuration.GetValue<int?>("Server:Port") ?? 5080;
            LaunchUpdater(stagedScript, stageDir, zipPath, version, port);

            Report(StateRestarting, 100,
                "Archivos listos. El servidor se reiniciará en unos segundos...");

            _log.LogInformation(
                "Actualización {Version} descargada y verificada. El actualizador reiniciará el servidor.",
                version);

            // Se espera un instante para que la respuesta HTTP llegue a la consola.
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
                _lifetime.StopApplication();
            });
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "No se pudo preparar la actualización del servidor a {Version}.", version);
            Fail(ex.Message);
        }
    }

    /// <summary>
    /// Lanza PowerShell sin ventana. El script espera a que el servidor termine,
    /// reemplaza los binarios y arranca de nuevo la tarea programada.
    /// </summary>
    private void LaunchUpdater(string script, string stageDir, string zipPath, string version, int port)
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var powershell = Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!File.Exists(powershell))
            throw new FileNotFoundException("No se encontró Windows PowerShell.", powershell);

        var start = new ProcessStartInfo(powershell)
        {
            WorkingDirectory = _root,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-ExecutionPolicy");
        start.ArgumentList.Add("Bypass");
        start.ArgumentList.Add("-File");
        start.ArgumentList.Add(script);
        start.ArgumentList.Add("-AppDir");
        start.ArgumentList.Add(_appDir);
        start.ArgumentList.Add("-StageDir");
        start.ArgumentList.Add(stageDir);
        start.ArgumentList.Add("-ZipPath");
        start.ArgumentList.Add(zipPath);
        start.ArgumentList.Add("-Version");
        start.ArgumentList.Add(version);
        start.ArgumentList.Add("-Port");
        start.ArgumentList.Add(port.ToString(CultureInfo.InvariantCulture));

        _ = Process.Start(start)
            ?? throw new InvalidOperationException("No se pudo iniciar el actualizador del servidor.");
    }

    private async Task DownloadAsync(string url, string destination, long expectedSize, CancellationToken ct)
    {
        using var client = _http.CreateClient("update-download");
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? expectedSize;
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        await using var target = new FileStream(
            destination, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        var buffer = new byte[81920];
        long received = 0;
        var lastReport = DateTime.UtcNow;

        while (true)
        {
            var read = await source.ReadAsync(buffer, ct);
            if (read == 0) break;

            await target.WriteAsync(buffer.AsMemory(0, read), ct);
            received += read;

            var now = DateTime.UtcNow;
            if (now - lastReport >= TimeSpan.FromMilliseconds(300))
            {
                var percent = total > 0 ? (int)Math.Clamp(received * 90 / total, 1, 94) : 1;
                Report(StateDownloading, percent,
                    $"Descargando la actualización... {FormatSize(received)} de {FormatSize(total)}");
                lastReport = now;
            }
        }

        if (total > 0 && received != total)
            throw new IOException(
                $"La descarga quedó incompleta ({FormatSize(received)} de {FormatSize(total)}).");
    }

    private static async Task<string> ComputeSha256Async(string file)
    {
        await using var stream = new FileStream(
            file, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        using var sha = SHA256.Create();
        var hash = await sha.ComputeHashAsync(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static UpdatePackageInfo? ReadPackageInfo(string stageDir)
    {
        var file = Path.Combine(stageDir, "update.json");
        if (!File.Exists(file)) return null;

        try
        {
            return JsonSerializer.Deserialize<UpdatePackageInfo>(File.ReadAllText(file), Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void Report(string state, int progress, string message)
    {
        lock (_gate)
        {
            _status = new ServerUpdateStatusDto(
                state, Math.Clamp(progress, 0, 100), message, _version, null, DateTime.UtcNow);
        }
    }

    private void Fail(string message)
    {
        lock (_gate)
        {
            _status = new ServerUpdateStatusDto(
                StateFailed, 0, message, _version, message, DateTime.UtcNow);
            _running = false;
        }
    }

    /// <summary>Vuelve a leer el resultado si el actualizador lo reescribió.</summary>
    private void ReloadResultIfChanged()
    {
        try
        {
            var file = Path.Combine(_root, "last-update.json");
            var written = File.Exists(file) ? File.GetLastWriteTimeUtc(file) : DateTime.MinValue;
            if (written == _resultWrittenUtc) return;

            _resultWrittenUtc = written;
            if (written == DateTime.MinValue) return;

            LoadLastResult();
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "No se pudo comprobar el resultado de la última actualización.");
        }
    }

    /// <summary>Recupera el resultado que dejó el actualizador antes de reiniciar el servidor.</summary>
    private void LoadLastResult()
    {
        try
        {
            var file = Path.Combine(_root, "last-update.json");
            if (!File.Exists(file)) return;

            _resultWrittenUtc = File.GetLastWriteTimeUtc(file);

            var result = JsonSerializer.Deserialize<LastUpdateFile>(File.ReadAllText(file), Json);
            if (result is null || string.IsNullOrWhiteSpace(result.State)) return;

            var state = result.State.Trim().ToLowerInvariant();
            if (state is not (StateCompleted or StateFailed)) return;

            var message = string.IsNullOrWhiteSpace(result.Message)
                ? state == StateCompleted ? "El servidor se actualizó correctamente." : "La actualización falló."
                : result.Message!;

            lock (_gate)
            {
                _status = new ServerUpdateStatusDto(
                    state,
                    state == StateCompleted ? 100 : 0,
                    message,
                    result.Version,
                    state == StateFailed ? message : null,
                    result.UpdatedUtc == default ? DateTime.UtcNow : result.UpdatedUtc,
                    result.LogFile);
            }
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "No se pudo leer el resultado de la última actualización.");
        }
    }

    private static bool IsGithubHost(string host)
        => host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
           host.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase) ||
           host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);

    private static string SafeName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(value.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "0 MB";
        var mb = bytes / 1024d / 1024d;
        return mb >= 1 ? $"{mb:N1} MB" : $"{bytes / 1024d:N0} KB";
    }

    private sealed class UpdatePackageInfo
    {
        public string? Version { get; set; }
        public string? Architecture { get; set; }
        public DateTime CreatedUtc { get; set; }
    }

    private sealed class LastUpdateFile
    {
        public string? State { get; set; }
        public string? Version { get; set; }
        public string? Message { get; set; }
        public string? LogFile { get; set; }
        public DateTime UpdatedUtc { get; set; }
    }
}
