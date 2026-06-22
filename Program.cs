using AudioAffinityService;

var builder = Host.CreateApplicationBuilder(args);

// Run as a Windows Service. When launched from a console instead, this
// degrades gracefully and logs to the console so you can test interactively.
builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "AudioAffinityService";
});

builder.Services.Configure<AffinityOptions>(
    builder.Configuration.GetSection("Affinity"));

builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
