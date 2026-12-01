namespace ParquetDTS
{
    public interface IParquetProcessor
    {
        Task ProcessParquetFileAsync(string path, CancellationToken ct = default);
    }

}
