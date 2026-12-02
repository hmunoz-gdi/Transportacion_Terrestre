using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace Transportacion;

public static class ImportarDatosPermisionarios
{
    private static readonly string[] Encabezados = ["ECO.", "ECO.", "CURP", "R.F.C.", "EMPRESA"];
    private record Datos(string Economico, string Curp, string Rfc, string Empresa);
    private record Fila(int Numero, Datos Datos);

    public static async Task<int> Ejecutar(string path, RegistroDb db, bool revisar)
    {
        var issues = new Dictionary<string, List<int>>();
        void Aviso(string reason, int row)
        {
            if (!issues.TryGetValue(reason, out var rows)) issues[reason] = rows = [];
            rows.Add(row);
        }

        var rows = new List<Fila>();
        int read = 0;
        try
        {
            using var stream = File.Open(path.Trim().Trim('"'), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var book = new XLWorkbook(stream);
            var sheet = book.Worksheets.SingleOrDefault(item => item.Name.Equals("PERMISIONARIO", StringComparison.OrdinalIgnoreCase));
            if (sheet is null || !Encabezados.SequenceEqual(Enumerable.Range(1, 5).Select(col => Leer(sheet.Cell(1, col)))))
            {
                Console.Error.WriteLine("Se esperaba la hoja PERMISIONARIO con ECO., ECO., CURP, R.F.C. y EMPRESA en la fila 1.");
                return 1;
            }
            foreach (var row in sheet.RowsUsed().Where(row => row.RowNumber() > 1))
            {
                string economic = Leer(row.Cell(1)), curp = Leer(row.Cell(3)), rfc = Leer(row.Cell(4)), company = Leer(row.Cell(5));
                if (economic.Length == 0 && curp.Length == 0 && rfc.Length == 0 && company.Length == 0) continue;
                read++;
                int number = row.RowNumber();
                if (!Permisionarios.EsEconomicoValido(economic))
                {
                    Aviso("Económico vacío o inválido", number);
                    continue;
                }
                rows.Add(new Fila(number, new Datos(Permisionarios.EconomicoEquivalente(economic), curp, rfc, company)));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or FormatException)
        {
            Console.Error.WriteLine("No se pudo abrir el archivo. Verifica la ruta y que sea un libro .xlsx.");
            return 1;
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        if (!revisar)
            await db.Database.ExecuteSqlRawAsync("""LOCK TABLE "Permisionarios" IN SHARE ROW EXCLUSIVE MODE""");
        var holders = (await db.Permisionarios.ToListAsync()).ToLookup(row => Permisionarios.EconomicoEquivalente(row.Economico));
        var catalog = Permisionarios.Agrupaciones.ToDictionary(ClaveEmpresa, StringComparer.Ordinal);
        var updated = new List<Permisionario>();

        foreach (var group in rows.GroupBy(row => row.Datos.Economico))
        {
            var extra = group.Skip(1).ToArray();
            var first = group.First();
            var data = first.Datos;
            int number = first.Numero;
            if (extra.Any(row => row.Datos != data))
            {
                foreach (var row in group) Aviso("Económico repetido con datos distintos en el Excel", row.Numero);
                continue;
            }
            foreach (var row in extra) Aviso("Fila idéntica repetida", row.Numero);

            var candidates = holders[data.Economico];
            if (!candidates.Any())
            {
                Aviso("Sin ficha para el económico", number);
                continue;
            }
            if (candidates.Skip(1).Any())
            {
                Aviso("Económico asociado a varias fichas", number);
                continue;
            }
            var holder = candidates.Single();
            if (holder.Baja is not null)
            {
                Aviso("Permisionario dado de baja", number);
                continue;
            }

            string curp = data.Curp, rfc = data.Rfc;
            if (curp.Length > 0 && !Permisionarios.EsCurpValida(curp))
            {
                Aviso("CURP inválida", number);
                curp = "";
            }
            if (rfc.Length > 0 && !Permisionarios.EsRfcValido(rfc))
            {
                Aviso("RFC inválido o incompleto", number);
                rfc = "";
            }
            if (Discrepa(holder.Curp, curp) || Discrepa(holder.Rfc, rfc))
            {
                Aviso("El identificador del Excel no coincide con la ficha", number);
                continue;
            }

            var company = catalog.GetValueOrDefault(ClaveEmpresa(data.Empresa), "");
            if (data.Empresa.Length > 0 && company.Length == 0)
                Aviso("Empresa fuera del catálogo de agrupaciones", number);
            else if (Discrepa(holder.Agrupacion, company))
                Aviso("Agrupación distinta de la que ya tiene la ficha", number);

            bool changed = false;
            if (string.IsNullOrWhiteSpace(holder.Curp) && curp.Length > 0) { holder.Curp = curp; changed = true; }
            if (string.IsNullOrWhiteSpace(holder.Rfc) && rfc.Length > 0) { holder.Rfc = rfc; changed = true; }
            if (string.IsNullOrWhiteSpace(holder.Agrupacion) && company.Length > 0) { holder.Agrupacion = company; changed = true; }
            if (changed) updated.Add(holder);
        }

        Console.WriteLine($"Filas leídas: {read}. Fichas con información nueva: {updated.Count}.");
        foreach (var (reason, numbers) in issues)
            Console.WriteLine($"{reason} ({numbers.Count}). Filas: {string.Join(", ", numbers.Order())}.");
        if (revisar)
        {
            Console.WriteLine("Revisión terminada. No se escribió en la base.");
            return 0;
        }

        if (updated.Count > 0)
        {
            string actor = Environment.UserName;
            db.Historial.AddRange(updated.Select(holder => new VersionFicha
            {
                PermisionarioId = holder.Id, Tipo = HistorialFichas.Titular, RegistroId = 0,
                Usuario = actor, Accion = "Importación de datos de permisionario", Datos = JsonSerializer.Serialize(holder)
            }));
            db.Eventos.Add(new Evento
            {
                Actor = actor, Accion = "Importación de datos de permisionarios", Detalle = $"{updated.Count} fichas"
            });
            await db.SaveChangesAsync();
        }
        await transaction.CommitAsync();
        Console.WriteLine($"Fichas actualizadas: {updated.Count}.");
        return 0;
    }

    private static bool Discrepa(string actual, string nuevo) =>
        !string.IsNullOrWhiteSpace(actual) && nuevo.Length > 0 && Permisionarios.Mayusculas(actual) != nuevo;

    private static string ClaveEmpresa(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c) && c != '-'));
    private static string Leer(IXLCell cell) => Permisionarios.Mayusculas(cell.GetFormattedString(CultureInfo.InvariantCulture));
}
