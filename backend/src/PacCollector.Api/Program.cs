// ══════════════════════════════════════════════════════════════════════════════
// ESTE ARCHIVO ES EL "COMPOSITION ROOT" — el corazón de la Api.
// Se lee de arriba a abajo como una receta:
//   1. importar código          (using)
//   2. inicializar el LOGGER    (Serilog + handlers globales de excepciones)
//   3. crear el "builder"        (preparar los ingredientes)
//   4. resolver dónde van los archivos en disco
//   5. crear los objetos únicos  (singletons de Infrastructure)
//   6. registrarlos en el DI container  (anotar en la lista de la "moza")
//   7. construir la app          (builder.Build)
//   8. configurar y arrancar     (app.Run — se queda vivo para siempre)
// ══════════════════════════════════════════════════════════════════════════════
// LEYENDA — de dónde viene cada palabra:
//   [C#]      = palabra reservada del lenguaje C#
//   [.NET]    = clase/método de Microsoft (viene con el framework)
//   [SERILOG] = clase/método de Serilog (paquete NuGet de logging)
//   [NUESTRO] = código que escribimos nosotros (en este proyecto)
// ══════════════════════════════════════════════════════════════════════════════

// ─── IMPORTACIONES ───────────────────────────────────────────────────────────
// using [C#] = "quiero usar código de este namespace"
// Los que empiezan con "System." son [.NET]. Los que empiezan con "PacCollector." son [NUESTRO].
using Microsoft.AspNetCore.Diagnostics;          // [.NET]    IExceptionHandlerFeature (para el middleware de errores)
using Serilog;                                    // [SERILOG] Log.Xxx() y LoggerConfiguration
using Serilog.Events;                             // [SERILOG] LogEventLevel
using System.Text.Json;                          // [.NET]    serialización JSON
using System.Text.Json.Serialization;            // [.NET]    opciones de serialización (enums, nulls)
using PacCollector.Api;                          // [NUESTRO] OriginGuard
using PacCollector.Api.Endpoints;                // [NUESTRO] los MapXxxEndpoints (las rutas HTTP)
using PacCollector.Application.Services;         // [NUESTRO] SampleProcessingService (el pipeline)
using PacCollector.Application.UseCases;         // [NUESTRO] los casos de uso
using PacCollector.Domain.Ports;                 // [NUESTRO] las interfaces (contratos)
using PacCollector.Domain.Config;
using PacCollector.Infrastructure.Config;        // [NUESTRO] ConfigStore, AppConfig
using PacCollector.Infrastructure.EventBus;      // [NUESTRO] ChannelEventBus
using PacCollector.Infrastructure.Filesystem;    // [NUESTRO] FileWriterImpl, AtomicWriter
using PacCollector.Infrastructure.Hotfolder;     // [NUESTRO] plantillas de exportación a LIMS
using PacCollector.Infrastructure.Network;       // [NUESTRO] UdpServer, TcpServer, ListenerManager
using PacCollector.Infrastructure.Persistence;   // [NUESTRO] JsonInstrumentRepository (solo para importar el archivo viejo)
using PacCollector.Infrastructure.Persistence.Sqlite;   // [NUESTRO] la base de datos y sus repositorios
using PacCollector.Infrastructure.Platform;      // [NUESTRO] HostInfo (datos de la máquina)
using PacCollector.Infrastructure.Plugins;       // [NUESTRO] PluginRegistryImpl, parsers

// ══════════════════════════════════════════════════════════════════════════════
// PASO 2 — INICIALIZAR EL LOGGER (Serilog) Y LOS HANDLERS GLOBALES
// ══════════════════════════════════════════════════════════════════════════════
// Antes de crear la app hay que dejar armado el sistema de logs para que TODO lo
// que pase — incluso una excepción en el arranque, o en un thread suelto — quede
// registrado en un archivo. Sin esto, si la app se muere en producción no hay
// forma de saber por qué.
//
// Los logs se escriben a:
//   Windows:      C:\ProgramData\PacCollector\logs\pac-collector-YYYY-MM-DD.log
//   macOS/Linux:  ~/.local/share/PacCollector/logs/pac-collector-YYYY-MM-DD.log
//
// Rotación DIARIA, retención 30 días (el resto se borra automáticamente).

var logsDir = Path.Combine(ResolveInitialDataDir(), "logs");   // [NUESTRO] función local (definida al final)
Directory.CreateDirectory(logsDir);                             // [.NET]    crea la carpeta si no existe

// las ultimas lineas del registro, en memoria, para la pantalla Logs. Se llenan desde
// el mismo registro de abajo: lo que muestra la pantalla es lo que queda en el archivo.
var activityLog = new InMemoryActivityLog();

Log.Logger = new LoggerConfiguration()                          // [SERILOG] arranca la config del logger global
    .MinimumLevel.Information()                                 // [SERILOG] captura todo lo Information y arriba
    .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)  // [SERILOG] los mensajes de Microsoft.* solo si son Warning+
    .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)  // el "Now listening on..." sí lo queremos
    .Enrich.FromLogContext()                                    // [SERILOG] permite agregar contexto por scope
    .WriteTo.Console()                                          // [SERILOG] sale también por consola (cuando no es servicio)
    .WriteTo.Sink(new PacCollector.Api.ActivityLogSink(activityLog))   // [NUESTRO] y a la pantalla Logs
    .WriteTo.File(                                              // [SERILOG] escribe en archivo con rotación
        Path.Combine(logsDir, "pac-collector-.log"),
        rollingInterval: RollingInterval.Day,                   // rotar por día
        retainedFileCountLimit: 30,                             // conservar los últimos 30 archivos
        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
    .CreateLogger();                                            // [SERILOG] finaliza la config

// Los avisos de lo que se carga al arrancar (una ficha de plugin o una plantilla que se
// saltea por estar mal escrita) van al registro: antes iban a la consola y nadie los veia.
PacCollector.Infrastructure.LoadWarnings.Sink = message => Log.Warning("{Aviso}", message);

// ─── HANDLERS GLOBALES DE EXCEPCIONES ────────────────────────────────────────
// Estos dos handlers capturan excepciones que se escapan de cualquier lado del
// código y no fueron atrapadas por un try/catch. Sin esto, la app se muere
// silenciosamente y no queda rastro.

AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
{
    // [.NET] evento que se dispara cuando una excepción llega hasta arriba de todo
    // sin ser atrapada. Cuando IsTerminating=true, el proceso se va a caer.
    var ex = e.ExceptionObject as Exception;
    Log.Fatal(ex, "Excepcion NO controlada — terminando={IsTerminating}", e.IsTerminating);
    Log.CloseAndFlush();   // fuerza el flush del buffer del logger al archivo antes de morir
};

TaskScheduler.UnobservedTaskException += (sender, e) =>
{
    // [.NET] excepción en un Task async que nadie estaba await-eando (fire-and-forget).
    // Antes de .NET 5 esto tumbaba el proceso; ahora solo se ignora. Nosotros la logueamos.
    Log.Error(e.Exception, "Excepcion en Task no observado (fire-and-forget)");
    e.SetObserved();       // le decimos al runtime que ya la manejamos
};

// ══════════════════════════════════════════════════════════════════════════════
// TODO EL RESTO DEL ARRANQUE VA ADENTRO DE UN try/catch/finally.
// Si algo falla en el startup, se loguea como Fatal y se cierra el logger limpio.
// ══════════════════════════════════════════════════════════════════════════════
try
{
    Log.Information("PAC Collector Api arrancando (pid={Pid}, dataDir={DataDir})",
        Environment.ProcessId, Path.GetDirectoryName(logsDir));

    // ─── PASO 3: CREAR EL BUILDER ────────────────────────────────────────────
    var builder = WebApplication.CreateBuilder(args);
    // └─ builder [NUESTRO] variable  .  WebApplication [.NET] clase  .  CreateBuilder() [.NET] método  .  args [.NET] (argumentos de la terminal)
    //    "builder" es el que arma la app antes de arrancarla. Existe solo durante la preparación.

    // ─── ENGANCHAR SERILOG COMO LOGGER PRINCIPAL ──────────────────────────────
    // Reemplaza el logger default de ASP.NET Core por Serilog para que TODOS
    // los ILogger<T> que se inyecten (en endpoints, servicios, etc.) escriban
    // a los mismos sinks (consola + archivo).
    builder.Host.UseSerilog();   // [SERILOG]

    // ─── DUAL-MODE: servicio de Windows o consola ────────────────────────────
    // dual-mode: con --service corre como Windows Service. Sin args corre standalone Kestrel.
    if (args.Contains("--service"))                  // if [C#]  .  args.Contains() [.NET] método — ¿vino "--service"?
        builder.Host.UseWindowsService();            // builder.Host [.NET]  .  UseWindowsService() [.NET] — modo servicio
    // En qué dirección escucha la API. Por defecto 127.0.0.1 = SOLO esta PC (loopback):
    // nadie desde la red puede entrar, a propósito, porque la API no tiene control de acceso.
    // Se cambia con la variable de entorno PAC_COLLECTOR_HTTP_URL (o "HttpUrl" en la config).
    // Dentro de un contenedor hay que usar 0.0.0.0 y limitar el acceso al publicar el puerto.
    var httpUrl = ResolveHttpUrl(builder.Configuration);
    builder.WebHost.UseUrls(httpUrl);   // UseUrls() [.NET] — le dice a Kestrel en qué URL escuchar

    // ─── PASO 4: RESOLVER LOS PATHS EN DISCO ─────────────────────────────────
    // Primero calcula DÓNDE va cada archivo/carpeta (solo texto, no toca disco todavía).
    // data paths (resueltos contra el directorio del usuario)
    var dataDir = ResolveDataDir(builder.Configuration);
    // └─ ResolveDataDir [NUESTRO] función (definida abajo)  .  builder.Configuration [.NET] (lee appsettings.json / env)
    //    dataDir = carpeta raíz de datos. En Windows: C:\ProgramData\PacCollector
    var dbDir = Path.Combine(dataDir, "db");                                        // Path.Combine [.NET] — solo arma texto
    var recentDir = Path.Combine(dataDir, "recent");
    var configPath = Path.Combine(dataDir, "settings.json");                        // el archivo de configuración
    var instrumentsPath = Path.Combine(dataDir, "instruments.json");               // la tabla de equipos
    var limsPluginsOverrideDir = Path.Combine(dataDir, "plugins", "lims");         // plugins LIMS personalizados
    var printPluginsOverrideDir = Path.Combine(dataDir, "plugins", "print");       // plugins de impresión
    var hotfolderTemplatesOverrideDir = Path.Combine(dataDir, "hotfolder-templates");

    // Ahora sí crea las carpetas en el disco (si ya existen, no hace nada).
    Directory.CreateDirectory(dataDir);                    // Directory [.NET]  .  CreateDirectory() [.NET]
    Directory.CreateDirectory(dbDir);
    Directory.CreateDirectory(recentDir);
    Directory.CreateDirectory(limsPluginsOverrideDir);
    Directory.CreateDirectory(printPluginsOverrideDir);
    Directory.CreateDirectory(hotfolderTemplatesOverrideDir);

    // ─── PASO 5: CREAR LOS OBJETOS ÚNICOS (singletons de Infrastructure) ──────
    // Estos 4 objetos se crean UNA sola vez acá porque necesitan los paths de arriba.
    // "singleton" = existe UNA sola instancia en toda la app, compartida por todos.
    var configStore = ConfigStore.Load(configPath);
    if (configStore.LoadProblem is not null)
        Log.Warning("Configuración: {Problem}", configStore.LoadProblem);
    // └─ configStore [NUESTRO] var  .  ConfigStore [NUESTRO] clase  .  Load() [NUESTRO] método — lee settings.json a memoria
    // la base de datos: mensajes originales, muestras y catálogo de equipos
    var database = SqliteDatabase.Open(Path.Combine(dataDir, "paccollector.db"));
    var instrumentRepo = new SqliteInstrumentRepository(database);
    // si quedó un instruments.json de una versión anterior, sus equipos pasan al catálogo (una sola vez)
    if (File.Exists(instrumentsPath))
    {
        var old = await JsonInstrumentRepository.Load(instrumentsPath).ListAllAsync();
        var imported = await instrumentRepo.ImportMissingAsync(old);
        if (imported > 0) Log.Information("Catálogo: {Count} equipo(s) importados desde instruments.json", imported);
    }
    var pluginRegistry = PluginRegistryImpl.LoadBuiltin(limsPluginsOverrideDir, printPluginsOverrideDir);
    // └─ PluginRegistryImpl [NUESTRO]  .  LoadBuiltin() [NUESTRO] — carga los parsers de equipos
    var eventBus = new ChannelEventBus();
    // └─ new [C#] (crear objeto)  .  ChannelEventBus [NUESTRO] — el bus de eventos (pub/sub para el WebSocket)

    // ─── PASO 6: REGISTRAR TODO EN EL DI CONTAINER ───────────────────────────
    // builder.Services [.NET] = la "lista de la moza": qué objetos existen y cómo darlos.
    // AddSingleton [.NET] = "creá UNO solo y dáselo a todo el que lo pida".
    // Los < > [C#] = genéricos: le decís QUÉ TIPO estás registrando.
    //
    // PATRÓN CLAVE: se registra la INTERFAZ apuntando a la IMPLEMENTACIÓN.
    //   AddSingleton<IInstrumentRepository>(instrumentRepo)
    //               └── el contrato (Domain) ──┘   └── quién lo cumple (Infrastructure)
    //   Así, cuando un UseCase pide "IInstrumentRepository", la moza le da "instrumentRepo".
    //   El UseCase nunca sabe que abajo hay un JSON.

    // Cada objeto se registra SOLO por su contrato: nadie fuera de este archivo
    // conoce las clases concretas de Infrastructure.
    builder.Services.AddSingleton<IConfigStore>(configStore);                   // contrato → configuración en settings.json
    builder.Services.AddSingleton<IInstrumentRepository>(instrumentRepo);       // contrato → catálogo de equipos en la base
    builder.Services.AddSingleton<IPluginRegistry>(pluginRegistry);            // contrato → registry de plugins
    builder.Services.AddSingleton<IEventBus>(eventBus);                        // el lado que publica avisos
    builder.Services.AddSingleton<IEventSubscriber>(eventBus);                 // el lado que los escucha (mismo objeto)
    builder.Services.AddSingleton<ISampleRepository>(new SqliteSampleRepository(database));   // las muestras, en la base
    builder.Services.AddSingleton<IRawMessageStore>(new SqliteRawMessageStore(database));    // cada mensaje tal como llegó

    // hotfolder templates: embedded built-in + override en disco.
    // Override es tolerante a JSON malo (skip + log), no rompe boot.
    var hotfolderTemplates = HotfolderTemplateLoader.LoadAll(hotfolderTemplatesOverrideDir)
        .ToDictionary(t => t.Name, StringComparer.Ordinal);
    // └─ HotfolderTemplateLoader [NUESTRO]  .  LoadAll() [NUESTRO]  .  ToDictionary() [.NET] (arma un diccionario nombre→plantilla)

    builder.Services.AddSingleton<IFileWriter>(sp =>
        new FileWriterImpl(dbDir, recentDir, sp.GetRequiredService<IConfigStore>(), hotfolderTemplates,
            sp.GetRequiredService<IInstrumentRepository>()));
    // └─ otra fábrica: "sp" = el service provider (la moza misma).
    //    sp.GetRequiredService<IConfigStore>() [.NET] = "traeme la configuración que ya registré arriba".

    // limpieza de carpetas: temporales huérfanos, histórico vencido y copias de mensajes no
    // reconocidos. Corre al arrancar y cada seis horas.
    builder.Services.AddSingleton(sp => new StorageMaintenance(
        dbDir, recentDir, sp.GetRequiredService<IConfigStore>(), sp.GetRequiredService<TimeProvider>(),
        msg => Log.Information("[archivos] {Message}", msg)));
    builder.Services.AddHostedService<StorageMaintenanceService>();

    // plugins del usuario: dónde se guardan y cómo se revisan antes de guardarlos
    builder.Services.AddSingleton<IPluginStorage>(new FilePluginStorage(limsPluginsOverrideDir, printPluginsOverrideDir));
    builder.Services.AddSingleton<IPluginSpecValidator, PluginSpecValidator>();
    builder.Services.AddSingleton<IFolderProbe, FolderProbe>();     // mira si una carpeta existe, sin tocarla
    builder.Services.AddSingleton<IHostInfo, HostInfo>();           // datos de la máquina (plataforma, placas de red)
    builder.Services.AddSingleton<IActivityLog>(activityLog);      // las últimas líneas del registro, para la pantalla Logs
    builder.Services.AddSingleton(TimeProvider.System);            // [.NET] el reloj, para poder reemplazarlo en los tests

    // ─── registrar los servicios de Application (use cases + el pipeline) ─────
    // Estos NO reciben objetos ya creados: solo el TIPO. La moza sabe construirlos sola,
    // porque sus dependencias (repos, eventBus, etc.) ya están registradas arriba.
    // AVISAN QUE EL CU EXISTE 
    builder.Services.AddSingleton<SampleProcessingService>();     // el pipeline (corazón)
    builder.Services.AddSingleton<HandleBeaconUseCase>();         // procesa el beacon UDP
    builder.Services.AddSingleton<MarkInstrumentSeenUseCase>();   // un equipo abrió una conexión: sigue vivo
    builder.Services.AddSingleton<ListActivityUseCase>();         // las últimas líneas del registro
    builder.Services.AddSingleton<ReceiveSampleUseCase>();        // recibe muestra LIMS
    builder.Services.AddSingleton<ReceivePrintUseCase>();         // recibe muestra por impresión
    builder.Services.AddSingleton<ReceivePollResultUseCase>();    // recibe un resultado pedido a un equipo
    builder.Services.AddSingleton<ListInstrumentsUseCase>();      // lista equipos
    builder.Services.AddSingleton<ListSamplesUseCase>();          // lista muestras
    builder.Services.AddSingleton<UpdateInstrumentAliasUseCase>();// renombra un equipo
    builder.Services.AddSingleton<SaveInstrumentUseCase>();       // alta manual y datos de catálogo de un equipo
    builder.Services.AddSingleton<DeliverWaitingSamplesUseCase>(); // baja a la carpeta de un equipo las muestras que la esperaban
    builder.Services.AddSingleton(sp => new FolderDeliveryQueue(   // ...y la cola que lo corre por detrás, un equipo a la vez
        sp.GetRequiredService<ISampleRepository>(), sp.GetRequiredService<DeliverWaitingSamplesUseCase>()));
    builder.Services.AddSingleton<RetryExportsUseCase>();         // reintenta las exportaciones pendientes
    builder.Services.AddSingleton<ReinterpretSamplesUseCase>();   // vuelve a interpretar las muestras guardadas
    builder.Services.AddSingleton<ListRawMessagesUseCase>();      // últimos mensajes recibidos y qué pasó con cada uno
    builder.Services.AddSingleton<GetRawMessageContentUseCase>(); // el contenido original de un mensaje
    builder.Services.AddSingleton<GetSampleUseCase>();            // devuelve una muestra
    builder.Services.AddSingleton<GetConfigUseCase>();            // lee la configuración
    builder.Services.AddSingleton<UpdateConfigUseCase>();         // valida, guarda y reinicia la recepción si hace falta
    builder.Services.AddSingleton<SetInstrumentRouteUseCase>();   // cambia la ruta de exportación de un equipo
    builder.Services.AddSingleton<GetServerStatusUseCase>();      // estado para la barra superior
    builder.Services.AddSingleton<StartReceptionUseCase>();       // arranca la recepción (red o impresión)
    builder.Services.AddSingleton<StopReceptionUseCase>();        // la detiene
    builder.Services.AddSingleton<AutoStartReceptionUseCase>();   // lo que arranca solo al iniciar
    builder.Services.AddSingleton<PluginChangeGate>();            // candado compartido por los tres de abajo
    builder.Services.AddSingleton<ListPluginsUseCase>();          // lista plugins
    builder.Services.AddSingleton<ListInstrumentTypesUseCase>();  // cómo se muestra cada tipo de equipo
    builder.Services.AddSingleton<SetPluginEnabledUseCase>();     // habilita o deshabilita un plugin
    builder.Services.AddSingleton<RestorePluginStateUseCase>();   // al iniciar: vuelve a deshabilitar los que estaban deshabilitados
    builder.Services.AddSingleton<UploadPluginUseCase>();         // sube un plugin
    builder.Services.AddSingleton<DeletePluginUseCase>();         // borra un plugin del usuario
    builder.Services.AddSingleton<ReloadPluginsUseCase>();        // recarga los plugins
    builder.Services.AddSingleton<GetNetworkInfoUseCase>();       // direcciones y placas de red

    // ── la recepción: quien arranca/para los servidores UDP, TCP y de impresión ──
    // Se registra por su contrato IListenerControl. El "log" va a Serilog, así los
    // eventos de red quedan en el archivo de logs.
    builder.Services.AddSingleton<IListenerControl>(sp => new ListenerManager(
        sp.GetRequiredService<IConfigStore>(),           // la config
        sp.GetRequiredService<HandleBeaconUseCase>(),    // qué hacer con el beacon
        sp.GetRequiredService<ReceiveSampleUseCase>(),   // qué hacer con una muestra LIMS
        sp.GetRequiredService<ReceivePrintUseCase>(),    // qué hacer con una impresión
        sp.GetRequiredService<ReceivePollResultUseCase>(),   // qué hacer con un resultado pedido al equipo
        sp.GetRequiredService<IInstrumentRepository>(),  // el catálogo: de ahí salen los equipos a consultar
        log: PacCollector.Api.ActivityLogging.WriteNet,          // [SERILOG] a dónde registrar la red, con su nivel
        host: sp.GetRequiredService<IHostInfo>(),                // las direcciones de esta máquina
        markSeen: sp.GetRequiredService<MarkInstrumentSeenUseCase>()));   // cada conexión cuenta como señal de vida

    // ─── configuración de cómo se serializa el JSON hacia el frontend ────────
    // camelCase para propiedades + snake_case para enums (matchea convención del frontend React)
    // NO ignorar nulls: el frontend espera que todos los campos opcionales estén presentes con null
    builder.Services.ConfigureHttpJsonOptions(opt =>       // ConfigureHttpJsonOptions [.NET]
    {
        opt.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;        // [.NET] "IbpValue" → "ibpValue"
        opt.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;       // [.NET] nunca omitir campos null
        opt.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower)); // [.NET] enums como texto snake_case
    });

    // No se habilita CORS: la pantalla la sirve este mismo programa, así que sus
    // pedidos son del mismo origen. Antes se aceptaba cualquier origen.

    // ─── PASO 7: CONSTRUIR LA APP ────────────────────────────────────────────
    var app = builder.Build();
    // └─ app [NUESTRO] var  .  builder.Build() [.NET] — termina la preparación y crea la app real.
    //    A partir de acá "builder" ya no se usa: nació "app" y es lo que corre.

    // ─── MIDDLEWARE DE EXCEPCIONES HTTP ──────────────────────────────────────
    // Cuando un endpoint tira una excepción sin atrapar, este middleware la
    // captura, la loguea con Serilog, y devuelve al cliente un JSON 500 uniforme
    // en vez de exponer stack traces al frontend.
    // IMPORTANTE: tiene que ir ANTES de UseCors/UseWebSockets/rutas para que
    // capture todo lo que pase adelante.
    app.UseExceptionHandler(errorApp => errorApp.Run(async ctx =>
    {
        var feature = ctx.Features.Get<IExceptionHandlerFeature>();   // [.NET] la excepción real
        var ex = feature?.Error;
        Log.Error(ex, "Excepcion HTTP no controlada en {Method} {Path}",
            ctx.Request.Method, ctx.Request.Path);
        ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
        ctx.Response.ContentType = "application/json";
        await ctx.Response.WriteAsJsonAsync(new
        {
            error = "internal_server_error",
            message = "El servidor tuvo un error interno. Ver logs en pac-collector-YYYY-MM-DD.log"
        });
    }));

    // [SERILOG] registra los pedidos HTTP. Las lecturas que salen bien no se escriben: la
    // pantalla hace varias cada pocos segundos y llenaban el registro. Sí se escriben los
    // cambios (POST, PUT…) y todo lo que falla.
    app.UseSerilogRequestLogging(options => options.GetLevel = (ctx, _, ex) =>
        ex is not null || ctx.Response.StatusCode >= 500 ? LogEventLevel.Error
        : HttpMethods.IsGet(ctx.Request.Method) && ctx.Response.StatusCode < 400 ? LogEventLevel.Debug
        : LogEventLevel.Information);
    // Solo se aceptan pedidos que vienen de la propia pantalla. Un navegador manda
    // el encabezado Origin cuando el pedido sale de OTRA página: si ese origen no
    // es el mismo sitio que sirve la API, se rechaza. Así una página cualquiera
    // abierta en esta PC no puede leer ni cambiar nada de PAC Collector.
    app.Use(async (ctx, next) =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api") && !OriginGuard.IsAllowed(ctx.Request))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsJsonAsync(new { errors = new[] { "pedido desde otro origen: no permitido" } });
            return;
        }
        await next();
    });
    app.UseWebSockets();    // app.UseWebSockets() [.NET] — habilita conexiones WebSocket (eventos en vivo)

    // ─── SERVIR EL FRONTEND REACT (los archivos de wwwroot/) ─────────────────
    // OJO — bug histórico (v0.2.1): en single-file publish, AppContext.BaseDirectory
    // apunta a una carpeta TEMPORAL, NO donde está el .exe. Por eso usamos
    // Environment.ProcessPath para encontrar la carpeta real del ejecutable.
    var exeDir = Path.GetDirectoryName(Environment.ProcessPath ?? typeof(Program).Assembly.Location)
        ?? AppContext.BaseDirectory;
    // └─ Environment.ProcessPath [.NET] = path real del .exe en ejecución
    //    ?? [C#] = "si eso es null, usá lo otro"  .  AppContext.BaseDirectory [.NET] = último fallback
    var wwwroot = Path.Combine(exeDir, "wwwroot");
    if (Directory.Exists(wwwroot))          // Directory.Exists [.NET] — ¿está la carpeta del frontend?
    {
        var fileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(wwwroot); // [.NET]
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fileProvider });  // [.NET] sirve index.html en "/"
        app.UseStaticFiles(new StaticFileOptions { FileProvider = fileProvider });     // [.NET] sirve JS/CSS/imágenes
        Log.Information("Sirviendo frontend desde {Wwwroot}", wwwroot);
    }
    else
    {
        Log.Warning("Carpeta wwwroot NO encontrada en {Wwwroot} — la UI estara en blanco", wwwroot);
    }

    // ─── ARRANCAR LOS SERVIDORES DE RED (si la config lo pide) ───────────────
    // Acá es donde la Api empieza a ESCUCHAR a los equipos PAC (UDP :3000, TCP :9980).
    // lo que le pasa a cada mensaje (guardado, repetido, no reconocido, fallido) queda en el registro
    PacCollector.Api.ActivityLogging.StartEventLog(
        app.Services.GetRequiredService<IEventSubscriber>(), app.Lifetime.ApplicationStopping);

    // antes de empezar a recibir: exportar lo que quedó guardado sin exportar en la corrida anterior
    var retried = await app.Services.GetRequiredService<RetryExportsUseCase>().ExecuteAsync();
    if (retried.Tried > 0)
        Log.Information("Exportaciones pendientes: {Tried} intentadas, {Exported} hechas, {Failing} siguen fallando",
            retried.Tried, retried.Exported, retried.StillFailing);
    // ese reintento también pide, por detrás, que bajen a la carpeta de su equipo las muestras que
    // quedaron esperándola o que fallaron en la corrida anterior. Cuando termina queda en el registro.

    // al cerrar el programa: dejar de aceptar conexiones y ESPERAR a que terminen las que
    // estaban en curso, para no dejar una muestra guardada a medias
    app.Lifetime.ApplicationStopping.Register(() =>
    {
        Log.Information("Deteniendo la recepción…");
        app.Services.GetRequiredService<IListenerControl>().StopAll();
        // si se estaban bajando muestras a una carpeta, se espera un momento a que termine la que está en curso
        app.Services.GetRequiredService<FolderDeliveryQueue>().WhenIdleAsync().Wait(TimeSpan.FromSeconds(5));
        Log.Information("Recepción detenida");
    });

    app.Services.GetRequiredService<RestorePluginStateUseCase>().Execute();   // plugins que estaban deshabilitados
    app.Services.GetRequiredService<AutoStartReceptionUseCase>().Execute();   // arranca red e impresión según la config

    // ─── PASO 8 (parte a): REGISTRAR LAS RUTAS HTTP ──────────────────────────
    // Cada MapXxxEndpoints [NUESTRO] es un extension method que registra su grupo de rutas.
    app.MapHealthEndpoints();       // GET /api/health
    app.MapSampleEndpoints();       // /api/samples...
    app.MapMessageEndpoints();      // /api/messages... (mensajes originales)
    app.MapInstrumentEndpoints();   // /api/instruments...
    app.MapPluginEndpoints();       // /api/plugins...
    app.MapConfigEndpoints();       // /api/config...
    app.MapListenerEndpoints();     // /api/listeners... (arrancar/parar red desde la UI)
    app.MapNetworkEndpoints();      // /api/network...
    app.MapSystemEndpoints();       // /api/system...
    app.MapWebSocketEndpoints();    // /api/events — avisos en vivo al frontend

    Log.Information("Api lista — escuchando en {HttpUrl}", httpUrl);

    // ─── PASO 8 (parte b): ARRANCAR Y QUEDARSE VIVO ──────────────────────────
    app.Run();
    // └─ app.Run() [.NET] — arranca Kestrel y BLOQUEA acá para siempre, escuchando requests.
    //    El programa no pasa de esta línea hasta que alguien lo cierra (Ctrl+C o matar el proceso).
}
catch (Exception ex)
{
    // Cualquier excepción NO manejada durante el arranque termina acá.
    // La logueamos como Fatal y re-lanzamos para que el proceso muera con exit code != 0.
    Log.Fatal(ex, "Api fallo al arrancar");
    throw;
}
finally
{
    // SIEMPRE al salir (crash o cierre limpio), forzar el flush del logger.
    // Sin esto, los últimos mensajes en el buffer se pierden.
    Log.CloseAndFlush();
}

// ─── FUNCIÓN LOCAL: ¿dónde guardar los datos? ────────────────────────────────
// static [C#] = función que no depende de ningún objeto.  IConfiguration [.NET] = acceso a la config.
static string ResolveDataDir(IConfiguration config)
{
    var fromConfig = config["DataDir"];                          // ¿hay un override "DataDir" en la config?
    if (!string.IsNullOrWhiteSpace(fromConfig)) return fromConfig; // string.IsNullOrWhiteSpace [.NET] — si lo hay, usarlo
    return DataDirFromEnvironment() ?? DefaultDataDir();
}

// ─── FUNCIÓN LOCAL: dataDir inicial (para el logger, antes que exista el builder) ──
// Solo mira env var + OS. No lee appsettings.json porque todavía no hay builder.
// En 99% de los casos coincide con lo que resuelve ResolveDataDir después.
static string ResolveInitialDataDir()
{
    return DataDirFromEnvironment() ?? DefaultDataDir();
}

// la carpeta de datos se puede fijar con PAC_COLLECTOR_DATA_DIR (o DataDir)
static string? DataDirFromEnvironment()
{
    foreach (var name in new[] { "PAC_COLLECTOR_DATA_DIR", "DataDir" })
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (!string.IsNullOrWhiteSpace(value)) return value;
    }
    return null;
}

static string ResolveHttpUrl(IConfiguration config)
{
    var fromEnv = Environment.GetEnvironmentVariable("PAC_COLLECTOR_HTTP_URL");
    if (!string.IsNullOrWhiteSpace(fromEnv)) return fromEnv;
    var fromConfig = config["HttpUrl"];
    if (!string.IsNullOrWhiteSpace(fromConfig)) return fromConfig;
    return "http://127.0.0.1:5174";
}

// ─── FUNCIÓN LOCAL: path default (según SO) ──────────────────────────────────
static string DefaultDataDir()
{
    var basePath = OperatingSystem.IsWindows()                   // OperatingSystem.IsWindows() [.NET]
        ? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)   // Windows → C:\ProgramData
        : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);   // Mac/Linux → ~/.local/share
    // └─ el ?  :  es el "operador ternario" [C#] = un if/else en una línea (condición ? siEsCierto : siEsFalso)
    return Path.Combine(basePath, "PacCollector");
}

// ─── truco para los tests ────────────────────────────────────────────────────
// partial class [C#] — expone la clase Program (que es implícita en top-level statements)
// para que WebApplicationFactory<Program> pueda arrancar la Api en los tests de integración.
public partial class Program { }
