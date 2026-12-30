using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging.EventLog;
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
if (WindowsServiceHelpers.IsWindowsService())
{
    // Internal errors go to the same source. The events are left out there, WindowsEventLog writes them in a readable form.
    builder.Services.Configure<EventLogSettings>(o => o.SourceName = WindowsEventLog.Source);
    builder.Logging.AddFilter<EventLogLoggerProvider>(typeof(EventStore).FullName, LogLevel.None);
    // Must start before the supervisor, which writes the first event.
    builder.Services.AddHostedService<WindowsEventLog>();
}
else
{
    // Started by a developer: simulated power failures do not belong in the Windows event log.
    builder.Logging.ClearProviders().AddConsole();
}
builder.Services.AddHostedService(s => s.GetRequiredService<Supervisor>());
builder.Services.AddHostedService<PipeServer>();
builder.Build().Run();
