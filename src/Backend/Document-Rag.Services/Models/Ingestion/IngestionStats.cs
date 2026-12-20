namespace Document_Rag.Services.Models.Ingestion;

public sealed record IngestionStats(long Total, long Succeeded, long Failed, double RecentFailureRatio);
