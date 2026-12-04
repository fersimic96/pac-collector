using System.Collections.Concurrent;
using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using PacCollector.Application.Services;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.Tests.Services;

// La cola que baja por detras las muestras que esperan carpeta: un trabajo a la vez
// por equipo, sin perder lo que se pide mientras corre.
public class FolderDeliveryQueueTests
{
    private readonly ISampleRepository _samples = Substitute.For<ISampleRepository>();

    [Fact]
    public async Task ARequest_RunsInTheBackground_AndReturnsAtOnce()
    {
        var release = new TaskCompletionSource();
        var runs = new ConcurrentQueue<string>();
        var queue = new FolderDeliveryQueue(_samples, async (serial, _) =>
        {
            await release.Task;
            runs.Enqueue(serial);
        });

        queue.Request("15003");   // vuelve aunque la bajada todavia no termino

        runs.Should().BeEmpty();
        release.SetResult();
        await queue.WhenIdleAsync();
        runs.Should().Equal("15003");
    }

    [Fact]
    public async Task RequestsWhileOneIsRunning_AddOneMorePass_NeverTwoAtOnce()
    {
        var firstStarted = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var runs = 0;
        var atOnce = 0;
        var maxAtOnce = 0;
        var queue = new FolderDeliveryQueue(_samples, async (_, _) =>
        {
            var now = Interlocked.Increment(ref atOnce);
            maxAtOnce = Math.Max(maxAtOnce, now);
            Interlocked.Increment(ref runs);
            firstStarted.TrySetResult();
            await release.Task;
            Interlocked.Decrement(ref atOnce);
        });

        queue.Request("15003");
        await firstStarted.Task;
        // mientras la primera sigue corriendo llegan tres pedidos mas para el mismo equipo
        queue.Request("15003");
        queue.Request("15003");
        queue.Request("15003");
        release.SetResult();
        await queue.WhenIdleAsync();

        runs.Should().Be(2, "los pedidos que llegan en el medio se juntan en una sola pasada mas");
        maxAtOnce.Should().Be(1, "nunca dos bajadas del mismo equipo a la vez");
    }

    [Fact]
    public async Task DifferentInstruments_DoNotWaitForEachOther()
    {
        var bothStarted = new CountdownEvent(2);
        var release = new TaskCompletionSource();
        var queue = new FolderDeliveryQueue(_samples, async (_, _) =>
        {
            bothStarted.Signal();
            await release.Task;
        });

        queue.Request("15003");
        queue.Request("05593");

        bothStarted.Wait(TimeSpan.FromSeconds(10)).Should().BeTrue("las dos bajadas arrancan sin esperar a que termine la otra");
        release.SetResult();
        await queue.WhenIdleAsync();
    }

    [Fact]
    public async Task ADeliveryThatBlowsUp_DoesNotBreakTheQueue()
    {
        var runs = 0;
        var queue = new FolderDeliveryQueue(_samples, (_, _) =>
        {
            if (Interlocked.Increment(ref runs) == 1) throw new InvalidOperationException("algo inesperado");
            return Task.CompletedTask;
        });

        queue.Request("15003");
        await queue.WhenIdleAsync();
        queue.Request("15003");
        await queue.WhenIdleAsync();

        runs.Should().Be(2, "despues de un error la cola sigue atendiendo pedidos");
    }

    [Fact]
    public async Task RequestAll_AsksForEveryInstrumentThatHasSamplesWaiting()
    {
        _samples.CountAwaitingFolderAsync(Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, int> { ["15003"] = 3, ["23I-0256"] = 1 });
        var runs = new ConcurrentQueue<string>();
        var queue = new FolderDeliveryQueue(_samples, (serial, _) =>
        {
            runs.Enqueue(serial);
            return Task.CompletedTask;
        });

        await queue.RequestAllAsync();
        await queue.WhenIdleAsync();

        runs.Should().BeEquivalentTo(new[] { "15003", "23I-0256" });
    }

    [Fact]
    public async Task RequestAll_DoesNotThrow_WhenTheDatabaseCannotBeRead()
    {
        _samples.CountAwaitingFolderAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("base bloqueada"));
        var queue = new FolderDeliveryQueue(_samples, (_, _) => Task.CompletedTask);

        var ask = () => queue.RequestAllAsync();

        await ask.Should().NotThrowAsync();
        await queue.WhenIdleAsync();
    }
}
