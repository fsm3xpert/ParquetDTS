using Microsoft.Extensions.Options;
using ParquetDTS;

const string ServiceName = "ParquetDTS";

IHost host = Host.CreateDefaultBuilder(args)
    .UseWindowsService(options =>
    {
        options.ServiceName = ServiceName;
    })
    .ConfigureServices((context, services) =>
    {
        services.Configure<WorkerOptions>(context.Configuration.GetSection("WorkerOptions"));
        services.AddSingleton(resolver => resolver.GetRequiredService<IOptions<WorkerOptions>>().Value);
        services.AddSingleton<IParquetProcessor, ParquetProcessor>();
        services.AddHostedService<Worker>();
    })
    .ConfigureLogging((context, logging) =>
    {
        logging.AddFile(AppContext.BaseDirectory + "/Logs/" + ServiceName + ".log");
    })
    .Build();

await host.RunAsync();
