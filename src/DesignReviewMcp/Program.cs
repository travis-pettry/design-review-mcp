using DesignReviewMcp;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    ContentRootPath = AppContext.BaseDirectory,
    Args = args
});

builder.Configuration.AddEnvironmentVariables("DESIGN_");

// Stdout carries MCP messages only, so every log line goes to stderr.
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(options =>
{
    options.SingleLine = true;
    options.TimestampFormat = "HH:mm:ss ";
});
builder.Services.Configure<ConsoleLoggerOptions>(options => options.LogToStandardErrorThreshold = LogLevel.Trace);

builder.Services
    .AddOptions<Settings>()
    .BindConfiguration("Review")
    .Validate(
        settings => settings.Valid(),
        "Invalid Review configuration. Check harness, limits and npm package names.")
    .ValidateOnStart();

builder.Services.AddSingleton(services => services.GetRequiredService<IOptions<Settings>>().Value);
builder.Services.AddSingleton<Extensions>();
builder.Services.AddSingleton<Vision>();
builder.Services.AddSingleton<IVision>(services => services.GetRequiredService<Vision>());
builder.Services.AddSingleton<Reviewer>();
builder.Services.AddHostedService<ExtensionUpdateWorker>();

builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly()
    .WithPromptsFromAssembly();

using var host = builder.Build();
await host.StartAsync();

var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("DesignReviewMcp");
var review = host.Services.GetRequiredService<Settings>();
logger.LogInformation(
    "MCP server ready on stdio, reviewing with {Harness} using model {Model}",
    review.Harness,
    review.Model);

if (!Console.IsInputRedirected)
{
    logger.LogInformation(
        "No MCP client is attached. Clients normally start this program themselves. Press Ctrl+C to stop");
}

await host.WaitForShutdownAsync();
