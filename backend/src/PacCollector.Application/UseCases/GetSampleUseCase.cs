using PacCollector.Application.Dtos;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.UseCases;

// devuelve una muestra por su identificador, o null si no existe
public sealed class GetSampleUseCase
{
    private readonly ISampleRepository _samples;

    public GetSampleUseCase(ISampleRepository samples) => _samples = samples;

    public async Task<SampleOutputDto?> ExecuteAsync(string uuid, CancellationToken ct = default)
    {
        var sample = await _samples.FindByUuidAsync(uuid, ct);
        return sample is null ? null : SampleOutputDto.FromEntity(sample);
    }
}
