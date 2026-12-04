using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using PacCollector.Domain.Ports;
using PacCollector.Infrastructure.Network;
using PacCollector.Infrastructure.Platform;
using Serilog;
using Serilog.Events;

namespace PacCollector.Api.Tests;

// B4 (hallazgo 8.1): un solo registro, con nivel, que tambien ve la pantalla Logs
public class ActivityLogTests
{
    // un registro armado igual que el del programa, pero propio de cada test
    private static (Serilog.ILogger Logger, InMemoryActivityLog Activity) NewLog()
    {
        var activity = new InMemoryActivityLog();
        var logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.Sink(new ActivityLogSink(activity))
            .CreateLogger();
        return (logger, activity);
    }

    [Fact]
    public void WhatHappensToEachMessage_IsWrittenToTheLog_WithItsLevel()
    {
        var (logger, activity) = NewLog();

        ActivityLogging.Write(new DomainEvent.SampleReceived("u-1", "15003", "TK D7", 136.4, 397.2), logger);
        ActivityLogging.Write(new DomainEvent.SampleDuplicateSkipped("15003", "TK D7"), logger);
        ActivityLogging.Write(new DomainEvent.UnknownPayloadReceived("OptiXYZ", "192.168.1.120", 73, "no plugin", ""), logger);
        ActivityLogging.Write(new DomainEvent.PluginParseFailed("OptiPMD", "missing AnalyzerSerialNumber"), logger);
        ActivityLogging.Write(new DomainEvent.PersistenceFailed("write_artifacts", "2125", "GO-101", "disco lleno"), logger);

        var lines = activity.ListAfter(0, 100);
        lines.Select(l => l.Level).Should().Equal("ok", "info", "warn", "error", "error");
        lines[0].Text.Should().Be("Muestra TK D7 del equipo 15003: guardada");
        lines[3].Text.Should().Contain("No se pudo interpretar").And.Contain("missing AnalyzerSerialNumber");
        lines[4].Text.Should().Contain("write_artifacts").And.Contain("disco lleno").And.Contain("2125");
    }

    [Fact]
    public void WhenTheSamplesThatWereWaiting_GoDownToTheirFolder_ItIsWritten()
    {
        var (logger, activity) = NewLog();

        ActivityLogging.Write(new DomainEvent.FolderDeliveryFinished("15003", 3, 0, 0, null), logger);
        ActivityLogging.Write(new DomainEvent.PersistenceFailed("write_folder", "15003", "D2", "write hot folder: sin permiso"), logger);
        ActivityLogging.Write(new DomainEvent.FolderDeliveryFinished("15003", 1, 1, 2, "write hot folder: sin permiso"), logger);

        var lines = activity.ListAfter(0, 100);
        lines.Select(l => l.Level).Should().Equal("ok", "error", "warn");
        lines[0].Text.Should().Be("Carpeta destino del equipo 15003: se bajaron 3 muestras que esperaban");
        lines[1].Text.Should().Contain("write_folder").And.Contain("15003").And.Contain("D2").And.Contain("sin permiso");
        lines[2].Text.Should().Contain("15003").And.Contain("se cortó por una falla").And.Contain("sin permiso").And.Contain("Siguen esperando 2");
    }

    [Fact]
    public void ThePeriodicBeacon_IsNotWritten()
    {
        var (logger, activity) = NewLog();

        ActivityLogging.Write(new DomainEvent.BeaconReceived("192.168.1.17", DateTimeOffset.UtcNow), logger);

        activity.ListAfter(0, 100).Should().BeEmpty("llega cada pocos segundos por equipo y llenaba el registro");
    }

    [Fact]
    public void AnError_KeepsItsDetail()
    {
        var (logger, activity) = NewLog();

        logger.Error(new IOException("disco lleno"), "No se pudo escribir {File}", "master.csv");

        var line = activity.ListAfter(0, 100).Single();
        line.Level.Should().Be("error");
        line.Text.Should().Be("No se pudo escribir master.csv");
        line.Detail.Should().Be("IOException: disco lleno");
    }

    [Fact]
    public void TheScreensOwnRequests_AreNotActivity()
    {
        var (logger, activity) = NewLog();
        var requests = logger.ForContext("SourceContext", "Serilog.AspNetCore.RequestLoggingMiddleware");

        requests.Information("HTTP {Method} {Path} responded {Status}", "PUT", "/api/instruments/15003", 200);
        requests.Error("HTTP {Method} {Path} responded {Status}", "GET", "/api/samples/x", 500);

        activity.ListAfter(0, 100).Select(l => l.Level).Should().Equal(new[] { "error" }, "un pedido que falla sí interesa");
    }

    [Theory]
    [InlineData(NetLogLevel.Debug, LogEventLevel.Debug)]
    [InlineData(NetLogLevel.Info, LogEventLevel.Information)]
    [InlineData(NetLogLevel.Warn, LogEventLevel.Warning)]
    [InlineData(NetLogLevel.Error, LogEventLevel.Error)]
    public void NetworkLines_KeepTheirLevel(NetLogLevel level, LogEventLevel expected)
        => ActivityLogging.ToSerilog(level).Should().Be(expected);
}

public class ActivityEndpointTests : IClassFixture<ApiFixture>
{
    private readonly ApiFixture _fixture;
    public ActivityEndpointTests(ApiFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task TheLogsScreen_CanAskForTheActivity()
    {
        var response = await _fixture.CreateClient().GetAsync("/api/activity?after=0&limit=50");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var lines = await response.Content.ReadFromJsonAsync<JsonElement>();
        lines.ValueKind.Should().Be(JsonValueKind.Array);
        foreach (var line in lines.EnumerateArray())
        {
            line.GetProperty("id").GetInt64().Should().BeGreaterThan(0);
            line.GetProperty("level").GetString().Should().BeOneOf("info", "ok", "warn", "error");
            line.GetProperty("text").GetString().Should().NotBeNull();
            line.TryGetProperty("at", out _).Should().BeTrue();
            line.TryGetProperty("detail", out _).Should().BeTrue();
        }
    }

    [Fact]
    public async Task TheScreen_CanTellIfTheProgramRunsInsideDocker()
    {
        var env = await _fixture.CreateClient().GetFromJsonAsync<JsonElement>("/api/network/environment");

        env.GetProperty("platform").GetString().Should().BeOneOf("windows", "linux", "macos", "unknown");
        env.GetProperty("inContainer").ValueKind.Should().BeOneOf(JsonValueKind.True, JsonValueKind.False);
    }

    [Fact]
    public async Task EachInstrument_SaysIfItsAddressIsAvailable()
    {
        var client = _fixture.CreateClient();
        (await client.PutAsJsonAsync("/api/instruments/B6-1", new { analyzerType = "OptiDist", connection = "poll", ip = "192.168.1.113" }))
            .IsSuccessStatusCode.Should().BeTrue();

        var list = await client.GetFromJsonAsync<JsonElement>("/api/instruments");

        var mine = list.EnumerateArray().Single(i => i.GetProperty("serial").GetString() == "B6-1");
        mine.GetProperty("addressUnavailable").GetBoolean().Should().BeFalse();
        mine.GetProperty("lastIp").GetString().Should().Be("192.168.1.113");
    }
}
