//using Microsoft.Data.SqlClient;
//using Parquet;
//using Parquet.Schema;
//using System.Data;
//using System.Globalization;

//namespace ParquetDTS
//{
//    public class ParquetProcessor : IParquetProcessor
//    {
//        private readonly string _connectionString;
//        private readonly ILogger<ParquetProcessor> _logger;

//        public ParquetProcessor(IConfiguration configuration, ILogger<ParquetProcessor> logger)
//        {
//            _connectionString = configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Missing connection string");
//            _logger = logger;
//        }

//        public async Task ProcessParquetFileAsync(string path, CancellationToken ct = default)
//        {
//            _logger.LogInformation("Reading parquet file: {path}", path);

//            DataTable table = await ReadParquetToDataTableAsync(path, ct);

//            // If no rows, skip
//            if (table.Rows.Count == 0)
//            {
//                _logger.LogInformation("No rows found in {file}", path);
//                return;
//            }

//            _logger.LogInformation("Bulk inserting {count} rows into VisitInfo", table.Rows.Count);

//            using var conn = new SqlConnection(_connectionString);
//            await conn.OpenAsync(ct);

//            using var bulk = new SqlBulkCopy(conn)
//            {
//                DestinationTableName = "dbo.VisitInfo",
//                BatchSize = 5000,
//                BulkCopyTimeout = 0 // set as required (0 = infinite)
//            };

//            // Map columns by name (only map those that exist in DataTable)
//            foreach (DataColumn col in table.Columns)
//            {
//                bulk.ColumnMappings.Add(col.ColumnName, col.ColumnName);
//            }

//            await bulk.WriteToServerAsync(table, ct);

//            _logger.LogInformation("Bulk insert complete for file {file}", path);

//            // Optionally archive or delete file after success:
//            // File.Move(path, Path.Combine(archiveDir, Path.GetFileName(path)));
//        }

//        private async Task<DataTable> ReadParquetToDataTableAsync(string path, CancellationToken ct = default)
//        {
//            var dt = new DataTable("VisitInfo");

//            using var fs = File.OpenRead(path);
//            // Use ParquetReader.CreateAsync which uses options and can target .NET 8
//            using var reader = await ParquetReader.CreateAsync(fs, null, true, ct);

//            var fileSchema = reader.Schema;

//            // Prepare DataTable columns based on schema fields
//            foreach (var field in fileSchema.GetDataFields())
//            {
//                // Map Parquet types to .NET types (best-effort)
//                Type dotNetType = GetDotNetTypeForDataField(field);
//                DataColumn dc = new DataColumn(field.Name, Nullable.GetUnderlyingType(dotNetType) ?? dotNetType);
//                dt.Columns.Add(dc);
//            }

//            // Iterate row groups and read arrays per DataField, then materialize rows
//            for (int g = 0; g < reader.RowGroupCount; g++)
//            {
//                using var rowGroupReader = reader.OpenRowGroupReader(g);

//                // read each data field into an array
//                var buffers = new Dictionary<string, Array?>();
//                foreach (var field in fileSchema.GetDataFields())
//                {
//                    var dataColumn = await rowGroupReader.ReadColumnAsync(field, ct);
//                    buffers[field.Name] = dataColumn?.Data;
//                }

//                // find rowCount from any column
//                int rowCount = buffers.Values.FirstOrDefault(v => v != null)?.Length ?? 0;
//                for (int r = 0; r < rowCount; r++)
//                {
//                    var row = dt.NewRow();
//                    foreach (DataColumn col in dt.Columns)
//                    {
//                        var arr = buffers[col.ColumnName];
//                        if (arr == null)
//                        {
//                            row[col] = DBNull.Value;
//                            continue;
//                        }

//                        object? raw = arr.GetValue(r);
//                        if (raw == null) row[col] = DBNull.Value;
//                        else
//                        {
//                            // handle some common conversions
//                            if (col.DataType == typeof(DateTime))
//                            {
//                                // Parquet may return DateTime or long ticks depending
//                                if (raw is DateTime dtv) row[col] = dtv;
//                                else if (raw is long l) row[col] = DateTime.FromOADate(l); // try as fallback
//                                else row[col] = Convert.ToDateTime(raw, CultureInfo.InvariantCulture);
//                            }
//                            else if (col.DataType == typeof(bool))
//                            {
//                                row[col] = Convert.ToBoolean(raw);
//                            }
//                            else if (col.DataType == typeof(double))
//                            {
//                                row[col] = Convert.ToDouble(raw);
//                            }
//                            else if (col.DataType == typeof(int))
//                            {
//                                row[col] = Convert.ToInt32(raw);
//                            }
//                            else if (col.DataType == typeof(long))
//                            {
//                                row[col] = Convert.ToInt64(raw);
//                            }
//                            else
//                            {
//                                row[col] = raw;
//                            }
//                        }
//                    }
//                    dt.Rows.Add(row);
//                }
//            }

//            return dt;
//        }

//        private Type GetDotNetTypeForDataField(DataField field)
//        {
//            // Map Parquet physical/logical types to CLR types (simple mapping)
//            return field.ClrNullableIfHasNullsType ?? field.ClrType ?? typeof(string);
//        }
//    }
//}
