namespace ParquetDTS
{
    public class WorkerOptions
    {
        public string FolderPath { get; set; } = "";
        public string ArchivePath { get; set; } = "";
        public string FileFilter { get; set; } = "*.parquet";
        public int StabilityWaitMs { get; set; } = 2000; // ms to wait for stable size
        public int ProcessingDelayMs { get; set; } = 100;
    }
}
