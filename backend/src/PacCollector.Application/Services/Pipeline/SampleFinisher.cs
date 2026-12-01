using System.Security.Cryptography;
using System.Text;
using PacCollector.Domain.Entities;

namespace PacCollector.Application.Services;

// Termina de armar una muestra recien interpretada: la huella del mensaje, un
// identificador si el equipo no mando ninguno y los avisos de lo que le falta.
// La muestra no se modifica: cada paso deja una copia con el dato nuevo.
public static class SampleFinisher
{
    public static Sample Finish(Sample sample, string contentHash)
    {
        sample = sample with { ContentHash = contentHash };
        if (string.IsNullOrWhiteSpace(sample.SampleIdentifier))
            sample = sample with { SampleIdentifier = SynthesizeSampleId(sample) };
        var missing = sample.CompletenessWarnings().Where(w => !sample.Warnings.Contains(w)).ToList();
        if (missing.Count > 0)
            sample = sample with { Warnings = [.. sample.Warnings, .. missing] };
        return sample;
    }

    // la huella (SHA-256, en hexadecimal) de un mensaje tal como llego
    public static string HashOf(ReadOnlySpan<byte> raw) => Convert.ToHexStringLower(SHA256.HashData(raw));

    // identificador para una muestra que llego sin uno. Sale del contenido del
    // mensaje, asi que el mismo mensaje da siempre el mismo identificador.
    private static string SynthesizeSampleId(Sample sample)
    {
        var seed = $"{sample.Serial.AsString}|{sample.StartAt?.ToUnixTimeMilliseconds() ?? 0}|{sample.ContentHash}";
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(seed)));
        return $"auto-{hash[..10]}";
    }
}
