using RiegoWebService.Models;
using RiegoWebService.Repositories;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<RiegoRegistroRepository>();
builder.Services.AddEndpointsApiExplorer();

WebApplication app = builder.Build();

using (IServiceScope scope = app.Services.CreateScope())
{
    try
    {
        RiegoRegistroRepository repository = scope.ServiceProvider.GetRequiredService<RiegoRegistroRepository>();
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "No se pudo inicializar MySQL. El frontend seguirá disponible.");
    }
}

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api", () => Results.Ok(new
{
    servicio = "Riego Web Service",
    endpoints = new[]
    {
        "GET /api/riego",
        "GET /api/riego/{id}",
        "POST /api/riego",
        "PUT /api/riego/{id}",
        "DELETE /api/riego/{id}"
    }
}));

app.MapGet("/api/riego", async (RiegoRegistroRepository repository) =>
{
    try
    {
        IReadOnlyList<RiegoRegistro> registros = await repository.GetAllAsync();
        return Results.Ok(registros);
    }
    catch (Exception ex)
    {
        return Results.Problem($"No se pudo conectar con MySQL: {ex.Message}", statusCode: 503);
    }
});

app.MapGet("/api/riego/{id:int}", async (int id, RiegoRegistroRepository repository) =>
{
    try
    {
        RiegoRegistro? registro = await repository.GetByIdAsync(id);
        return registro is null ? Results.NotFound() : Results.Ok(registro);
    }
    catch (Exception ex)
    {
        return Results.Problem($"No se pudo conectar con MySQL: {ex.Message}", statusCode: 503);
    }
});

app.MapPost("/api/riego", async (RiegoRegistro registro, RiegoRegistroRepository repository) =>
{
    if (string.IsNullOrWhiteSpace(registro.contraseña))
    {
        return Results.BadRequest("La contraseña de ingreso es requerida.");
    }

    if (registro.inicio == default)
    {
        registro.inicio = DateTime.Now;
    }

    if (string.IsNullOrWhiteSpace(registro.Motivo))
    {
        registro.Motivo = "sin_datos";
    }

    try
    {
        int id = await repository.CreateAsync(registro);
        RiegoRegistro? created = await repository.GetByIdAsync(id);

        return Results.Created($"/api/riego/{id}", created);
    }
    catch (Exception ex)
    {
        return Results.Problem($"No se pudo conectar con MySQL: {ex.Message}", statusCode: 503);
    }
});

app.MapPut("/api/riego/{id:int}", async (int id, RiegoRegistro registro, RiegoRegistroRepository repository) =>
{
    try
    {
        bool updated = await repository.UpdateAsync(id, registro);
        return updated ? Results.NoContent() : Results.NotFound();
    }
    catch (Exception ex)
    {
        return Results.Problem($"No se pudo conectar con MySQL: {ex.Message}", statusCode: 503);
    }
});

app.MapDelete("/api/riego/{id:int}", async (int id, RiegoRegistroRepository repository) =>
{
    try
    {
        bool deleted = await repository.DeleteAsync(id);
        return deleted ? Results.NoContent() : Results.NotFound();
    }
    catch (Exception ex)
    {
        return Results.Problem($"No se pudo conectar con MySQL: {ex.Message}", statusCode: 503);
    }
});

app.Run();
