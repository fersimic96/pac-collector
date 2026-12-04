using FluentAssertions;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Domain.Tests.ValueObjects;

public class InstrumentClockTests
{
    [Fact]
    public void TheTimeOfTheInstrument_IsLocalTime_NotUtc()
    {
        var previous = InstrumentClock.Zone;
        try
        {
            // hora de Argentina: tres horas menos que UTC
            InstrumentClock.Zone = TimeZoneInfo.CreateCustomTimeZone("ar", TimeSpan.FromHours(-3), "ar", "ar");

            var instant = InstrumentClock.ToInstant(new DateTime(2026, 11, 20, 10, 0, 0));

            instant.Offset.Should().Be(TimeSpan.FromHours(-3));
            instant.DateTime.Should().Be(new DateTime(2026, 11, 20, 10, 0, 0), "se conserva la hora que marco el equipo");
            instant.UtcDateTime.Should().Be(new DateTime(2026, 11, 20, 13, 0, 0),
                "las 10:00 del laboratorio son las 13:00 UTC; antes quedaba como 10:00 UTC");
        }
        finally { InstrumentClock.Zone = previous; }
    }
}
