namespace Transportacion;

public static class Inicio
{
    internal record Modulo(string Ruta, string Nombre, string? Permiso, string? Descripcion = null);

    private static readonly Modulo[] Modulos =
    [
        new("/permisionarios", "Permisionarios", "Permisionarios.Consultar", "Consultar expedientes"),
        new("/operadores", "Operadores", "Taxistas.Consultar", "Consultar operadores activos"),
        new("/unidades", "Unidad Vehicular", "Unidades.Consultar", "Consultar vehículos y placas"),
        new("/reportes", "Reportes", "Reportes.Consultar", "Consultar y exportar registros"),
        new("/usuarios", "Usuarios y perfiles", null),
        new("/auditoria", "Auditoría", null)
    ];

    internal static IEnumerable<Modulo> Visibles(HttpContext http) =>
        Modulos.Where(module => module.Permiso is string permission
            ? Perfiles.Puede(http.User, permission)
            : http.User.IsInRole("Administrador"));

    public static void Mapear(WebApplication app) =>
        app.MapGet("/", Mostrar).RequireAuthorization();

    private static IResult Mostrar(HttpContext http)
    {
        var modulos = Visibles(http).ToList();
        var tarjetas = modulos.Where(module => module.Descripcion is not null).Select(module => $"""
            <a class=inicio-tarjeta href="{module.Ruta}">
                {Vista.Icono(module.Ruta)}
                <span><strong>{Vista.E(module.Nombre)}</strong><span>{Vista.E(module.Descripcion)}</span></span>
                <span class=inicio-flecha aria-hidden=true>→</span>
            </a>
            """);
        string cards = string.Concat(tarjetas);
        string content = cards.Length > 0 ? $"<div class=inicio-tarjetas>{cards}</div>" :
            modulos.Count > 0 ? "<p>Selecciona un módulo en el menú superior.</p>" :
            "<p>Tu cuenta todavía no tiene módulos asignados.</p>";
        return Vista.Pagina(http, "Inicio", content);
    }
}
