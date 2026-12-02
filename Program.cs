using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Transportacion;

if (args.Length == 1 && args[0] == "actualizar-domicilios")
{
    Environment.ExitCode = await CatalogoPostal.Actualizar(Directory.GetCurrentDirectory());
    return;
}

bool recuperar = args.Length == 2 && args[0] == "restablecer-admin";
bool importarUnidades = args.Length > 0 && args[0] == "importar-unidades";
bool importarDatos = args.Length > 0 && args[0] == "importar-datos-permisionarios";
bool importarNombres = args.Length > 0 && args[0] == "importar-permisionarios";
bool importar = importarUnidades || importarDatos || importarNombres;
if (importar && (args.Length is < 2 or > 3 || (args.Length == 3 && args[2] != "--revisar")))
{
    Console.Error.WriteLine($"Uso: {args[0]} archivo.xlsx [--revisar]");
    Environment.ExitCode = 1;
    return;
}
if (importarNombres && args.Length == 3)
{
    Environment.ExitCode = await ImportarPermisionarios.Ejecutar(args[1], null);
    return;
}
var builder = WebApplication.CreateBuilder(recuperar || importar ? [] : args);
var connection = builder.Configuration.GetConnectionString("Transportacion")
    ?? throw new InvalidOperationException("Configura ConnectionStrings:Transportacion.");
builder.Services.AddDbContext<RegistroDb>(options => options.UseNpgsql(connection));
if (importar)
{
    await using var host = builder.Build();
    await using var scope = host.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<RegistroDb>();
    Environment.ExitCode = importarUnidades
        ? await ImportarUnidades.Ejecutar(args[1], db, revisar: args.Length == 3)
        : importarDatos
            ? await ImportarDatosPermisionarios.Ejecutar(args[1], db, revisar: args.Length == 3)
            : await ImportarPermisionarios.Ejecutar(args[1], db);
    return;
}
builder.Services.AddIdentity<IdentityUser, IdentityRole>(options =>
{
    options.Password.RequiredLength = 12;
    options.Lockout.MaxFailedAccessAttempts = 3;
    options.Lockout.AllowedForNewUsers = true;
}).AddEntityFrameworkStores<RegistroDb>().AddDefaultTokenProviders();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/acceso";
    options.AccessDeniedPath = "/denegado";
    options.Cookie.Name = "Transportacion.Sesion";
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
});
builder.Services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);
Perfiles.Configurar(builder);
builder.Services.AddAntiforgery();
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
    options.MultipartBodyLengthLimit = 26 * 1024 * 1024);
if (recuperar)
{
    await using var host = builder.Build();
    await using var scope = host.Services.CreateAsyncScope();
    Environment.ExitCode = await Acceso.RestablecerAdmin(scope.ServiceProvider, args[1]);
    return;
}

builder.Services.AddSingleton(Permisionarios.CargarCatalogo(builder.Environment.ContentRootPath));
builder.Services.AddSingleton(new RepositorioPdf(builder.Configuration["Documentos:Raiz"]
    ?? throw new InvalidOperationException("Configura Documentos:Raiz."), builder.Environment.WebRootPath));

var app = builder.Build();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.Use(async (context, next) =>
{
    context.Response.Headers.CacheControl = "no-store";
    if (HttpMethods.IsPost(context.Request.Method))
    {
        try
        {
            await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            context.Response.StatusCode = 400;
            await context.Response.WriteAsync("La solicitud venció. Vuelve a abrir el formulario.");
            return;
        }
    }
    await next();
});
using (var scope = app.Services.CreateScope())
{
    await Acceso.Inicializar(scope.ServiceProvider, app.Configuration);
}
Inicio.Mapear(app);
app.MapGet("/denegado", (HttpContext http) => Vista.Pagina(http, "Acceso denegado", "<p>Tu perfil no tiene permiso para esta operación.</p>"));
Acceso.Mapear(app);
Perfiles.Mapear(app);
Permisionarios.Mapear(app);
ArbolPermisionarios.Mapear(app);
Documentos.Mapear(app);
Asignaciones.Mapear(app);
Reportes.Mapear(app);
Caratulas.Mapear(app);
app.Run();
