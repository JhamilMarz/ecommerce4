using Platform.Auth;
using Platform.Modules.Identity;
using Platform.Modules.Tenants;
using Platform.Web;
using Platform.Web.Modules;

var builder = WebApplication.CreateBuilder(args);

// Every module of this host, listed explicitly (no assembly scanning).
IModule[] modules = [new TenantsModule(), new IdentityModule()];

builder.Services.AddPlatformWeb();
builder.Services.AddPlatformAuth();
builder.Services.AddRequiredDatabase("Platform");
builder.Services.AddModules(builder.Configuration, modules);

// Generated code. Scoped, because handlers use the DbContext of the request.
builder.Services.AddMediator(options => options.ServiceLifetime = ServiceLifetime.Scoped);

var app = builder.Build();

// Order matters: platform middleware and health first, then authentication and authorization, then endpoints.
app.UsePlatformWeb();
app.UsePlatformAuth();
app.MapModules();

app.Run();
