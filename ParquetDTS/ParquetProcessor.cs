using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Parquet;
using System.Data;

namespace ParquetDTS
{
    public class ParquetProcessor : IParquetProcessor
    {
        private readonly string _connectionString;
        private readonly ILogger<ParquetProcessor> _logger;
        private readonly WorkerOptions _options;

        public ParquetProcessor(IConfiguration config, ILogger<ParquetProcessor> logger, IOptions<WorkerOptions> options)
        {
            _connectionString = config.GetConnectionString("DefaultConnection")!;
            _logger = logger;
            _options = options.Value;
        }

        public async Task ProcessParquetFileAsync(string path, CancellationToken ct = default)
        {
            try
            {
                using var fs = File.OpenRead(path);
                using var reader = await ParquetReader.CreateAsync(fs, null, true, ct);

                var schema = reader.Schema;
                int totalRows = 0;

                using var conn = new SqlConnection(_connectionString);
                await conn.OpenAsync(ct);

                for (int rg = 0; rg < reader.RowGroupCount; rg++)
                {
                    using var rgReader = reader.OpenRowGroupReader(rg);

                    // build DataTable for this batch
                    DataTable dt = new DataTable();
                    foreach (var f in schema.GetDataFields())
                    {
                        // if Parquet field type is nullable, use the underlying non-nullable type
                        var clrType = f.ClrNullableIfHasNullsType ?? f.ClrType ?? typeof(string);
                        var actualType = Nullable.GetUnderlyingType(clrType) ?? clrType;

                        dt.Columns.Add(f.Name, actualType);
                    }

                    // load data into DataTable
                    foreach (var f in schema.GetDataFields())
                    {
                        var column = await rgReader.ReadColumnAsync(f, ct);
                        var data = column.Data;

                        for (int i = 0; i < data.Length; i++)
                        {
                            if (dt.Rows.Count <= i)
                                dt.Rows.Add(dt.NewRow());
                            dt.Rows[i][f.Name] = data.GetValue(i) ?? DBNull.Value;
                        }
                    }

                    // bulk insert this row group
                    using var bulk = new SqlBulkCopy(conn)
                    {
                        DestinationTableName = "dbo.VisitInfo",
                        BatchSize = 50000,     // adjust for performance
                        BulkCopyTimeout = 0
                    };

                    foreach (DataColumn col in dt.Columns)
                        bulk.ColumnMappings.Add(col.ColumnName, col.ColumnName);

                    await bulk.WriteToServerAsync(dt, ct);

                    totalRows += dt.Rows.Count;
                    _logger.LogInformation("Inserted {count} rows from row group {rg}", dt.Rows.Count, rg);
                }

                _logger.LogInformation("Completed bulk insert of {rows} rows from {file}", totalRows, path);

                // move file to archive
                Directory.CreateDirectory(_options.ArchivePath);
                string dest = Path.Combine(_options.ArchivePath, Path.GetFileName(path));
                File.Move(path, dest, overwrite: true);

                _logger.LogInformation("Archived file to {dest}", dest);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing {file}", path);

                string failedDir = Path.Combine(_options.FolderPath, "failed");
                Directory.CreateDirectory(failedDir);

                string dest = Path.Combine(failedDir, Path.GetFileName(path));
                File.Move(path, dest, overwrite: true);

                _logger.LogWarning("Moved failed file to {dest}", dest);
            }
        }
    }
}
