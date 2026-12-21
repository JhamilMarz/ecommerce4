using Platform.Web;
using Platform.Web.Modules;

var builder = WebApplication.CreateBuilder(args);

// Every module of this host, listed explicitly (no assembly scanning).
IModule[] modules = [];

builder.Services.AddPlatformWeb();
builder.Services.AddRequiredDatabase("Platform");
builder.Services.AddModules(builder.Configuration, modules);

// Generated code. Scoped, because handlers use the DbContext of the request.
builder.Services.AddMediator(options => options.ServiceLifetime = ServiceLifetime.Scoped);

var app = builder.Build();

app.UsePlatformWeb();
app.MapModules();

app.Run();
