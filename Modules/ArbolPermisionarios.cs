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
                <input type=search placeholder="Buscar…" data-buscar-arbol maxlength=150 autocomplete=off aria-controls=arbol-resultados>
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
            string label = $"{Vista.Icono("/permisionarios")}<strong>{economic}</strong> {name}{status}";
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

        var operadores = active.Where(row => row.Tipo == "taxistas").ToList();
        var unidades = active.Where(row => row.Tipo == "unidades").ToList();
        bool anidarOperadores = drivers && unidades.Count == 1;

        string Operadores()
        {
            string links = string.Concat(operadores.Select(row =>
                $"<li><a href='/permisionarios/{id}/operadores/{row.Id}'>{Vista.E(Asignaciones.NombreVisible(row, true))}</a></li>"));
            string lista = links.Length > 0 ? $"<ul>{links}</ul>" : "<p>Sin operadores activos.</p>";
            return $"<section class=arbol-grupo><h3>{Vista.Icono("/operadores")}Operadores</h3>{lista}</section>";
        }

        string content = "";
        if (vehicles)
        {
            string ramas = string.Concat(unidades.Select(row =>
            {
                string name = Asignaciones.NombreVisible(row, false);
                string label = Vista.Icono("/unidades") + Vista.E(name == row.Referencia ? name : $"{row.Referencia} · {name}");
                string link = $"<a href='/permisionarios/{id}/unidades/{row.Id}'>Ver ficha de la unidad</a>";
                return $"""
                    <li><details><summary>{label}</summary><div class=arbol-rama>
                    {link}{(anidarOperadores ? Operadores() : "")}
                    </div></details></li>
                    """;
            }));
            string lista = ramas.Length > 0 ? $"<ul>{ramas}</ul>" : "<p>Sin unidades activas.</p>";
            content = $"""
                <details class=arbol-grupo>
                    <summary><strong>Unidad Vehicular Activa</strong></summary>
                    <div class=arbol-rama>{lista}</div>
                </details>
                """;
        }
        if (drivers && !anidarOperadores) content += Operadores();
        return Fragmento(content);
    }

    private static IResult Fragmento(string markup) => Results.Content(markup, "text/html; charset=utf-8");
}
