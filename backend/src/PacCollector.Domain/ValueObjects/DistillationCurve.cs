using PacCollector.Domain.Errors;

namespace PacCollector.Domain.ValueObjects;

public sealed record CurvePoint(double PctRecovered, double TemperatureC);

public sealed class DistillationCurve
{
    private readonly List<CurvePoint> _points;

    private DistillationCurve(List<CurvePoint> points) => _points = points;

    public static DistillationCurve Create(IEnumerable<CurvePoint> points)
    {
        var list = points.ToList();
        foreach (var p in list)
        {
            if (p.PctRecovered < 0.0 || p.PctRecovered > 100.0)
                throw new InvalidCurvePointException($"pct_recovered out of range: {p.PctRecovered}");
        }
        list.Sort((a, b) => a.PctRecovered.CompareTo(b.PctRecovered));
        return new DistillationCurve(list);
    }

    // arma la curva con los puntos validos y devuelve cuantos se descartaron.
    // Un punto fuera de rango ya no vacia la curva entera.
    public static DistillationCurve CreateSkippingInvalid(IEnumerable<CurvePoint> points, out int skipped)
    {
        var all = points.ToList();
        var valid = all
            .Where(p => p.PctRecovered is >= 0.0 and <= 100.0 && double.IsFinite(p.TemperatureC))
            .ToList();
        skipped = all.Count - valid.Count;
        return Create(valid);
    }

    public static DistillationCurve Empty() => new(new List<CurvePoint>());

    public IReadOnlyList<CurvePoint> Points => _points;
    public bool IsEmpty => _points.Count == 0;
    public int Count => _points.Count;
}
