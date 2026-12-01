using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace Transportacion;

public static class ImportarUnidades
{
    private static readonly Regex PlacaValida = new("^[A-Z0-9-]{1,50}$", RegexOptions.NonBacktracking);
    private static readonly string[] Encabezados = ["ECO", "PLACAS", "FACTURA", "TARJETA CIRC.", "POLIZA", "SERIE"];
    private record Unidad(string Economico, string Placa, string Factura, string Tarjeta, string Poliza, string Serie);
    private record Fila(int Numero, Unidad Datos);

    public static async Task<int> Ejecutar(string path, RegistroDb db, bool revisar)
    {
        var issues = new Dictionary<string, List<int>>();
        void Omitir(string reason, int row)
        {
            if (!issues.TryGetValue(reason, out var rows)) issues[reason] = rows = [];
            rows.Add(row);
        }

        var source = new List<Fila>();
        int read = 0;
        try
        {
            using var stream = File.Open(path.Trim().Trim('"'), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var book = new XLWorkbook(stream);
            var sheet = book.Worksheets.SingleOrDefault(item => item.Name.Equals("UNIDAD", StringComparison.OrdinalIgnoreCase));
            if (sheet is null || !Encabezados.SequenceEqual(Enumerable.Range(1, 6).Select(i => Leer(sheet.Cell(3, i)))))
            {
                Console.Error.WriteLine("Se esperaba la hoja UNIDAD con ECO, PLACAS, FACTURA, TARJETA CIRC., POLIZA y SERIE en la fila 3.");
                return 1;
            }
            foreach (var row in sheet.RowsUsed().Where(row => row.RowNumber() > 3))
            {
                var fields = Enumerable.Range(1, 6).Select(i => Leer(row.Cell(i))).ToArray();
                if (fields.All(field => field.Length == 0)) continue;
                read++;
                int number = row.RowNumber();
                if (!Permisionarios.EsEconomicoValido(fields[0]))
                    Omitir("Económico vacío o inválido", number);
                else if (!PlacaValida.IsMatch(fields[1]))
                    Omitir("Placa vacía o inválida", number);
                else if (fields.Skip(2).Any(field => field.Length > 150 || field.Any(char.IsControl)))
                    Omitir("Referencia documental inválida", number);
                else
                    source.Add(new Fila(number, new Unidad(Equivalencia(fields[0]), fields[1], fields[2], fields[3], fields[4], fields[5])));
            }
        }
        catch (FileNotFoundException)
        {
            Console.Error.WriteLine("No se encontró el archivo en la ruta indicada.");
            return 1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or FormatException)
        {
            Console.Error.WriteLine("No se pudo abrir el archivo como libro de Excel .xlsx.");
            return 1;
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        if (!revisar)
        {
            await db.Database.ExecuteSqlRawAsync("""LOCK TABLE "Permisionarios" IN SHARE MODE""");
            await db.Database.ExecuteSqlRawAsync("""LOCK TABLE "Asignaciones" IN SHARE ROW EXCLUSIVE MODE""");
        }

        var holders = (await db.Permisionarios.AsNoTracking().Select(row => new { row.Id, row.Economico, row.Baja }).ToListAsync())
            .ToLookup(row => Equivalencia(Permisionarios.Mayusculas(row.Economico)));
        var existing = (await db.Asignaciones.AsNoTracking().Where(row => row.Tipo == "unidades")
            .Select(row => new { row.PermisionarioId, row.Referencia }).ToListAsync())
            .ToLookup(row => Permisionarios.Mayusculas(row.Referencia));
        var pending = new List<Asignacion>();

        foreach (var plate in source.GroupBy(row => row.Datos.Placa))
        {
            var first = plate.First();
            var data = first.Datos;
            if (plate.Any(row => row.Datos != data))
            {
                foreach (var row in plate) Omitir("Placa repetida con datos distintos en el Excel", row.Numero);
                continue;
            }

            foreach (var duplicate in plate.Skip(1)) Omitir("Fila idéntica repetida", duplicate.Numero);
            var titulares = holders[data.Economico];
            if (!titulares.Any())
                Omitir("Sin permisionario para el económico", first.Numero);
            else if (titulares.Skip(1).Any())
                Omitir("Económico de varias fichas de permisionarios", first.Numero);
            else if (titulares.Single().Baja is not null)
                Omitir("Permisionario dado de baja", first.Numero);
            else
            {
                long id = titulares.Single().Id;
                if (existing[data.Placa].Any(row => row.PermisionarioId != id))
                    Omitir("Placa ya registrada con otro permisionario", first.Numero);
                else if (existing[data.Placa].Any())
                    Omitir("Placa ya registrada con este permisionario", first.Numero);
                else
                    pending.Add(Crear(id, data));
            }
        }

        Console.WriteLine($"Filas leídas: {read}. Unidades nuevas: {pending.Count}.");
        foreach (var (reason, rows) in issues)
            Console.WriteLine($"{reason} ({rows.Count}). Filas: {string.Join(", ", rows.Order())}.");

        if (revisar)
        {
            Console.WriteLine("Revisión terminada. No se escribió en la base.");
            return 0;
        }
        if (pending.Count > 0)
        {
            db.Asignaciones.AddRange(pending);
            await db.SaveChangesAsync();
            string actor = Environment.UserName;
            db.Historial.AddRange(pending.Select(unit => new VersionFicha
            {
                PermisionarioId = unit.PermisionarioId, RegistroId = unit.Id, Tipo = unit.Tipo,
                Accion = "Importación de unidad", Usuario = actor, Datos = JsonSerializer.Serialize(unit)
            }));
            db.Eventos.Add(new Evento { Accion = "Importación de unidades", Actor = actor, Detalle = $"{pending.Count} unidades" });
            await db.SaveChangesAsync();
        }
        await transaction.CommitAsync();
        Console.WriteLine($"Unidades importadas: {pending.Count}.");
        return 0;
    }

    private static string Leer(IXLCell cell) => Permisionarios.Mayusculas(cell.GetFormattedString(CultureInfo.InvariantCulture));

    private static string Equivalencia(string economic)
    {
        if (economic.Length == 0 || !economic.All(char.IsAsciiDigit)) return economic;
        string trimmed = economic.TrimStart('0');
        return trimmed.Length == 0 ? "0" : trimmed;
    }

    private static Asignacion Crear(long id, Unidad data)
    {
        var details = new Dictionary<string, string>();
        if (data.Factura.Length > 0)
        {
            details["numeroFactura"] = data.Factura;
            details["factura"] = "1";
        }
        if (data.Tarjeta.Length > 0) details["tarjeta"] = data.Tarjeta;
        if (data.Poliza.Length > 0) details["poliza"] = data.Poliza;
        if (data.Serie.Length > 0) details["serie"] = data.Serie;

        return new Asignacion
        {
            PermisionarioId = id, Tipo = "unidades", Referencia = data.Placa,
            Detalles = JsonSerializer.Serialize(details)
        };
    }
}
