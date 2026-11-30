using PacCollector.Domain.Corrections;

namespace PacCollector.Domain.Ports;

// contrato para leer y guardar las reglas de correccion. Cada guardado es una
// version nueva: las anteriores no se pisan, para poder saber que factor estaba
// vigente cada dia. La implementacion (donde se guardan) vive en Infrastructure.
public interface ICorrectionRuleStore
{
    // Las reglas vigentes de ese tipo de equipo, o null si no tiene. Se consulta por
    // cada muestra que llega, asi que no va a la base cada vez.
    CorrectionRuleSet? Current(string analyzerType);

    // las reglas vigentes de todos los tipos de equipo que tienen
    IReadOnlyList<CorrectionRuleSet> ListCurrent();

    // guarda las reglas como una version nueva y devuelve lo guardado, con su
    // numero de version y la fecha
    Task<CorrectionRuleSet> SaveAsync(CorrectionRuleSet rules, CancellationToken ct = default);

    // todas las versiones de ese tipo de equipo, de la mas nueva a la mas vieja
    Task<IReadOnlyList<CorrectionRuleSet>> HistoryAsync(string analyzerType, CancellationToken ct = default);
}
