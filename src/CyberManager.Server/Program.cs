using System.Text;
using System.Text.Json.Serialization;
using CyberManager.Server;
using CyberManager.Server.Data;
using CyberManager.Server.Endpoints;
using CyberManager.Server.Hubs;
using CyberManager.Server.Logging;
using CyberManager.Server.Security;
using CyberManager.Server.Services;
using CyberManager.Shared;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

// El primer inicio solicita elevación (UAC) para abrir el puerto en el Firewall.
// Las tareas programadas ya se ejecutan como SYSTEM y no muestran avisos.
var elevationArgs = args
    .Where(a => !string.Equals(a, "--elevated", StringComparison.OrdinalIgnoreCase))
    .ToArray();

// En la instalación unificada el apphost "CyberManager.exe" es el lanzador:
// al abrirlo con doble clic deja el servidor activo y abre la consola, sin
// intentar enlazar de nuevo el puerto 5080 si ya hay un servidor corriendo.
var isLauncherHost = string.Equals(
    Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? string.Empty),
    "CyberManager", StringComparison.OrdinalIgnoreCase);

if (isLauncherHost && !Launcher.HasConsoleFlag(args) && !Launcher.HasStartServerFlag(args))
{
    Launcher.RunConsoleLauncher(elevationArgs, Elevation.ResolvePort(elevationArgs));
    return;
}

// Modo lanzador único: el servidor queda en segundo plano y se abre la consola.
if (Launcher.HasConsoleFlag(args))
{
    Launcher.RunConsoleLauncher(
        Launcher.RemoveFlag(elevationArgs, Launcher.ConsoleFlag),
        Elevation.ResolvePort(elevationArgs));
    return;
}

// Inicio silencioso solicitado por el instalador: deja el servidor activo sin
// abrir la consola ni duplicar la instancia si ya está respondiendo.
if (Launcher.HasStartServerFlag(args))
{
    Launcher.RunStartServer(
        Launcher.RemoveFlag(elevationArgs, Launcher.StartServerFlag),
        Elevation.ResolvePort(elevationArgs));
    return;
}

if (Elevation.TryElevate(elevationArgs, Elevation.ResolvePort(elevationArgs)))
    return;

// Las opciones internas no forman parte de la configuración de ASP.NET Core.
var launchArgs = elevationArgs
    .Where(a => !Launcher.IsInternalFlag(a))
    .ToArray();

// Los portales se publican con el ejecutable, con independencia del directorio
// de trabajo desde el que se inicie el servidor.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = launchArgs,
    ContentRootPath = AppContext.BaseDirectory,
    WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot")
});

// ---------- Registro persistente (30 días por defecto) ----------
// El servidor suele correr como tarea SYSTEM, sin ventana de consola. Los registros
// se guardan en <servidor>\Logs en modo "append": sobreviven a los reinicios y los
// archivos con más de 30 días se eliminan automáticamente.
var logsFolder = Path.Combine(AppContext.BaseDirectory, "Logs");
var logRetentionDays = builder.Configuration.GetValue<int?>("Server:LogRetentionDays") ?? 30;
builder.Logging.AddProvider(new FileLoggerProvider(logsFolder, logRetentionDays));

// ---------- Base de datos (ruta absoluta junto al ejecutable) ----------
var configured = builder.Configuration.GetConnectionString("Default") ?? "Data Source=cybermanager.db";
var dbFile = configured.Replace("Data Source=", string.Empty).Trim();
if (!Path.IsPathRooted(dbFile))
    dbFile = Path.Combine(AppContext.BaseDirectory, dbFile);
builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite($"Data Source={dbFile}"));

// ---------- Servicios ----------
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CashTerminalContext>();
builder.Services.AddScoped<ExchangeRateService>();
builder.Services.AddScoped<BcvRateService>();
builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<CashService>();
builder.Services.AddScoped<StockService>();
builder.Services.AddScoped<LoyaltyService>();
builder.Services.AddScoped<SaleService>();
builder.Services.AddScoped<SessionService>();
builder.Services.AddScoped<PrepaidService>();
builder.Services.AddScoped<StoreService>();
builder.Services.AddScoped<PinCardService>();
builder.Services.AddScoped<HotspotService>();
builder.Services.AddScoped<PagoMovilService>();

// ---- Control de zona WiFi ----
// Las claves de Data Protection se guardan junto a la base de datos para que la
// contraseña del controlador siga siendo descifrable después de reiniciar o mover
// la instalación. El secreto nunca se escribe en texto plano.
var dataProtectionKeys = Path.Combine(AppContext.BaseDirectory, "keys");
try
{
    Directory.CreateDirectory(dataProtectionKeys);
    var probe = Path.Combine(dataProtectionKeys, ".write-test");
    File.WriteAllText(probe, "ok");
    File.Delete(probe);
}
catch (Exception)
{
    // Si la carpeta del servidor es de solo lectura, las claves van a ProgramData.
    dataProtectionKeys = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "CyberManager", "keys");
    Directory.CreateDirectory(dataProtectionKeys);
}
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeys))
    .SetApplicationName("CyberManager");
builder.Services.AddSingleton<SecretProtector>();
builder.Services.AddSingleton<HotspotProviderFactory>();
builder.Services.AddHttpClient("hotspot", c => c.Timeout = TimeSpan.FromSeconds(12));
builder.Services.AddHostedService<HotspotMaintenanceWorker>();
builder.Services.AddHostedService<CashAutoCloseWorker>();

builder.Services.AddScoped<PrintService>();
builder.Services.AddScoped<InvoiceService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<EmailService>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<WallpaperService>();
builder.Services.AddScoped<PromoVideoService>();
builder.Services.AddScoped<RealtimeService>();
builder.Services.AddScoped<BackupService>();
builder.Services.AddSingleton<UpdateService>();
builder.Services.AddScoped<UpdateReminderService>();
builder.Services.AddSingleton<ServerUpdateService>();
builder.Services.AddScoped<NetworkScanService>();
builder.Services.AddScoped<StationDiscoveryService>();
builder.Services.AddScoped<StationDeletionService>();
builder.Services.AddScoped<TroubleshootService>();
builder.Services.AddSingleton<ClientUpdateService>();
builder.Services.AddSingleton(new DatabaseInfo(dbFile));
builder.Services.AddSingleton<TokenService>();
builder.Services.AddHostedService<StationMonitorService>();
builder.Services.AddHostedService<BackupWorker>();
builder.Services.AddHostedService<BcvRateWorker>();
builder.Services.AddHostedService<ServerDiscoveryService>();
builder.Services.AddHostedService<StationAutoDiscoveryWorker>();

builder.Services.AddSignalR(o =>
    {
        // Las capturas de pantalla del visualizador remoto viajan en base64 y superan el límite de 32 KB.
        o.MaximumReceiveMessageSize = 4 * 1024 * 1024;
    })
    .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddHttpClient("rates", c =>
{
    c.Timeout = TimeSpan.FromSeconds(8);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("CyberManager/1.0");
});

builder.Services.AddHttpClient("github", c =>
{
    c.Timeout = TimeSpan.FromSeconds(12);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("CyberManager/" + AppInfo.Version);
    c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
});

// La descarga del instalador de actualización puede tardar varios minutos en una
// red lenta. No comparte el tiempo de espera corto de la API.
builder.Services.AddHttpClient("update-download", c =>
{
    c.Timeout = TimeSpan.FromMinutes(30);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("CyberManager/" + AppInfo.Version);
});

// ---------- Autenticación ----------
var jwtKey = builder.Configuration["Jwt:Key"]
             ?? throw new InvalidOperationException("Falta Jwt:Key en appsettings.json");
if (jwtKey.Length < 32)
    throw new InvalidOperationException("Jwt:Key debe tener al menos 32 caracteres.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(2)
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(accessToken)
                    && context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                    context.Token = accessToken;
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("Admin", p => p.RequireRole(nameof(UserRole.Admin)));
    // Portal del cliente: token de corta duración emitido desde /api/store/login.
    options.AddPolicy("Customer", p => p.RequireRole("Customer"));
});

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .SetIsOriginAllowed(_ => true)
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));

var port = builder.Configuration.GetValue<int?>("Server:Port") ?? 5080;
builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 128L * 1024 * 1024);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = 120L * 1024 * 1024;
    // Los videos grandes pasan a disco en lugar de acumularse en memoria.
    o.MemoryBufferThreshold = 64 * 1024;
});

var app = builder.Build();

app.Logger.LogInformation("Registros del servidor en {Folder} (retención: {Days} días)",
    logsFolder, logRetentionDays);

// Cualquier fallo no controlado queda escrito en el archivo del día.
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
    app.Logger.LogCritical(e.ExceptionObject as Exception,
        "Excepción no controlada; el servidor se está deteniendo");
TaskScheduler.UnobservedTaskException += (_, e) =>
{
    app.Logger.LogError(e.Exception, "Excepción no observada en una tarea en segundo plano");
    e.SetObserved();
};
app.Lifetime.ApplicationStopping.Register(() =>
    app.Logger.LogInformation("CyberManager Server detenido"));

// ---------- Inicialización ----------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.EnsureCreatedAsync();
    await DbSeeder.EnsureCompatibilityAsync(db,
        scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DbSeeder"));
    await DbSeeder.SeedAsync(db);
}

app.UseMiddleware<ExceptionMiddleware>();
app.UseCors();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();

// ---------- Rutas ----------
app.MapGet("/", (IWebHostEnvironment env) =>
{
    var index = Path.Combine(env.WebRootPath ?? string.Empty, "index.html");
    if (File.Exists(index)) return Results.File(index, "text/html; charset=utf-8");
    return Results.Ok(new
    {
        name = "CyberManager Server",
        version = AppInfo.Version,
        status = "online",
        timeUtc = DateTime.UtcNow
    });
}).AllowAnonymous();

app.MapGet("/store", () => Results.Redirect("/store.html")).AllowAnonymous();
app.MapGet("/hotspot", () => Results.Redirect("/hotspot.html")).AllowAnonymous();

app.MapGet("/api/health", () =>
{
    // La consola muestra esta IP para que el administrador sepa qué dirección
    // debe configurar en los clientes. Se anuncian todas las IPv4 con puerta de
    // enlace: el equipo puede tener adaptadores virtuales además de la LAN.
    var addresses = NetworkIdentity.LocalIPv4Addresses(onlyWithGateway: true);
    if (addresses.Count == 0) addresses = NetworkIdentity.LocalIPv4Addresses();
    var primary = addresses.FirstOrDefault() ?? "127.0.0.1";

    return Results.Ok(new
    {
        status = "ok",
        app = "CyberManager",
        version = AppInfo.Version,
        ipAddress = primary,
        serverUrl = $"http://{primary}:{port}",
        urls = addresses.Select(ip => $"http://{ip}:{port}").ToArray()
    });
}).AllowAnonymous();

app.MapAuthEndpoints();
app.MapUserEndpoints();
app.MapCatalogEndpoints();
app.MapStationEndpoints();
app.MapStationClientEndpoints();
app.MapPrepaidEndpoints();
app.MapOperationEndpoints();
app.MapReportEndpoints();
app.MapNotificationEndpoints();
app.MapWallpaperEndpoints();
app.MapPromoVideoEndpoints();
app.MapWebFilterEndpoints();
app.MapStoreEndpoints();
app.MapHotspotEndpoints();
app.MapIntegrationAdminEndpoints();
app.MapSharedNoteEndpoints();
app.MapPagoMovilEndpoints();
app.MapBackupEndpoints();
app.MapUpdateEndpoints();
app.MapNetworkScanEndpoints();
app.MapClientUpdateEndpoints();
app.MapTroubleshootEndpoints();

app.MapHub<AdminHub>("/hubs/admin");
app.MapHub<AgentHub>("/hubs/agent");
app.MapHub<StationHub>("/hubs/station");

app.Logger.LogInformation("CyberManager Server escuchando en http://0.0.0.0:{Port}", port);
app.Logger.LogInformation("Base de datos: {Db}", dbFile);

// Ctrl+C pide confirmación para no detener el servidor por accidente.
if (Environment.UserInteractive)
{
    var stopping = 0;
    Console.CancelKeyPress += (_, e) =>
    {
        // Una segunda pulsación fuerza la salida si el apagado ordenado se demora.
        if (Interlocked.Exchange(ref stopping, 1) == 1)
        {
            e.Cancel = false;
            return;
        }

        e.Cancel = true;
        var confirmed = true;

        if (!Console.IsInputRedirected && !Console.IsOutputRedirected)
        {
            Console.WriteLine();
            Console.Write("¿Detener el servidor de CyberManager? (s/N): ");
            var answer = Console.ReadLine()?.Trim().ToLowerInvariant();
            confirmed = answer is "s" or "si" or "sí" or "y" or "yes";
        }

        if (!confirmed)
        {
            Interlocked.Exchange(ref stopping, 0);
            Console.WriteLine("El servidor sigue en ejecución.");
            return;
        }

        Console.WriteLine("Deteniendo el servidor...");
        app.Lifetime.StopApplication();
    };
}

app.Run();
