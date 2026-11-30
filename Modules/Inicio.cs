namespace Transportacion;

public static class Inicio
{
    internal record Modulo(string Ruta, string Nombre, string? Permiso);

    private static readonly Modulo[] Modulos =
    [
        new("/permisionarios", "Permisionarios", "Permisionarios.Consultar"),
        new("/operadores", "Operadores", "Taxistas.Consultar"),
        new("/unidades", "Unidad Vehicular", "Unidades.Consultar"),
        new("/reportes", "Reportes", "Reportes.Consultar"),
        new("/usuarios", "Usuarios y perfiles", null)
    ];

    internal static IEnumerable<Modulo> Visibles(HttpContext http) =>
        Modulos.Where(module => module.Permiso is string permission
            ? Perfiles.Puede(http.User, permission)
            : http.User.IsInRole("Administrador"));

    public static void Mapear(WebApplication app) =>
        app.MapGet("/", Mostrar).RequireAuthorization();

    private static IResult Mostrar(HttpContext http)
    {
        string content = Visibles(http).Any()
            ? "<p>Selecciona un módulo en el menú superior.</p>"
            : "<p>Tu cuenta todavía no tiene módulos asignados.</p>";
        return Vista.Pagina(http, "Inicio", content);
    }
}
