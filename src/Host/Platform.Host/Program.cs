using Platform.Web;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddPlatformWeb();

var app = builder.Build();

app.UsePlatformWeb();

app.Run();
