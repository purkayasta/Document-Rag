namespace Document_Rag.Services.Ingestion.Converters;

public sealed class DocumentConversionException(string message, Exception inner) : Exception(message, inner);
