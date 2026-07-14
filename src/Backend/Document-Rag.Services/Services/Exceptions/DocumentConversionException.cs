namespace Document_Rag.Services.Services.Exceptions;

// Thrown when a converter cannot parse an uploaded document (→ 422).
public class DocumentConversionException(string message, Exception inner) : Exception(message, inner);
