

import { useEffect, useState } from "react";
import { events, instruments as instrumentRepo, server } from "@/adapters/ui/services";
import type { ServerStatusDTO } from "@/domain/outputDTO/ServerOutputDTO";
import type { InstrumentOutputDTO } from "@/domain/outputDTO/InstrumentOutputDTO";
import { Instrument } from "@/domain/entities/Instrument";
import { errorText } from "@/adapters/ui/useLoad";
import { useInstrumentTypes } from "@/adapters/ui/instrumentTypes";
import { ErrorNotice } from "@/presentation/components/common/Feedback";
import { Card, Empty } from "@/presentation/components/dashboard/Card";
import { type FeedEntry, type PendingInstrument, handleEvent } from "@/adapters/ui/dashboardFeed";
import { InstrumentRow } from "@/presentation/components/dashboard/InstrumentRow";
import { NewInstrumentModal } from "@/presentation/components/dashboard/NewInstrumentModal";
import { Stat } from "@/presentation/components/dashboard/Stat";

// cada cuánto se vuelve a pedir el estado de los equipos
const REFRESH_MS = 5000;

export function Dashboard() {
  const [status, setStatus] = useState<ServerStatusDTO | null>(null);
  const [instruments, setInstruments] = useState<InstrumentOutputDTO[]>([]);
  const [feed, setFeed] = useState<FeedEntry[]>([]);
  const [pendingInstrument, setPendingInstrument] = useState<PendingInstrument | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  // los modelos salen de los plugins cargados, no de una lista escrita acá
  const typeNames = Object.keys(useInstrumentTypes()).sort();

  
  // el estado de los equipos se vuelve a pedir cada 5 segundos, igual que en la pantalla
  // Equipos. Antes solo se pedía al llegar una muestra: mientras tanto mostraba el estado viejo.
  useEffect(() => {
    refresh();
    const id = setInterval(refresh, REFRESH_MS);
    return () => clearInterval(id);
  }, []);

  
  useEffect(() => {
    const unsub = events.subscribe((e) => {
      handleEvent(e, setFeed, refresh, setPendingInstrument);
    });
    return unsub;
  }, []);

  const refresh = async () => {
    try {
      const [s, list] = await Promise.all([
        server.getStatus(),
        instrumentRepo.listAll(),
      ]);
      setStatus(s);
      setInstruments(list);
      setLoadError(null);
    } catch (e) {
      // antes solo se escribía en la consola: el panel quedaba vacío, igual que sin equipos
      setLoadError(errorText(e));
    }
  };

  const pollBySerial = new Map((status?.pollDevices ?? []).map((d) => [d.serial, d]));

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: 24 }}>
      <header>
        <h1 style={{ margin: 0, fontSize: 22, fontWeight: 600 }}>Dashboard</h1>
        <p style={{ margin: "4px 0 0", color: "var(--fg-muted)", fontSize: 12 }}>
          Estado en tiempo real de los equipos PAC
        </p>
      </header>

      {loadError && <ErrorNotice message={`No se pudo actualizar el panel: ${loadError}`} onRetry={refresh} />}

      <section style={{ display: "grid", gridTemplateColumns: "repeat(4, 1fr)", gap: 12 }}>
        <Stat label="Equipos detectados" value={instruments.length} />
        <Stat
          label="Equipos en línea"
          value={instruments.filter((i) => Instrument.isOnline(i)).length}
          accent="var(--green)"
        />
        <Stat label="Muestras hoy" value={status?.samplesToday ?? "—"} />
        <Stat
          label="Servidor"
          value={status ? `${status.serverIp}` : "…"}
          subtitle={status ? `UDP ${status.udpPort} · TCP ${status.tcpPort}` : ""}
          small
        />
      </section>

      <section
        style={{
          display: "grid",
          gridTemplateColumns: "1.4fr 1fr",
          gap: 16,
          alignItems: "start",
        }}
      >
        <Card title="Equipos">
          {instruments.length === 0 ? (
            <Empty
              text="Ningún equipo detectado todavía"
              hint={
                typeNames.length > 0
                  ? `Conectá un equipo al cable Ethernet. Hay plugin para: ${typeNames.join(", ")}.`
                  : "Conectá un equipo al cable Ethernet."
              }
            />
          ) : (
            <ul style={{ listStyle: "none", padding: 0, margin: 0, display: "flex", flexDirection: "column", gap: 8 }}>
              {instruments.map((inst) => (
                <InstrumentRow
                  key={inst.serial}
                  instrument={inst}
                  poll={pollBySerial.get(inst.serial)}
                  pollRunning={status?.pollRunning === true}
                />
              ))}
            </ul>
          )}
        </Card>

        <Card title="Actividad en vivo">
          {feed.length === 0 ? (
            <Empty text="Esperando eventos…" hint="Beacons UDP, conexiones TCP, muestras nuevas." />
          ) : (
            <ul style={{ listStyle: "none", padding: 0, margin: 0, maxHeight: 360, overflow: "auto", display: "flex", flexDirection: "column", gap: 6 }}>
              {feed.slice(0, 50).map((entry, i) => (
                <li
                  key={i}
                  style={{
                    fontSize: 11,
                    color: "var(--fg-muted)",
                    fontFamily: "ui-monospace, SF Mono, Consolas, monospace",
                    display: "flex",
                    gap: 8,
                  }}
                >
                  <span style={{ color: entry.color, minWidth: 8 }}>●</span>
                  <span style={{ color: "var(--fg-dim)", minWidth: 60 }}>{entry.time}</span>
                  <span style={{ color: "var(--fg)" }}>{entry.title}</span>
                  {entry.subtitle && <span>{entry.subtitle}</span>}
                </li>
              ))}
            </ul>
          )}
        </Card>
      </section>

      {pendingInstrument && (
        <NewInstrumentModal
          instrument={pendingInstrument}
          onClose={() => setPendingInstrument(null)}
        />
      )}
    </div>
  );
}
