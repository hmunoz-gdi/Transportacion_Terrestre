using System.Globalization;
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
            <label class=arbol-busqueda>Número económico o nombre
                <input type=search data-buscar-arbol maxlength=150 autocomplete=off aria-controls=arbol-resultados>
            </label>
            <p data-arbol-vacio role=status hidden>Sin coincidencias.</p>
            <div id=arbol-resultados data-arbol data-url="/permisionarios/arbol" aria-busy=true>Consultando permisionarios…</div>
            <noscript><p>Consulta las fichas desde <a href=/permisionarios>Permisionarios</a>.</p></noscript>
        </aside><script src="/arbol-permisionarios.js?v=unidades" defer></script>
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
                <li data-economico="{economic}" data-nombre="{name}"><details data-rama='{row.Id}'>
                    <summary>{label}</summary>
                    <div class=arbol-rama>
                        <a href='/permisionarios/{row.Id}'>Ver ficha de {economic}</a>
                        <div data-hijos data-url='/permisionarios/arbol/{row.Id}'></div>
                    </div>
                </details></li>
                """ : $"""<li data-economico="{economic}" data-nombre="{name}"><a href='/permisionarios/{row.Id}'>{label}</a></li>""";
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

        var porUnidad = active.Where(row => row.Tipo == "taxistas")
            .ToLookup(row => Asignaciones.UnidadVinculada(row) ?? "");
        var unidades = active.Where(row => row.Tipo == "unidades").ToList();
        var idsVisibles = unidades.Select(row => row.Id.ToString(CultureInfo.InvariantCulture)).ToHashSet();

        string Operadores(IEnumerable<Asignacion> rows)
        {
            string links = string.Concat(rows.Select(row =>
                $"<li><a href='/permisionarios/{id}/operadores/{row.Id}'>{Vista.E(Asignaciones.NombreVisible(row, true))}</a></li>"));
            return links.Length > 0 ? $"<ul>{links}</ul>" : "<p>Sin operadores activos.</p>";
        }

        string content = "";
        if (vehicles)
        {
            string ramas = string.Concat(unidades.Select(row =>
            {
                string name = Asignaciones.NombreVisible(row, false);
                string label = Vista.E(name == row.Referencia ? name : $"{row.Referencia} · {name}");
                string link = $"<a href='/permisionarios/{id}/unidades/{row.Id}'>Ver ficha de la unidad</a>";
                return drivers ? $"""
                    <li><details><summary>{label}</summary><div class=arbol-rama>
                    {link}{Operadores(porUnidad[row.Id.ToString(CultureInfo.InvariantCulture)])}
                    </div></details></li>
                    """ : $"<li><a href='/permisionarios/{id}/unidades/{row.Id}'>{label}</a></li>";
            }));
            content = ramas.Length > 0 ? $"<section class=arbol-grupo><h3>Unidades activas</h3><ul>{ramas}</ul></section>"
                : "<p class=arbol-grupo>Sin unidades activas.</p>";
        }
        if (drivers)
        {
            var restantes = porUnidad.Where(grupo => !idsVisibles.Contains(grupo.Key)).SelectMany(grupo => grupo).ToList();
            if (restantes.Count > 0)
            {
                string title = vehicles ? "Operadores sin unidad activa" : "Operadores activos";
                content += $"<section class=arbol-grupo><h3>{title}</h3>{Operadores(restantes)}</section>";
            }
            else if (!vehicles) content = "<p>Sin operadores activos.</p>";
        }
        return Fragmento(content);
    }

    private static IResult Fragmento(string markup) => Results.Content(markup, "text/html; charset=utf-8");
}
