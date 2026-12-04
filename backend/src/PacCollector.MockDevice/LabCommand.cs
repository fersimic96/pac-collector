using PacCollector.MockDevice.Emulation;

namespace PacCollector.MockDevice;

// pac-mock lab: el LABORATORIO EMULADO.
//
// Prende un equipo de cada tipo que PAC Collector sabe recibir y los deja andando.
// Desde el panel (una pagina web) se le pide a cada uno que termine un ensayo, se lo
// apaga o se le simula una falla. Sirve para probar el programa sin ir al laboratorio.
//
// Uso:
//   pac-mock lab [--collector HOST] [--config ARCHIVO.json] [--control-port 5185]
//                [--setup-collector URL] [--emulator-ip IP] [--export-root /export]
//                [--run-all] [--auto SEGUNDOS]
//
//   --collector        donde esta PAC Collector (por defecto 127.0.0.1)
//   --config           archivo con la lista de equipos. Sin el, un equipo de cada tipo.
//   --control-port     puerto del panel. 0 = sin panel.
//   --setup-collector  direccion de la API del programa (por ejemplo http://127.0.0.1:5174).
//                      Deja cargados en el programa todos los equipos emulados.
//                      SOLO para una copia de prueba: cambia la configuracion del programa.
//   --emulator-ip      direccion de este emulador vista desde el programa (se averigua sola)
//   --export-root      carpeta del programa donde se crean las carpetas de salida de cada equipo
//   --run-all          al arrancar, todos los equipos terminan un ensayo
//   --auto N           cada N segundos un equipo termina un ensayo, de a uno por vez
internal static class LabCommand
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length > 0 && args[0] is "--help" or "-h")
        {
            PrintUsage();
            return 0;
        }

        string? configPath = null, collector = null, setupUrl = null, emulatorIp = null;
        var exportRoot = "/export";
        int? controlPort = null;
        var runAll = false;
        var autoSeconds = 0;
        var i = 0;
        while (i < args.Length)
        {
            switch (args[i])
            {
                case "--config": configPath = Value(args, ref i); break;
                case "--collector": collector = Value(args, ref i); break;
                case "--setup-collector": setupUrl = Value(args, ref i); break;
                case "--emulator-ip": emulatorIp = Value(args, ref i); break;
                case "--export-root": exportRoot = Value(args, ref i); break;
                case "--control-port": controlPort = Number(args, ref i, 0, 65535); break;
                case "--auto": autoSeconds = Number(args, ref i, 1, 86400); break;
                case "--run-all": runAll = true; i++; break;
                default: throw new ArgumentException($"opcion desconocida '{args[i]}'. Ver: pac-mock lab --help");
            }
        }

        var config = configPath is null ? LabConfig.Default() : LabConfig.Load(configPath);
        if (collector is not null) config.CollectorHost = collector;
        if (controlPort is not null) config.ControlPort = controlPort.Value;
        // Los nombres de muestra llevan el dia y la hora en que arranco el emulador (EMU041530-0001):
        // asi no se repiten si se lo apaga y se lo vuelve a encender.
        if (config.SamplePrefix == "EMU-") config.SamplePrefix = $"EMU{DateTime.Now:ddHHmm}-";

        var log = new EmulatorLog { Sink = Console.WriteLine };
        await using var lab = new Lab(config, log);
        await lab.StartAsync();

        ControlPanel? panel = null;
        if (config.ControlPort > 0)
        {
            panel = new ControlPanel(lab, config.ControlPort);
            panel.Start();
            Console.WriteLine($"pac-mock lab: panel en http://localhost:{config.ControlPort}/");
        }
        Console.WriteLine($"pac-mock lab: {lab.Instruments.Count} equipos emulados. Programa bajo prueba: {config.CollectorHost}");

        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => stop.Cancel();

        try
        {
            if (setupUrl is not null)
                await CollectorSetup.RunAsync(lab, setupUrl, emulatorIp, exportRoot, stop.Token);

            if (runAll) await lab.FinishRunOnAllAsync(stop.Token);

            if (autoSeconds > 0)
            {
                var next = 0;
                while (!stop.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(autoSeconds), stop.Token);
                    var instrument = lab.Instruments[next++ % lab.Instruments.Count];
                    await lab.FinishRunAsync(instrument.Serial, null, stop.Token);
                }
            }
            else
            {
                await Task.Delay(Timeout.Infinite, stop.Token);
            }
        }
        catch (OperationCanceledException) { /* se pidio cerrar */ }

        if (panel is not null) await panel.DisposeAsync();
        Console.WriteLine("pac-mock lab: cerrado");
        return 0;
    }

    private static string Value(string[] args, ref int i)
    {
        if (i + 1 >= args.Length) throw new ArgumentException($"{args[i]} necesita un valor");
        var value = args[i + 1];
        i += 2;
        return value;
    }

    private static int Number(string[] args, ref int i, int min, int max)
    {
        var flag = args[i];
        var text = Value(args, ref i);
        if (!int.TryParse(text, out var number) || number < min || number > max)
            throw new ArgumentException($"{flag} tiene que ser un numero entre {min} y {max}");
        return number;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("pac-mock lab - laboratorio emulado: un equipo de cada tipo, manejados desde un panel web");
        Console.WriteLine();
        Console.WriteLine("USO:");
        Console.WriteLine("    pac-mock lab [--collector HOST] [--config ARCHIVO.json] [--control-port 5185]");
        Console.WriteLine("                 [--setup-collector URL] [--emulator-ip IP] [--export-root /export]");
        Console.WriteLine("                 [--run-all] [--auto SEGUNDOS]");
        Console.WriteLine();
        Console.WriteLine($"MODELOS: {string.Join(", ", Lab.KnownModels)}");
        Console.WriteLine();
        Console.WriteLine("ARCHIVO DE EQUIPOS (--config), ejemplo:");
        Console.WriteLine("    { \"collectorHost\": \"127.0.0.1\", \"instruments\": [");
        Console.WriteLine("        { \"serial\": \"90101\", \"model\": \"optidist\", \"name\": \"OptiDist emulado\", \"port\": 8825 },");
        Console.WriteLine("        { \"serial\": \"90301\", \"model\": \"optifuel\", \"name\": \"OptiFuel emulado\" } ] }");
    }
}
