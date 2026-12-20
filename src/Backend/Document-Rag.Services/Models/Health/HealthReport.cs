namespace Document_Rag.Services.Models.Health;

public sealed record HealthReport(
    bool DatabaseOk,
    string DatabaseName,
    bool EmbeddingModelOk,
    bool ChatModelOk,
    bool EnrichmentModelOk,
    string EmbeddingModel,
    string ChatModel,
    string EnrichmentModel);
