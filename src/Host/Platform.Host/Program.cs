using Platform.Web;
using Platform.Web.Modules;

var builder = WebApplication.CreateBuilder(args);

// Every module of this host, listed explicitly (no assembly scanning).
IModule[] modules = [];

builder.Services.AddPlatformWeb();
builder.Services.AddModules(builder.Configuration, modules);

var app = builder.Build();

app.UsePlatformWeb();
app.MapModules();

app.Run();
