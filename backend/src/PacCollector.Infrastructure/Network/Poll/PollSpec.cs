namespace PacCollector.Infrastructure.Network.Poll;

// LA FICHA DE UN EQUIPO QUE SE CONSULTA: un archivo JSON que dice como leer sus
// respuestas. Con esto, sumar un equipo que habla el protocolo XML de PAC (una
// conexion TCP, "Get PollStatus" y "Get Result") es escribir una ficha, sin programar.
//
// Las fichas que trae el programa estan en Network/Poll/Specs. La del OptiFlash
// es optiflash.json. El OptiDist no usa ficha: sus curvas vienen en un formato
// propio y se leen con codigo (OptiDistProtocol).
//
// Lo que una ficha NO puede cambiar: los pedidos. Al equipo solo se le manda
// "Get PollStatus", "Get Result" y, si la ficha dice que lo necesita, la confirmacion
// "Set ResultAck". La ficha da la etiqueta que los envuelve y nada mas.
public sealed class PollSpec
{
    public string PluginId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string AnalyzerType { get; set; } = "";
    public string Vendor { get; set; } = "PAC Collector";
    public string Version { get; set; } = "0.1.0";

    // como se muestran sus muestras: "scalar" (un valor), "dual", "composition", "none"
    public string Visualization { get; set; } = "scalar";
    // el resultado principal: el primero de estos que tenga valor
    public List<string> PrimaryKeys { get; set; } = new();
    public string PrimaryLabel { get; set; } = "";
    public string PrimaryUnit { get; set; } = "";

    public PollMessageSpec Poll { get; set; } = new();

    // como se llama cada resultado para la persona, en que unidad viene y en que grupo va
    public List<PollFieldSpec> FieldSpecs { get; set; } = new();
}

public sealed class PollMessageSpec
{
    // la etiqueta que envuelve cada mensaje: "OptiFlash"
    public string RootTag { get; set; } = "";
    public PollStatusSpec Status { get; set; } = new();
    public PollResultSpec Result { get; set; } = new();
    // true: el equipo sigue ofreciendo el mismo resultado hasta que se le confirma
    // ("Set ResultAck"). La confirmacion se manda solo si ademas el equipo tiene
    // encendida la opcion "confirmar los resultados" en el catalogo.
    public bool ResultAck { get; set; }
}

// como leer la respuesta de estado
public sealed class PollStatusSpec
{
    // la seccion del XML donde esta el estado
    public string Element { get; set; } = "PollStatus";
    // donde viene el numero de serie. Se compara con el del catalogo antes de pedir nada mas.
    public string SerialField { get; set; } = "";
    // un texto que diga en que esta el equipo, para mostrar
    public string StatusTextField { get; set; } = "";
    // el numero con el que el equipo avisa que tiene algo nuevo, y cual de sus bits
    // quiere decir "hay un resultado sin leer" (0 = el primero)
    public string NewDataField { get; set; } = "ulNewData";
    public int NewResultBit { get; set; }
    // campos del estado que cambian cuando el equipo termina otro ensayo (la muestra,
    // la hora de fin). Junto con el numero de novedades forman la "firma" del aviso:
    // mientras no cambie, no se vuelve a pedir un resultado que ya se pidio.
    public List<string> ResultMarkerFields { get; set; } = new();
}

// como leer el resultado y armar la muestra
public sealed class PollResultSpec
{
    public string Element { get; set; } = "Result";
    public string SerialField { get; set; } = "";
    public string SampleIdField { get; set; } = "";
    public string OperatorField { get; set; } = "";
    // el programa o la norma del ensayo
    public string ProgramField { get; set; } = "";
    // segundos desde el 1/1/1970 en el reloj del equipo (hora local del laboratorio)
    public string StartTimeField { get; set; } = "";
    public string EndTimeField { get; set; } = "";
    // lo que el equipo manda cuando no tiene el dato: esos valores no se guardan
    public List<string> NoDataValues { get; set; } = new() { "-2147483648" };
    public List<PollValueSpec> Values { get; set; } = new();
}

// un dato del resultado
public sealed class PollValueSpec
{
    // con que nombre queda en la muestra
    public string Key { get; set; } = "";
    // donde esta en el XML. Con "/" se entra en una seccion: "Product/achStandardName"
    public string Field { get; set; } = "";
    // el equipo manda enteros: 57000 con divideBy 1000 es 57,0. Sin divideBy, el dato va como texto.
    public int? DivideBy { get; set; }
    // con cuantos decimales se escribe (solo con divideBy)
    public int? Decimals { get; set; }
    // true: un 0 quiere decir "no se midio" y no se guarda
    public bool OmitIfZero { get; set; }
}

public sealed class PollFieldSpec
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public string Unit { get; set; } = "";
    public string Group { get; set; } = "";
}
