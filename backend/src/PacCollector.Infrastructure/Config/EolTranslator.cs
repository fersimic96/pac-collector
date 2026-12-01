namespace PacCollector.Infrastructure.Config;

public static class EolTranslator
{
    public static string Translate(string eol) => eol switch
    {
        "CR" => "\r",
        "LF" => "\n",
        "CR-LF" => "\r\n",
        _ => string.Empty,
    };
}
