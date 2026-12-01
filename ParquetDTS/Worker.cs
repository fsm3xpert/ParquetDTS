using Microsoft.Extensions.Options;
using System.Threading.Channels;

namespace ParquetDTS
{
    public class Worker : BackgroundService
    {
        private readonly ILogger<Worker> _logger;
        private readonly WorkerOptions _options;
        private readonly IParquetProcessor _processor;
        private readonly Channel<string> _fileQueue;

        public Worker(ILogger<Worker> logger, IOptions<WorkerOptions> options, IParquetProcessor processor)
        {
            _logger = logger;
            _options = options.Value;
            _processor = processor;
            _fileQueue = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
        }

        public override Task StartAsync(CancellationToken cancellationToken)
        {
            if (!Directory.Exists(_options.FolderPath))
            {
                Directory.CreateDirectory(_options.FolderPath);
                _logger.LogInformation("Created watch folder {folder}", _options.FolderPath);
            }

            var watcher = new FileSystemWatcher(_options.FolderPath, _options.FileFilter)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.Size
            };

            watcher.Created += async (s, e) =>
            {
                _logger.LogInformation("Detected new file: {file}", e.FullPath);
                // enqueue for processing
                await _fileQueue.Writer.WriteAsync(e.FullPath);
            };

            watcher.Renamed += async (s, e) =>
            {
                _logger.LogInformation("Renamed event for: {file}", e.FullPath);
                await _fileQueue.Writer.WriteAsync(e.FullPath);
            };

            watcher.EnableRaisingEvents = true;

            // Start consumer loop in background
            _ = Task.Run(() => ConsumeQueueAsync(cancellationToken), cancellationToken);

            return base.StartAsync(cancellationToken);
        }

        private async Task ConsumeQueueAsync(CancellationToken token)
        {
            await foreach (var filepath in _fileQueue.Reader.ReadAllAsync(token))
            {
                try
                {
                    _logger.LogInformation("Processing queued file: {file}", filepath);

                    // Wait for file to stabilize and be unlocked
                    var stable = await WaitForFileStableAsync(filepath, token);
                    if (!stable)
                    {
                        _logger.LogWarning("File did not stabilize in time: {file}", filepath);
                        continue;
                    }

                    await _processor.ProcessParquetFileAsync(filepath, token);

                    _logger.LogInformation("Finished processing {file}", filepath);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error processing file {file}", filepath);
                }
            }
        }

        private async Task<bool> WaitForFileStableAsync(string path, CancellationToken token)
        {
            const int maxAttempts = 60; // e.g., up to ~60 * ProcessingDelayMs
            int attempts = 0;
            long lastSize = -1;

            while (attempts++ < maxAttempts && !token.IsCancellationRequested)
            {
                if (!File.Exists(path))
                {
                    await Task.Delay(_options.ProcessingDelayMs, token);
                    continue;
                }

                try
                {
                    var fi = new FileInfo(path);
                    long size = fi.Length;

                    if (size == lastSize && size > 0)
                    {
                        // file size hasn't changed for one cycle -> consider stable
                        // additionally attempt to open for read
                        try
                        {
                            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                            return true;
                        }
                        catch (IOException)
                        {
                            // file still locked => wait more
                        }
                    }

                    lastSize = size;
                }
                catch (Exception)
                {
                    // swallow and retry
                }

                await Task.Delay(_options.ProcessingDelayMs, token);
            }

            return false;
        }

        protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
    }
}
