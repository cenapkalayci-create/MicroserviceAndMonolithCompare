var builder = WebApplication.CreateBuilder(args);

// Dapper varsayilan komut zaman asimi (yuk altinda 30s yetmiyor).
Dapper.SqlMapper.Settings.CommandTimeout = 120;

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddHttpClient("cache", c =>
{
    c.BaseAddress = new Uri(builder.Configuration["Services:CacheBaseUrl"] ?? "http://localhost:5103");
    c.Timeout = TimeSpan.FromSeconds(2);
});

var app = builder.Build();
app.UseSwagger();
app.UseSwaggerUI();
app.MapControllers();
app.MapGet("/", () => Results.Redirect("/swagger"));
app.Run();
