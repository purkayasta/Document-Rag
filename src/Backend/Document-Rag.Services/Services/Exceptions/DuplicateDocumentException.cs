namespace Document_Rag.Services.Services.Exceptions;

public sealed class DuplicateDocumentException(string message) : Exception(message);
