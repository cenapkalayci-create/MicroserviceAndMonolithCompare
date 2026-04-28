var builder = WebApplication.CreateBuilder(args);

// Dapper varsayilan komut zaman asimi (yuk altinda 30s yetmiyor).
Dapper.SqlMapper.Settings.CommandTimeout = 120;

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();
app.UseSwagger();
app.UseSwaggerUI();
app.MapControllers();
app.MapGet("/", () => Results.Redirect("/swagger"));
app.Run();
