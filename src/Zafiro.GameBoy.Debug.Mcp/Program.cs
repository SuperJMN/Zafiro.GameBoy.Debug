using Zafiro.GameBoy.Debug.Core;
using Zafiro.GameBoy.Debug.Emulator;
using Zafiro.GameBoy.Debug.Mcp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var realtime = RealtimeOption.Parse(args);
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = realtime.RemainingArgs,
    ContentRootPath = AppContext.BaseDirectory,
});

builder.Logging.AddConsole(options =>
{
    options.LogToStandardErrorThreshold = LogLevel.Trace;
});

var commandPort = CommandPortOption.Parse(builder.Configuration[CommandPortOption.Name]);
if (!commandPort.IsSuccess)
{
    Console.Error.WriteLine(commandPort.Error!.Message);
    return 2;
}

builder.Services.AddSingleton<ManagedGameBoyDebugSession>();
builder.Services.AddSingleton(provider =>
    new SynchronizedGameBoyDebugSession(provider.GetRequiredService<ManagedGameBoyDebugSession>()));
builder.Services.AddSingleton<IGameBoyDebugSession>(provider => provider.GetRequiredService<SynchronizedGameBoyDebugSession>());
builder.Services.AddSingleton(provider => new RealtimeRunner(provider.GetRequiredService<SynchronizedGameBoyDebugSession>()));
builder.Services.AddSingleton(provider => new CommandEndpointService(
    commandPort.Value,
    provider.GetRequiredService<ManagedGameBoyDebugSession>(),
    provider.GetRequiredService<SynchronizedGameBoyDebugSession>(),
    provider.GetRequiredService<ILogger<CommandEndpointService>>()));
builder.Services.AddHostedService(provider => provider.GetRequiredService<CommandEndpointService>());

if (realtime.Enabled)
{
    builder.Services.AddHostedService<RealtimeService>();
}

builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

await builder.Build().RunAsync();
return 0;
