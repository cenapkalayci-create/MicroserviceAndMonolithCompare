var builder = WebApplication.CreateBuilder(args);

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

var app = builder.Build();

app.MapGet("/", () =>
    "MikroTez Gateway (YARP). Yonlendirmeler:\n" +
    "  /api/gecisler/**   -> QueryService (:5101)\n" +
    "  /api/istatistik/** -> AggregationService (:5102)\n" +
    "  /cache/**          -> CacheService (:5103)\n");

app.MapReverseProxy();
app.Run();
