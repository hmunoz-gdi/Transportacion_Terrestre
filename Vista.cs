using System.Net;
using Microsoft.AspNetCore.Antiforgery;

namespace Transportacion;
public static class Vista
{
    public static string E(string? text) => WebUtility.HtmlEncode(text ?? "");
    public static string Csrf(HttpContext http)
    {
        var token = http.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(http);
        return $"<input type=hidden name='{E(token.FormFieldName)}' value='{E(token.RequestToken)}'>";
    }

    public static string Campo(string etiqueta, string nombre, string? valor = "", string tipo = "text", int max = 150, string atributos = "") =>
        $"<label>{E(etiqueta)}<input type='{E(tipo)}' name='{E(nombre)}' value='{E(valor)}' maxlength='{max}' {atributos}></label>";

    internal static string Icono(string ruta)
    {
        string dibujo = ruta switch
        {
            "/permisionarios" => """<rect x="2" y="4" width="20" height="16" rx="2"/><circle cx="8" cy="10" r="2"/><path d="M4.5 16a3.5 3.5 0 0 1 7 0zm9-7h5m-5 3h5m-5 3h3"/>""",
            "/operadores" => """<circle cx="12" cy="7" r="4"/><path d="M3 21a9 9 0 0 1 18 0z"/>""",
            "/unidades" => """<path d="m5 11 2-6h10l2 6M3 10l2 1h14l2-1M5 18v2m14-2v2M6 14h2m8 0h2"/><rect x="3" y="11" width="18" height="7" rx="2"/>""",
            "/reportes" => """<path d="M5 3h10l4 4v14H5zM14 3v5h5M8 17v-3m4 3v-5m4 5v-7"/>""",
            _ => throw new ArgumentException("Ruta de módulo desconocida.", nameof(ruta))
        };
        return $"<svg class=icono-modulo viewBox='0 0 24 24' fill=none stroke=currentColor stroke-width=1.6 stroke-linecap=round stroke-linejoin=round aria-hidden=true focusable=false>{dibujo}</svg>";
    }

    private const string FirmaDesarrollo = """
        <div class=firma-desarrollo>
            <span class=firma-codigo aria-hidden=true>&lt;/&gt;</span>
            <div>
                <span class=firma-etiqueta>Desarrollado por</span>
                <strong>Gerencia de Desarrollos Informáticos y Automatización Digital</strong>
                <span>Tecnología al servicio de nuestra gente.</span>
            </div>
        </div>
        """;

    public static IResult Pagina(HttpContext http, string titulo, string contenido, int status = 200, bool acceso = false)
    {
        string navegacion = "";
        string arbol = "";
        bool signedIn = http.User.Identity?.IsAuthenticated == true;
        if (signedIn)
        {
            string Link(string path, string label, bool current) =>
                $"<a href='{path}'{(current ? " aria-current='page'" : "")}>{label}</a>";
            var path = http.Request.Path;
            bool operators = path.StartsWithSegments("/operadores") ||
                path.Value?.Contains("/operadores", StringComparison.OrdinalIgnoreCase) == true ||
                path.Value?.Contains("/taxistas", StringComparison.OrdinalIgnoreCase) == true;
            bool vehicles = path.StartsWithSegments("/unidades") ||
                path.Value?.Contains("/unidades", StringComparison.OrdinalIgnoreCase) == true;
            string selected = operators ? "/operadores" : vehicles ? "/unidades" :
                path.StartsWithSegments("/perfiles") ? "/usuarios" : "";
            string modules = string.Concat(Inicio.Visibles(http).Select(module =>
                Link(module.Ruta, module.Ruta == "/usuarios" ? "Usuarios" : module.Nombre, selected.Length > 0
                    ? module.Ruta == selected : path.StartsWithSegments(module.Ruta))));
            navegacion = $"""
                <nav class=app-menu aria-label="Menú principal">
                {Link("/", "Inicio", path == "/")}{modules}
                <form method=post action=/salir>{Csrf(http)}<button class=quiet>Salir</button></form>
                </nav>
                """;
            if (!acceso && Perfiles.Puede(http.User, "Permisionarios.Consultar"))
                arbol = ArbolPermisionarios.Panel();
        }
        return Results.Content($"""
            <!doctype html><html lang="es-MX"><head><meta charset=utf-8>
            <meta name=viewport content="width=device-width,initial-scale=1">
            <title>{E(titulo)} · SIGET</title><link rel=stylesheet href="/app.css?v=siget-firma-transparente"><script src=/captura.js?v=mayusculas defer></script></head>
            <body{(acceso ? " class=pagina-acceso" : "")}><header class=app-header><a class=brand href=/><img src=/marina-grupo-aeroportuario.png alt="Marina Grupo Aeroportuario" width=401 height=135><span><strong>SIGET</strong><small>Sistema de Gestión de Transportación Terrestre</small></span></a>{(signedIn && !acceso ? FirmaDesarrollo : "")}{navegacion}</header>
            <div class='{(acceso ? "contenido-acceso" : arbol.Length > 0 ? "contenido-con-arbol" : "")}'><main{(http.Request.Path == "/" ? " class=inicio-principal" : "")}><h1>{E(titulo)}</h1>{contenido}{(acceso ? FirmaDesarrollo : "")}</main>{arbol}</div></body></html>
            """, "text/html; charset=utf-8", statusCode: status);
    }
}
