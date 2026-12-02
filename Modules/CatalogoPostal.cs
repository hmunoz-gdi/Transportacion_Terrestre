using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Transportacion;

public static class CatalogoPostal
{
    private static readonly Uri Fuente = new("https://www.correosdemexico.gob.mx/sslservicios/consultacp/CodigoPostal_Exportar.aspx");
    private static readonly Regex Oculto = new("""
        <input\s+type="hidden"\s+name="(?<name>__[A-Z]+)"[^>]*\svalue="(?<value>[^"]*)"
        """, RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);

    public static async Task<int> Actualizar(string root)
    {
        string repository = Path.Combine(root, "domicilios-local.json");
        string temporary = Path.Combine(root, $".domicilios-{Guid.NewGuid():N}.tmp");
        if (!File.Exists(Path.Combine(root, "Transportacion.csproj")))
        {
            Console.Error.WriteLine("Ejecuta el comando desde la carpeta que contiene Transportacion.csproj.");
            return 1;
        }

        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var encoding = Encoding.GetEncoding(1252);
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(35) };
            var cdmx = await Descargar(client, encoding, "09", "Ciudad de México", 16);
            var mex = await Descargar(client, encoding, "15", "Estado de México", 125);
            var actual = File.Exists(repository) || File.Exists(Path.Combine(root, "domicilios.json"))
                ? Permisionarios.CargarCatalogo(root) : [];
            var combined = actual.Concat(cdmx).Concat(mex)
                .Distinct()
                .OrderBy(row => row.Estado, StringComparer.Ordinal)
                .ThenBy(row => row.Municipio, StringComparer.Ordinal)
                .ThenBy(row => row.Colonia, StringComparer.Ordinal)
                .ThenBy(row => row.Cp, StringComparer.Ordinal)
                .ToArray();

            await using (var output = File.Create(temporary))
                await JsonSerializer.SerializeAsync(output, combined, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
                });

            if (File.Exists(repository))
            {
                string backup = Path.Combine(root, $"domicilios-respaldo-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
                File.Replace(temporary, repository, backup);
                Console.WriteLine($"Respaldo: {Path.GetFileName(backup)}");
            }
            else
                File.Move(temporary, repository);

            Console.WriteLine("Catálogo local actualizado. Reinicia la aplicación para usar las sugerencias.");
            return 0;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException
            or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            Console.Error.WriteLine($"No se pudo actualizar el catálogo: {error.Message}");
            return 1;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static async Task<Permisionarios.Domicilio[]> Descargar(
        HttpClient client, Encoding encoding, string code, string state, int expected)
    {
        var page = encoding.GetString(await client.GetByteArrayAsync(Fuente));
        var fields = Oculto.Matches(page).ToDictionary(
            item => item.Groups["name"].Value,
            item => WebUtility.HtmlDecode(item.Groups["value"].Value), StringComparer.OrdinalIgnoreCase);
        if (!fields.ContainsKey("__VIEWSTATE"))
            throw new InvalidOperationException("Cambió el formulario de descarga de Correos de México.");

        fields["cboEdo"] = code;
        fields["rblTipo"] = "txt";
        fields["btnDescarga.x"] = "45";
        fields["btnDescarga.y"] = "11";
        using var form = new FormUrlEncodedContent(fields);
        using var response = await client.PostAsync(Fuente, form);
        response.EnsureSuccessStatusCode();
        string downloaded = encoding.GetString(await response.Content.ReadAsByteArrayAsync());
        var entries = Parsear(downloaded, code, state, expected);
        Console.WriteLine($"{state}: {expected} {(code == "09" ? "alcaldías" : "municipios")}, {entries.Length} opciones con código postal.");
        return entries;
    }

    internal static Permisionarios.Domicilio[] Parsear(string text, string code, string state, int expected)
    {
        using var source = new StringReader(text);
        while (source.ReadLine() is string line && !line.StartsWith("d_codigo|d_asenta|", StringComparison.Ordinal)) { }
        var entries = new HashSet<Permisionarios.Domicilio>();
        var municipalityCodes = new HashSet<string>();
        while (source.ReadLine() is string row)
        {
            if (string.IsNullOrWhiteSpace(row)) continue;
            string[] pieces = row.Split('|');
            if (pieces.Length < 11 || pieces[7] != code)
                throw new InvalidOperationException($"El archivo de {state} se descargó en un formato inesperado.");
            var entry = new Permisionarios.Domicilio(Permisionarios.Mayusculas(state),
                Permisionarios.Mayusculas(pieces[3]), Permisionarios.Mayusculas(pieces[1]), pieces[0].Trim());
            if (entry.Municipio.Length == 0 || entry.Colonia.Length == 0 || entry.Cp.Length == 0 ||
                !Permisionarios.DomicilioValido(entry))
                throw new InvalidOperationException($"El archivo de {state} contiene datos postales inválidos.");
            entries.Add(entry);
            municipalityCodes.Add(pieces[10]);
        }
        if (municipalityCodes.Count != expected || entries.Count <= expected)
            throw new InvalidOperationException($"La descarga de {state} no contiene todas las demarcaciones esperadas.");
        return entries.ToArray();
    }
}
