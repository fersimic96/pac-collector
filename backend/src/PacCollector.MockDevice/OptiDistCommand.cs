using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace PacCollector.MockDevice;

// pac-mock optidist serve: implementa el lado-EQUIPO del OptiDist por TCP.
//   - escucha en un puerto (8825 por defecto)
//   - responde Get PollStatus con un XML de estado
//   - responde Get Result con un XML de resultado
//   - con --new-data, el primer estado anuncia ulNewData=1 y después del
//     resultado vuelve a 0 (igual que el equipo real)
//
// Es solo un simulador de lectura: no implementa ningún comando Set.
internal static class OptiDistCommand
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "--help" or "-h")
        {
            PrintUsage();
            return 0;
        }

        if (args[0] != "serve")
            throw new ArgumentException($"unknown optidist subcommand '{args[0]}'. Try: pac-mock optidist --help");

        var options = ParseOptions(args[1..]);
        return await ServeAsync(options);
    }

    private static OptiDistServeOptions ParseOptions(string[] args)
    {
        var port = 8825;
        var host = "127.0.0.1";
        string? status = null;
        string? result = null;
        var newData = false;
        var once = false;

        var i = 0;
        while (i < args.Length)
        {
            switch (args[i])
            {
                case "--port":
                    port = int.Parse(RequireValue(args, ref i, "--port"));
                    break;
                case "--host":
                    host = RequireValue(args, ref i, "--host");
                    break;
                case "--status":
                    status = RequireValue(args, ref i, "--status");
                    break;
                case "--result":
                    result = RequireValue(args, ref i, "--result");
                    break;
                case "--new-data":
                    newData = true;
                    i++;
                    break;
                case "--once":
                    once = true;
                    i++;
                    break;
                default:
                    throw new ArgumentException($"unknown option '{args[i]}'");
            }
        }

        if (string.IsNullOrEmpty(status))
            throw new ArgumentException("--status is required (path to PollStatus XML)");
        if (string.IsNullOrEmpty(result))
            throw new ArgumentException("--result is required (path to Result XML)");
        if (!File.Exists(status))
            throw new ArgumentException($"status file not found: {status}");
        if (!File.Exists(result))
            throw new ArgumentException($"result file not found: {result}");
        if (port is < 1 or > 65535)
            throw new ArgumentException($"invalid port: {port}");

        var bind = IPAddress.TryParse(host, out var address)
            ? address
            : throw new ArgumentException($"invalid host/IP: {host}");

        return new OptiDistServeOptions(bind, port, status, result, newData, once);
    }

    private static async Task<int> ServeAsync(OptiDistServeOptions options)
    {
        var statusXml = await File.ReadAllTextAsync(options.StatusPath);
        var resultXml = await File.ReadAllTextAsync(options.ResultPath);

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        var listener = new TcpListener(options.BindAddress, options.Port);
        listener.Start();
        Console.WriteLine($"pac-mock optidist: escuchando en {options.BindAddress}:{options.Port}");
        Console.WriteLine($"pac-mock optidist: status={options.StatusPath}");
        Console.WriteLine($"pac-mock optidist: result={options.ResultPath}");
        Console.WriteLine($"pac-mock optidist: new-data={options.NewDataOnStart} once={options.Once}");
        Console.WriteLine("pac-mock optidist: Ctrl+C para cortar");

        try
        {
            while (!cts.IsCancellationRequested)
            {
                using var client = await listener.AcceptTcpClientAsync(cts.Token);
                Console.WriteLine($"pac-mock optidist: cliente conectado desde {client.Client.RemoteEndPoint}");
                await HandleClientAsync(client, statusXml, resultXml, options, cts.Token);
                Console.WriteLine("pac-mock optidist: cliente desconectado");

                if (options.Once)
                    break;
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        finally
        {
            listener.Stop();
        }

        return 0;
    }

    private static async Task HandleClientAsync(
        TcpClient client,
        string statusXml,
        string resultXml,
        OptiDistServeOptions options,
        CancellationToken ct)
    {
        await using var stream = client.GetStream();
        var newData = options.NewDataOnStart;

        while (!ct.IsCancellationRequested)
        {
            var request = await ReadXmlAsync(stream, ct);
            if (request is null)
                return;

            if (request.Contains("<argument>PollStatus</argument>", StringComparison.Ordinal))
            {
                var response = SetNewData(statusXml, newData);
                await WriteXmlAsync(stream, response, ct);
                Console.WriteLine($"pac-mock optidist: PollStatus -> ulNewData={(newData ? 1 : 0)}");
                continue;
            }

            if (request.Contains("<argument>Result</argument>", StringComparison.Ordinal))
            {
                await WriteXmlAsync(stream, resultXml, ct);
                Console.WriteLine("pac-mock optidist: Result -> XML de resultado");
                newData = false;
                continue;
            }

            Console.WriteLine("pac-mock optidist: pedido desconocido, no se responde");
        }
    }

    private static string SetNewData(string statusXml, bool newData)
        => Regex.Replace(
            statusXml,
            "<ulNewData>\\d+</ulNewData>",
            $"<ulNewData>{(newData ? 1 : 0)}</ulNewData>");

    private static async Task WriteXmlAsync(NetworkStream stream, string xml, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(xml);
        await stream.WriteAsync(bytes, ct);
        await stream.FlushAsync(ct);
    }

    private static async Task<string?> ReadXmlAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[4096];
        var text = new StringBuilder();

        while (true)
        {
            var read = await stream.ReadAsync(buffer, ct);
            if (read == 0)
                return null;

            text.Append(Encoding.UTF8.GetString(buffer, 0, read));
            var current = text.ToString();
            // el pedido termina con </Request> y el cierre de la etiqueta del equipo, sea
            // cual sea: asi el mismo simulador sirve para un OptiDist o un OptiFlash
            if (Regex.IsMatch(current, @"</Request>\s*</[A-Za-z0-9_]+>"))
                return current;
        }
    }

    private static string RequireValue(string[] args, ref int i, string flag)
    {
        if (i + 1 >= args.Length)
            throw new ArgumentException($"{flag} requires a value");
        var value = args[i + 1];
        i += 2;
        return value;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("pac-mock optidist serve — simulate an OptiDist equipment over TCP");
        Console.WriteLine();
        Console.WriteLine("USAGE:");
        Console.WriteLine("    pac-mock optidist serve --status FILE --result FILE [options]");
        Console.WriteLine();
        Console.WriteLine("OPTIONS:");
        Console.WriteLine("    --status FILE     PollStatus XML response (required)");
        Console.WriteLine("    --result FILE     Result XML response (required)");
        Console.WriteLine("    --port PORT       TCP port to listen on (default 8825)");
        Console.WriteLine("    --host IP         Bind address (default 127.0.0.1)");
        Console.WriteLine("    --new-data        First PollStatus reports ulNewData=1;");
        Console.WriteLine("                      after a Result it returns to 0");
        Console.WriteLine("    --once            Serve one connection and exit");
        Console.WriteLine();
        Console.WriteLine("EXAMPLE:");
        Console.WriteLine("    pac-mock optidist serve \\");
        Console.WriteLine("      --status tests/PacCollector.Infrastructure.Tests/Fixtures/optidist-status.xml \\");
        Console.WriteLine("      --result tests/PacCollector.Infrastructure.Tests/Fixtures/optidist-result.xml \\");
        Console.WriteLine("      --new-data");
    }
}

internal sealed record OptiDistServeOptions(
    IPAddress BindAddress,
    int Port,
    string StatusPath,
    string ResultPath,
    bool NewDataOnStart,
    bool Once);
