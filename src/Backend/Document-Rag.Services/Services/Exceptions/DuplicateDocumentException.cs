namespace Document_Rag.Services.Services.Exceptions;

// Thrown when an upload's content hash already exists — nothing new to index (→ 409).
public class DuplicateDocumentException(string message) : Exception(message);
