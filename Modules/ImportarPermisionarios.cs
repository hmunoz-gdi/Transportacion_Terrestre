using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace Transportacion;

public static class ImportarPermisionarios
{
    private record Datos(string Economico, string Paterno, string Materno, string Nombre)
    {
        public static Datos Crear(string economic, string paternal, string maternal, string name) =>
            new(Permisionarios.Mayusculas(economic), Normalizar(paternal), Normalizar(maternal), Normalizar(name));

        private static string Normalizar(string text) =>
            string.Join(' ', Permisionarios.Mayusculas(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    public static async Task<int> Ejecutar(string path, RegistroDb? db)
    {
        HashSet<Datos> accepted = [];
        List<int> invalidEconomic = [], invalidNames = [];
        int read = 0, repeated = 0;
        try
        {
            using var workbook = new XLWorkbook(path);
            var sheet = workbook.Worksheets.SingleOrDefault(row => row.Name.Equals("PERMISIONARIO", StringComparison.OrdinalIgnoreCase));
            if (sheet is null || !EsEncabezado(sheet.Row(3)))
            {
                Console.Error.WriteLine("Se esperaba la hoja PERMISIONARIO con ECO., PATERNO, MATERNO y NOMBRE en A, C, D y E de la fila 3.");
                return 1;
            }

            foreach (var row in sheet.RowsUsed().Where(row => row.RowNumber() > 3))
            {
                string economic = row.Cell(1).GetFormattedString(CultureInfo.InvariantCulture).Trim();
                var data = Datos.Crear(economic, row.Cell(3).GetString(), row.Cell(4).GetString(), row.Cell(5).GetString());
                if (data is { Economico.Length: 0, Paterno.Length: 0, Materno.Length: 0, Nombre.Length: 0 }) continue;
                read++;
                bool valid = true;
                if (!Permisionarios.EsEconomicoValido(data.Economico))
                {
                    invalidEconomic.Add(row.RowNumber());
                    valid = false;
                }
                if (data.Nombre.Length == 0 || !Permisionarios.EsNombreValido(data.Nombre) ||
                    !Permisionarios.EsNombreValido(data.Paterno) || !Permisionarios.EsNombreValido(data.Materno))
                {
                    invalidNames.Add(row.RowNumber());
                    valid = false;
                }
                if (valid && !accepted.Add(data)) repeated++;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or FormatException)
        {
            Console.Error.WriteLine("No se pudo leer el Excel. Verifica la ruta, el formato .xlsx y que el archivo esté disponible.");
            return 1;
        }

        int sharedEconomics = accepted.GroupBy(row => row.Economico).Count(group => group.Count() > 1);
        Console.WriteLine($"Filas leídas: {read}. Fichas válidas distintas: {accepted.Count}. Filas idénticas omitidas: {repeated}.");
        Console.WriteLine($"Económicos con más de una ficha distinta que se conservarán: {sharedEconomics}.");
        if (invalidEconomic.Count > 0) Console.WriteLine($"Filas omitidas por económico inválido: {string.Join(", ", invalidEconomic)}.");
        if (invalidNames.Count > 0) Console.WriteLine($"Filas omitidas por nombre o apellidos inválidos: {string.Join(", ", invalidNames)}.");
        if (db is null)
        {
            Console.WriteLine("Revisión terminada. No se escribió en la base.");
            return 0;
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("""LOCK TABLE "Permisionarios" IN SHARE ROW EXCLUSIVE MODE""");
        var current = await db.Permisionarios.AsNoTracking()
            .Select(row => new { row.Economico, row.Paterno, row.Materno, row.Nombre }).ToListAsync();
        var existing = current.Select(row => Datos.Crear(row.Economico, row.Paterno, row.Materno, row.Nombre)).ToHashSet();
        var toInsert = accepted.Where(data => !existing.Contains(data)).Select(data => new Permisionario
        {
            Economico = data.Economico, Paterno = data.Paterno, Materno = data.Materno, Nombre = data.Nombre
        }).ToArray();
        if (toInsert.Length > 0)
        {
            db.Permisionarios.AddRange(toInsert);
            await db.SaveChangesAsync();
            string actor = Environment.UserName;
            db.Historial.AddRange(toInsert.Select(row => new VersionFicha
            {
                PermisionarioId = row.Id, Tipo = HistorialFichas.Titular, RegistroId = 0,
                Accion = "Importación de permisionario", Usuario = actor, Datos = JsonSerializer.Serialize(row)
            }));
            db.Eventos.Add(new Evento
            {
                Actor = actor, Accion = "Importación de permisionarios", Detalle = $"{toInsert.Length} fichas"
            });
            await db.SaveChangesAsync();
        }
        await transaction.CommitAsync();
        Console.WriteLine($"Importadas: {toInsert.Length}. Ya existentes: {accepted.Count - toInsert.Length}.");
        return 0;
    }

    private static bool EsEncabezado(IXLRow row) =>
        new[] { 1, 3, 4, 5 }.Select(column => Permisionarios.Mayusculas(row.Cell(column).GetString()))
            .SequenceEqual(["ECO.", "PATERNO", "MATERNO", "NOMBRE"]);
}
