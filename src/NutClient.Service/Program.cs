using NutClient.Core;
using NutClient.Service;

var options = ServiceOptions.Parse(args);
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = AppContext.BaseDirectory });
builder.Services.AddWindowsService(o => o.ServiceName = Ipc.ServiceName);
builder.Services.AddSingleton(options);
builder.Services.AddSingleton<DataDirectory>();
builder.Services.AddSingleton<ConfigStore>();
builder.Services.AddSingleton<EventStore>();
builder.Services.AddSingleton<IShutdownAction, WindowsShutdown>();
builder.Services.AddSingleton<Supervisor>();
builder.Services.AddHostedService(s => s.GetRequiredService<Supervisor>());
builder.Services.AddHostedService<PipeServer>();
builder.Build().Run();
