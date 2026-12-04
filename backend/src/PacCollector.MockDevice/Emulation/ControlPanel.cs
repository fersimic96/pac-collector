using System.Net;
using System.Text;
using System.Text.Json;

namespace PacCollector.MockDevice.Emulation;

// EL PANEL DEL EMULADOR: una pagina web para manejar los equipos emulados desde el
// navegador, y los mismos pedidos por HTTP para manejarlos desde un script.
//
//   GET  /                                       la pagina
//   GET  /api/state?after=N                      equipos + registro (lineas despues de la N)
//   POST /api/instruments/{serie}/run?sample=X   ese equipo termina un ensayo
//   POST /api/run-all                            todos terminan un ensayo
//   POST /api/instruments/{serie}/power?on=true  encender o apagar
//   POST /api/instruments/{serie}/fault?ignoreAck=true&silentAck=false
//                                                fallas simuladas de la confirmacion (OptiFlash)
internal sealed class ControlPanel : IAsyncDisposable
{
    private readonly Lab _lab;
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;

    public ControlPanel(Lab lab, int port)
    {
        _lab = lab;
        Port = port;
        _listener.Prefixes.Add($"http://*:{port}/");
    }

    public int Port { get; }

    public void Start()
    {
        _listener.Start();
        _loop = Task.Run(LoopAsync);
    }

    private async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }
            _ = Task.Run(() => HandleAsync(context));
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        var request = context.Request;
        var response = context.Response;
        try
        {
            var path = request.Url?.AbsolutePath.TrimEnd('/') ?? string.Empty;
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);

            if (request.HttpMethod == "GET" && parts.Length == 0)
            {
                await WriteAsync(response, 200, "text/html; charset=utf-8", PanelPage.Html);
                return;
            }

            if (request.HttpMethod == "GET" && path == "/api/state")
            {
                _ = long.TryParse(request.QueryString["after"], out var after);
                var state = new LabState(_lab.Config.CollectorHost, _lab.Snapshot(), _lab.Log.After(after));
                await WriteAsync(response, 200, "application/json; charset=utf-8", JsonSerializer.Serialize(state, LabJson.Default.LabState));
                return;
            }

            if (request.HttpMethod != "POST")
            {
                await WriteAsync(response, 404, "text/plain; charset=utf-8", "no existe");
                return;
            }

            // un pedido que cambia algo solo se acepta si sale de esta misma pagina
            var origin = request.Headers["Origin"];
            if (!string.IsNullOrEmpty(origin) && !string.Equals(new Uri(origin).Authority, request.Headers["Host"], StringComparison.OrdinalIgnoreCase))
            {
                await WriteAsync(response, 403, "text/plain; charset=utf-8", "pedido de otra pagina");
                return;
            }

            if (path == "/api/run-all")
            {
                var outcomes = await _lab.FinishRunOnAllAsync(_cts.Token);
                var failed = outcomes.Where(o => !o.Outcome.Ok).Select(o => o.Serial).ToList();
                await WriteOutcomeAsync(response, new RunOutcome(failed.Count == 0,
                    failed.Count == 0 ? $"{outcomes.Count} equipos terminaron un ensayo" : $"fallaron: {string.Join(", ", failed)}"));
                return;
            }

            if (parts.Length == 4 && parts[0] == "api" && parts[1] == "instruments")
            {
                var serial = Uri.UnescapeDataString(parts[2]);
                var instrument = _lab.Find(serial);
                if (instrument is null)
                {
                    await WriteAsync(response, 404, "text/plain; charset=utf-8", $"no hay un equipo emulado con la serie {serial}");
                    return;
                }

                switch (parts[3])
                {
                    case "run":
                        await WriteOutcomeAsync(response, await _lab.FinishRunAsync(serial, request.QueryString["sample"], _cts.Token));
                        return;
                    case "repeat":
                        await WriteOutcomeAsync(response, await _lab.RepeatLastRunAsync(serial, _cts.Token));
                        return;
                    case "power":
                        var on = !string.Equals(request.QueryString["on"], "false", StringComparison.OrdinalIgnoreCase);
                        await instrument.SetPowerAsync(on);
                        await WriteOutcomeAsync(response, new RunOutcome(true, on ? "encendido" : "apagado"));
                        return;
                    case "fault" when instrument is PollInstrument poll:
                        if (request.QueryString["ignoreAck"] is { } ignore) poll.IgnoresAck = ignore == "true";
                        if (request.QueryString["silentAck"] is { } silent) poll.SilentOnAck = silent == "true";
                        _lab.Log.Add(serial, $"fallas simuladas: ignora la confirmacion = {(poll.IgnoresAck ? "si" : "no")}, no la contesta = {(poll.SilentOnAck ? "si" : "no")}");
                        await WriteOutcomeAsync(response, new RunOutcome(true, "listo"));
                        return;
                }
            }

            await WriteAsync(response, 404, "text/plain; charset=utf-8", "no existe");
        }
        catch (Exception ex)
        {
            try
            {
                await WriteAsync(response, 500, "text/plain; charset=utf-8", ex.Message);
            }
            catch { /* el navegador ya corto */ }
        }
    }

    private static Task WriteOutcomeAsync(HttpListenerResponse response, RunOutcome outcome)
        => WriteAsync(response, 200, "application/json; charset=utf-8", JsonSerializer.Serialize(outcome, LabJson.Default.RunOutcome));

    private static async Task WriteAsync(HttpListenerResponse response, int status, string contentType, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        response.StatusCode = status;
        response.ContentType = contentType;
        response.Headers["Cache-Control"] = "no-store";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes);
        response.Close();
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch (ObjectDisposedException) { }
        if (_loop is not null)
        {
            try { await _loop; } catch { /* ya se detuvo */ }
        }
        _listener.Close();
        _cts.Dispose();
    }
}

internal static class PanelPage
{
    public const string Html = """
<!DOCTYPE html>
<html lang="es">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Emulador de equipos - PAC Collector</title>
<style>
  body { font-family: Segoe UI, Arial, sans-serif; margin: 0; background: #f3f5f8; color: #1c2430; }
  header { background: #16324f; color: #fff; padding: 14px 22px; }
  header h1 { margin: 0; font-size: 20px; }
  header p { margin: 4px 0 0; font-size: 13px; opacity: .85; }
  main { padding: 18px 22px; }
  .bar { display: flex; gap: 10px; align-items: center; margin-bottom: 12px; flex-wrap: wrap; }
  table { border-collapse: collapse; width: 100%; background: #fff; box-shadow: 0 1px 3px rgba(0,0,0,.12); }
  th, td { padding: 8px 10px; border-bottom: 1px solid #e3e7ee; text-align: left; font-size: 14px; vertical-align: middle; }
  th { background: #e9edf3; font-size: 12px; text-transform: uppercase; letter-spacing: .03em; }
  button { background: #1d6fb8; color: #fff; border: 0; border-radius: 4px; padding: 7px 12px; font-size: 13px; cursor: pointer; }
  button.gris { background: #6b7786; }
  button:disabled { opacity: .5; cursor: default; }
  input[type=text] { padding: 6px 8px; border: 1px solid #b9c2ce; border-radius: 4px; width: 130px; font-size: 13px; }
  .off { color: #b3261e; font-weight: 600; }
  .on { color: #1b7a3d; font-weight: 600; }
  .err { color: #b3261e; font-size: 12px; }
  .chico { font-size: 12px; color: #55606e; }
  .espera { display: inline-block; min-width: 22px; text-align: center; border-radius: 10px; padding: 1px 7px; background: #e9edf3; }
  .espera.hay { background: #f6c343; font-weight: 700; }
  #log { background: #10161d; color: #d6e2ee; font-family: Consolas, monospace; font-size: 12.5px; padding: 12px; height: 320px; overflow-y: auto; white-space: pre-wrap; margin-top: 16px; }
  h2 { font-size: 15px; margin: 20px 0 6px; }
</style>
</head>
<body>
<header>
  <h1>Emulador de equipos</h1>
  <p>Equipos de mentira que le hablan a PAC Collector igual que los reales. Programa bajo prueba: <span id="collector"></span></p>
</header>
<main>
  <div class="bar">
    <button id="all">Terminar un ensayo en TODOS los equipos</button>
    <span class="chico">Cada ensayo sale con una muestra nueva (EMU-0001, EMU-0002...). Tambien se puede escribir el nombre de la muestra. "Repetir el ultimo" entrega otra vez el mismo resultado: el programa lo tiene que descartar.</span>
  </div>
  <table>
    <thead><tr>
      <th>Equipo</th><th>Serie</th><th>Como entrega</th><th>Estado</th><th>En espera</th><th>Ensayos</th><th>Ultima muestra</th><th>Pedidos del programa</th><th>Acciones</th>
    </tr></thead>
    <tbody id="rows"></tbody>
  </table>
  <h2>Lo que va pasando</h2>
  <div id="log"></div>
</main>
<script>
const kinds = { consulta: "El programa le pregunta", envio: "Envia solo por red", impresion: "Imprime el informe" };
let lastId = 0;
const rows = document.getElementById("rows");
const logBox = document.getElementById("log");

async function post(path, showFailure) {
  try {
    const r = await fetch(path, { method: "POST" });
    if (!r.ok) alert(await r.text());
    else if (showFailure) { const o = await r.json(); if (!o.ok) alert("No se pudo: " + o.detail); }
  } catch (e) { alert("El emulador no responde"); }
  refresh();
}

function cell(text, cls) { const td = document.createElement("td"); td.textContent = text; if (cls) td.className = cls; return td; }

function render(list) {
  for (const i of list) {
    let tr = document.getElementById("eq-" + i.serial);
    if (!tr) {
      tr = document.createElement("tr");
      tr.id = "eq-" + i.serial;
      for (let n = 0; n < 8; n++) tr.appendChild(document.createElement("td"));
      const actions = document.createElement("td");
      const sample = document.createElement("input");
      sample.type = "text"; sample.placeholder = "muestra (opcional)";
      const run = document.createElement("button");
      run.textContent = "Terminar ensayo";
      run.onclick = () => { post(`/api/instruments/${encodeURIComponent(i.serial)}/run?sample=${encodeURIComponent(sample.value)}`); sample.value = ""; };
      const repeat = document.createElement("button");
      repeat.textContent = "Repetir el ultimo";
      repeat.dataset.role = "repeat";
      repeat.title = "El equipo entrega otra vez el resultado de su ultimo ensayo, sin cambiarle nada. El programa no deberia guardarlo de nuevo.";
      repeat.onclick = () => post(`/api/instruments/${encodeURIComponent(i.serial)}/repeat`, true);
      const power = document.createElement("button");
      power.className = "gris"; power.dataset.role = "power";
      power.onclick = () => post(`/api/instruments/${encodeURIComponent(i.serial)}/power?on=${power.dataset.next}`);
      actions.append(sample, " ", run, " ", repeat, " ", power);
      if (i.needsAck) {
        const faults = document.createElement("div");
        faults.className = "chico";
        for (const [key, label] of [["ignoreAck", "ignora la confirmacion"], ["silentAck", "no contesta la confirmacion"]]) {
          const box = document.createElement("input");
          box.type = "checkbox"; box.dataset.role = key;
          box.onchange = () => post(`/api/instruments/${encodeURIComponent(i.serial)}/fault?${key}=${box.checked}`);
          const lab = document.createElement("label");
          lab.append(box, " Falla simulada: " + label + " ");
          faults.append(lab);
        }
        actions.append(faults);
      }
      tr.appendChild(actions);
      rows.appendChild(tr);
    }
    const td = tr.children;
    td[0].textContent = i.name + " (" + i.model + ")";
    td[1].textContent = i.serial;
    td[2].textContent = kinds[i.kind] + (i.port ? " - puerto " + i.port : "");
    td[3].textContent = i.poweredOn ? "Encendido" : "Apagado";
    td[3].className = i.poweredOn ? "on" : "off";
    td[4].innerHTML = "";
    if (i.kind === "consulta") { const s = document.createElement("span"); s.className = "espera" + (i.waiting > 0 ? " hay" : ""); s.textContent = i.waiting; td[4].appendChild(s); }
    td[5].textContent = i.runsFinished + (i.repeats ? " (+" + i.repeats + " repetido" + (i.repeats > 1 ? "s" : "") + ")" : "");
    tr.querySelector("[data-role=repeat]").disabled = i.runsFinished === 0;
    td[6].textContent = i.lastSample || "";
    td[7].innerHTML = "";
    if (i.kind === "consulta") {
      td[7].textContent = `estado ${i.statusRequests} / resultado ${i.resultRequests}` + (i.needsAck ? ` / confirmacion ${i.ackRequests}` : "") + (i.unknownRequests ? ` / DESCONOCIDOS ${i.unknownRequests}` : "");
      if (i.unknownRequests) td[7].className = "err";
    }
    if (i.lastError) { const e = document.createElement("div"); e.className = "err"; e.textContent = i.lastError; td[7].appendChild(e); }
    const power = tr.querySelector("[data-role=power]");
    power.textContent = i.poweredOn ? "Apagar" : "Encender";
    power.dataset.next = i.poweredOn ? "false" : "true";
    for (const key of ["ignoreAck", "silentAck"]) {
      const box = tr.querySelector(`[data-role=${key}]`);
      if (box) box.checked = key === "ignoreAck" ? i.ignoresAck : i.silentOnAck;
    }
  }
}

async function refresh() {
  try {
    const r = await fetch("/api/state?after=" + lastId);
    const state = await r.json();
    document.getElementById("collector").textContent = state.collectorHost;
    render(state.instruments);
    const stick = logBox.scrollTop + logBox.clientHeight >= logBox.scrollHeight - 20;
    for (const e of state.log) {
      lastId = Math.max(lastId, e.id);
      logBox.append(new Date(e.at).toLocaleTimeString() + "  [" + e.serial + "]  " + e.text + "\n");
    }
    if (stick) logBox.scrollTop = logBox.scrollHeight;
  } catch (e) { /* el emulador no responde: se reintenta */ }
}

document.getElementById("all").onclick = () => post("/api/run-all");
refresh();
setInterval(refresh, 1000);
</script>
</body>
</html>
""";
}
