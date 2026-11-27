using System.Runtime.CompilerServices;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Infrastructure.Tests;

// Los equipos mandan la hora de su reloj, sin zona, y el programa le pone la zona
// de la maquina. Para que estos tests den lo mismo en cualquier maquina, la zona
// se fija en UTC antes de correr.
internal static class FixedClockZone
{
    [ModuleInitializer]
    internal static void Init() => InstrumentClock.Zone = TimeZoneInfo.Utc;
}
