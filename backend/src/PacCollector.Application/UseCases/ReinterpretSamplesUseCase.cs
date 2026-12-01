using PacCollector.Application.Services;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Application.UseCases;

public sealed record ReinterpretSamplesResult(
    int Reviewed,
    int Updated,
    int Unchanged,
    int Skipped,
    // "215003 → 15003 (1 muestra)"
    IReadOnlyList<string> SerialChanges,
    // equipos que quedaron sin muestras y se sacaron del catalogo
    IReadOnlyList<string> RemovedInstruments,
    // equipos que quedaron sin muestras pero se dejaron, porque alguien los edito
    IReadOnlyList<string> EmptyInstrumentsKept,
    // ensayos que, corregidos, quedaron iguales a otro ya guardado: "15003 / TK D7"
    IReadOnlyList<string> RepeatedRuns,
    // por que no se pudo con algunas: "motivo (cantidad)"
    IReadOnlyList<string> SkippedReasons);

// Vuelve a interpretar TODAS las muestras guardadas a partir de sus mensajes
// originales, con los plugins de ahora. Se usa despues de corregir como se lee
// un dato: las muestras que ya estaban quedan con el dato corregido.
//
// Que hace y que no:
//   - actualiza la muestra en la base (conserva su uuid y cuando se recibio)
//   - si una muestra cambia de numero de serie, la pasa al equipo correcto y
//     saca del catalogo al equipo que quedo vacio, salvo que alguien lo haya editado
//   - NO vuelve a escribir los archivos de exportacion ni borra muestras
//   - si un mensaje hoy no se puede interpretar, esa muestra queda como estaba
//
// Se puede correr mas de una vez: la segunda no cambia nada.
public sealed class ReinterpretSamplesUseCase
{
    private const uint BatchSize = 200;

    private readonly IRawMessageStore _rawMessages;
    private readonly IInstrumentRepository _instruments;
    private readonly SampleProcessingService _processing;
    private readonly TimeProvider _time;

    public ReinterpretSamplesUseCase(
        IRawMessageStore rawMessages,
        IInstrumentRepository instruments,
        SampleProcessingService processing,
        TimeProvider time)
    {
        _rawMessages = rawMessages;
        _instruments = instruments;
        _processing = processing;
        _time = time;
    }

    public async Task<ReinterpretSamplesResult> ExecuteAsync(CancellationToken ct = default)
    {
        int reviewed = 0, updated = 0, unchanged = 0, skipped = 0;
        var moves = new Dictionary<(string From, string To), int>();
        var moved = new List<ReinterpretResult>();
        var repeated = new List<string>();
        var reasons = new Dictionary<string, int>(StringComparer.Ordinal);

        long afterId = 0;
        while (true)
        {
            var batch = await _rawMessages.ListByStatusAsync(RawMessageStatus.Processed, afterId, BatchSize, ct);
            if (batch.Count == 0) break;

            foreach (var message in batch)
            {
                ct.ThrowIfCancellationRequested();
                afterId = message.Id;
                reviewed++;

                var result = await _processing.ReinterpretAsync(message, ct);
                switch (result.Outcome)
                {
                    case ReinterpretOutcome.Unchanged:
                        unchanged++;
                        break;
                    case ReinterpretOutcome.Skipped:
                        skipped++;
                        var reason = result.Reason ?? "sin motivo";
                        reasons[reason] = reasons.GetValueOrDefault(reason) + 1;
                        break;
                    default:
                        updated++;
                        if (result.RepeatedRun)
                            repeated.Add($"{result.NewSerial} / {result.SampleIdentifier}");
                        if (result.OldSerial != result.NewSerial)
                        {
                            var key = (result.OldSerial!, result.NewSerial!);
                            moves[key] = moves.GetValueOrDefault(key) + 1;
                            moved.Add(result);
                        }
                        break;
                }
            }
        }

        var (removed, kept) = await FixCatalogAsync(moved, ct);

        return new ReinterpretSamplesResult(
            reviewed, updated, unchanged, skipped,
            moves.Select(m => $"{m.Key.From} → {m.Key.To} ({m.Value} muestra{(m.Value == 1 ? "" : "s")})").ToList(),
            removed,
            kept,
            repeated,
            reasons.Select(r => $"{r.Key} ({r.Value})").ToList());
    }

    // deja el catalogo de acuerdo con las muestras que cambiaron de numero de serie
    private async Task<(List<string> Removed, List<string> Kept)> FixCatalogAsync(
        IReadOnlyList<ReinterpretResult> moved, CancellationToken ct)
    {
        var removed = new List<string>();
        var kept = new List<string>();
        if (moved.Count == 0) return (removed, kept);

        // el equipo al que pasaron las muestras tiene que existir
        foreach (var move in moved.GroupBy(m => m.NewSerial!, StringComparer.Ordinal).Select(g => g.First()))
        {
            if (await _instruments.FindBySerialAsync(move.NewSerial!, ct) is not null) continue;
            var created = Instrument.NewDiscovered(
                AnalyzerSerial.Create(move.NewSerial!), move.AnalyzerType ?? string.Empty, move.SourceIp, _time.GetUtcNow());
            created.Connection = move.Channel switch
            {
                RawMessageChannel.Print => InstrumentConnection.Print,
                RawMessageChannel.Poll => InstrumentConnection.Poll,
                _ => InstrumentConnection.LimsEthernet,
            };
            await _instruments.UpsertOnContactAsync(created, ct);
        }

        var oldSerials = moved.Select(m => m.OldSerial!).Distinct(StringComparer.Ordinal).ToList();
        var newSerials = moved.Select(m => m.NewSerial!).Distinct(StringComparer.Ordinal).ToList();
        foreach (var serial in oldSerials.Concat(newSerials).Distinct(StringComparer.Ordinal))
            await _instruments.RecountSamplesAsync(serial, ct);

        // el equipo viejo, si quedo sin muestras, era solo el numero de serie mal leido
        foreach (var serial in oldSerials.Except(newSerials, StringComparer.Ordinal))
        {
            var instrument = await _instruments.FindBySerialAsync(serial, ct);
            if (instrument is null || instrument.TotalSamples > 0) continue;

            // lo que alguien cargo a mano no se borra
            var edited = instrument.Alias is not null
                         || !string.IsNullOrWhiteSpace(instrument.Notes)
                         || instrument.Connection == InstrumentConnection.Poll;
            if (edited)
            {
                kept.Add(serial);
                continue;
            }
            await _instruments.DeleteAsync(serial, ct);
            removed.Add(serial);
        }
        return (removed, kept);
    }
}
