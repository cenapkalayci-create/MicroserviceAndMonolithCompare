using Microsoft.Extensions.Caching.Memory;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddMemoryCache();

var app = builder.Build();
app.UseSwagger();
app.UseSwaggerUI();

app.MapGet("/cache/{key}", (string key, IMemoryCache cache) =>
{
    if (cache.TryGetValue<string>(key, out var value) && value is not null)
        return Results.Content(value, "application/json");
    return Results.NotFound();
});

app.MapPost("/cache/{key}", async (string key, int ttlSeconds, HttpRequest req, IMemoryCache cache) =>
{
    using var reader = new StreamReader(req.Body);
    var body = await reader.ReadToEndAsync();
    cache.Set(key, body, TimeSpan.FromSeconds(Math.Clamp(ttlSeconds, 1, 3600)));
    return Results.NoContent();
});

app.MapDelete("/cache/{key}", (string key, IMemoryCache cache) =>
{
    cache.Remove(key);
    return Results.NoContent();
});

app.MapControllers();
app.MapGet("/", () => "MikroTez Cache Service calisiyor. /swagger icin /swagger yolunu deneyin.");
app.Run();
