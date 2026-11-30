using Microsoft.EntityFrameworkCore;

namespace Transportacion;

public static class ArbolPermisionarios
{
    public static void Mapear(WebApplication app)
    {
        var group = app.MapGroup("/permisionarios/arbol").RequireAuthorization("Permisionarios.Consultar");
        group.MapGet("", Listado);
        group.MapGet("/{id:long}", Rama);
    }

    internal static string Panel() => """
        <aside class=arbol-informacion aria-labelledby=arbol-titulo>
            <h2 id=arbol-titulo>Árbol de información</h2>
            <div data-arbol data-url="/permisionarios/arbol" aria-busy=true>Consultando permisionarios…</div>
            <noscript><p>Consulta las fichas desde <a href=/permisionarios>Permisionarios</a>.</p></noscript>
        </aside><script src=/arbol-permisionarios.js defer></script>
        """;

    private static async Task<IResult> Listado(RegistroDb db, HttpContext http, CancellationToken token)
    {
        var holders = await db.Permisionarios.AsNoTracking().OrderBy(row => row.Economico).ThenBy(row => row.Id)
            .Select(row => new { row.Id, row.Economico, row.Nombre, row.Paterno, row.Materno, row.Baja }).ToListAsync(token);
        if (holders.Count == 0) return Fragmento("<p>Sin permisionarios registrados.</p>");

        bool children = Perfiles.Puede(http.User, "Taxistas.Consultar") || Perfiles.Puede(http.User, "Unidades.Consultar");
        string rows = string.Concat(holders.Select(row =>
        {
            string name = Vista.E(Permisionarios.Mayusculas($"{row.Nombre} {row.Paterno} {row.Materno}"));
            string economic = Vista.E(Permisionarios.Mayusculas(row.Economico));
            string status = row.Baja is null ? "" : "<span class=arbol-baja> · Baja</span>";
            string label = $"<strong>{economic}</strong> {name}{status}";
            return children ? $"""
                <li><details data-rama='{row.Id}'>
                    <summary>{label}</summary>
                    <div class=arbol-rama>
                        <a href='/permisionarios/{row.Id}'>Ver ficha de {economic}</a>
                        <div data-hijos data-url='/permisionarios/arbol/{row.Id}'></div>
                    </div>
                </details></li>
                """ : $"<li><a href='/permisionarios/{row.Id}'>{label}</a></li>";
        }));
        return Fragmento($"<ul class=arbol-lista>{rows}</ul>");
    }

    private static async Task<IResult> Rama(long id, RegistroDb db, HttpContext http, CancellationToken token)
    {
        bool drivers = Perfiles.Puede(http.User, "Taxistas.Consultar");
        bool vehicles = Perfiles.Puede(http.User, "Unidades.Consultar");
        if (!drivers && !vehicles) return Results.Forbid();
        if (!await db.Permisionarios.AnyAsync(row => row.Id == id, token)) return Results.NotFound();

        var active = await db.Asignaciones.AsNoTracking()
            .Where(row => row.PermisionarioId == id && row.Baja == null &&
                ((drivers && row.Tipo == "taxistas") || (vehicles && row.Tipo == "unidades")))
            .OrderBy(row => row.Nombre).ThenBy(row => row.Id).ToListAsync(token);

        string RamaTipo(string type, string label, string url, bool isDriver)
        {
            string links = string.Concat(active.Where(row => row.Tipo == type).Select(row =>
            {
                string name = Asignaciones.NombreVisible(row, isDriver);
                string entry = isDriver ? name : string.Join(" · ", new[] { row.Referencia, name }.Where(s => s.Length > 0));
                return $"<li><a href='/permisionarios/{id}/{url}/{row.Id}'>{Vista.E(Permisionarios.Mayusculas(entry))}</a></li>";
            }));
            return $"""
                <section class=arbol-grupo><h3>{label}</h3>
                {(links.Length > 0 ? $"<ul>{links}</ul>" : "<p>Sin registros activos.</p>")}
                </section>
                """;
        }
        string content = (vehicles ? RamaTipo("unidades", "Unidades vehiculares activas", "unidades", false) : "")
            + (drivers ? RamaTipo("taxistas", "Operadores activos", "operadores", true) : "");
        return Fragmento(content);
    }

    private static IResult Fragmento(string markup) => Results.Content(markup, "text/html; charset=utf-8");
}
