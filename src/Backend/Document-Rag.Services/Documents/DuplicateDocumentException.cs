namespace Document_Rag.Services.Documents;

public sealed class DuplicateDocumentException(string message) : Exception(message);
