using FluentAssertions;
using Microsoft.AspNetCore.Http;
using PacCollector.Infrastructure.Platform;
using Serilog;
using Serilog.Events;

namespace PacCollector.Api.Tests;

// Con que nivel queda anotado cada pedido de la pantalla al backend. Lo que
// importa: un pedido que la pantalla cancelo no es una falla.
public class RequestLogLevelTests
{
    private static HttpContext Request(string method, int status, bool cancelledByTheScreen = false)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Method = method;
        ctx.Request.Path = "/api/samples/search";
        ctx.Response.StatusCode = status;
        if (cancelledByTheScreen)
        {
            var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            ctx.RequestAborted = cancelled.Token;
        }
        return ctx;
    }

    [Fact]
    public void ARequestTheScreenCancelled_IsNotAnError()
    {
        // la pantalla lanza una busqueda nueva y cancela la anterior: el backend la corta
        var ctx = Request("POST", 200, cancelledByTheScreen: true);

        RequestLogLevel.For(ctx, new TaskCanceledException()).Should().Be(LogEventLevel.Debug);
        RequestLogLevel.For(ctx, new OperationCanceledException()).Should().Be(LogEventLevel.Debug);
    }

    [Fact]
    public void ARequestTheScreenCancelled_DoesNotReachTheLogsScreen()
    {
        // un registro armado igual que el del programa: nivel minimo "informacion"
        var activity = new InMemoryActivityLog();
        var logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.Sink(new ActivityLogSink(activity))
            .CreateLogger();
        var ctx = Request("POST", 200, cancelledByTheScreen: true);
        var ex = new TaskCanceledException();

        logger.Write(RequestLogLevel.For(ctx, ex), ex, "HTTP {Method} {Path} responded {Status}", "POST", "/api/samples/search", 500);

        activity.ListAfter(0, 100).Should().BeEmpty("antes dejaba una linea roja que no era una falla real");
    }

    [Fact]
    public void ACancellation_IsStillAnError_WhenItWasNotTheScreen()
    {
        // la operacion se corto, pero el pedido seguia en pie: algo fallo del lado del backend
        var ctx = Request("POST", 200);

        RequestLogLevel.For(ctx, new TaskCanceledException()).Should().Be(LogEventLevel.Error);
    }

    [Fact]
    public void ARealFailure_IsAnError_EvenIfTheScreenGaveUp()
    {
        RequestLogLevel.For(Request("POST", 200, cancelledByTheScreen: true), new IOException("disco lleno"))
            .Should().Be(LogEventLevel.Error);
        RequestLogLevel.For(Request("POST", 200), new InvalidOperationException("algo se rompio"))
            .Should().Be(LogEventLevel.Error);
        RequestLogLevel.For(Request("GET", 500), null).Should().Be(LogEventLevel.Error);
    }

    [Fact]
    public void TheRest_StaysAsItWas()
    {
        // una lectura que sale bien no se escribe: la pantalla hace varias cada pocos segundos
        RequestLogLevel.For(Request("GET", 200), null).Should().Be(LogEventLevel.Debug);
        // una lectura rechazada, y cualquier cambio, si
        RequestLogLevel.For(Request("GET", 404), null).Should().Be(LogEventLevel.Information);
        RequestLogLevel.For(Request("POST", 200), null).Should().Be(LogEventLevel.Information);
        RequestLogLevel.For(Request("PATCH", 204), null).Should().Be(LogEventLevel.Information);
        RequestLogLevel.For(Request("PUT", 400), null).Should().Be(LogEventLevel.Information);
    }
}
